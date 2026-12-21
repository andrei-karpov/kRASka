//! Windows COM runs in its own STA in a second invocation of this executable.
//! No connector pointer, password or user data is passed on the command line.
use super::*;
use sha2::{Digest, Sha256};
use std::process::Stdio;
use tokio::io::AsyncWriteExt;
use windows::{
    core::{w, IUnknown, Interface, BSTR, GUID, HSTRING, PCWSTR},
    Win32::System::{Com::*, Ole::*, Variant::*},
};
type Arg = VARIANT;
type Object = IDispatch;
fn mapping() -> &'static V {
    static MAP: OnceLock<V> = OnceLock::new();
    MAP.get_or_init(|| serde_json::from_str(include_str!("com-fields.json")).unwrap())
}
fn mapped(mode: &str) -> &'static serde_json::Map<String, V> {
    mapping()["fields"][mode].as_object().unwrap()
}
fn boolean(k: &str) -> bool {
    matches!(
        k,
        "config"
            | "priv"
            | "crypto"
            | "all-modules-extension"
            | "right-extension"
            | "allowedRead"
            | "allowedWrite"
            | "kill-problem-processes"
            | "kill-by-memory-with-dump"
    )
}
fn access(mode: &str, k: &str) -> bool {
    mode == "profile" && !mapping()["acl"][k].is_null()
}
fn capabilities(profiles: bool) -> Caps {
    let mut caps = Caps::default();
    let mut add = |cmd: &str, fields: &[&str], mode: &str| {
        let mut path = String::new();
        for part in cmd.split_whitespace() {
            if !path.is_empty() {
                path.push(' ')
            }
            path.push_str(part);
            caps.0.entry(path.clone()).or_default();
        }
        let spec = caps.0.get_mut(cmd).unwrap();
        spec.help = "COM / Windows".into();
        let mut add_field = |k: &str| {
            let syntax = if boolean(k) {
                "yes|no"
            } else if access(mode, k) || k == "access" {
                "full|list"
            } else if k == "using" {
                "main|normal"
            } else {
                "<value>"
            };
            spec.params.insert(
                k.into(),
                catalog::Param {
                    syntax: syntax.into(),
                    text: label(k).into(),
                },
            );
        };
        for k in ["cluster", "server", "infobase", "manager"]
            .iter()
            .chain(fields)
        {
            add_field(k)
        }
        if !mode.is_empty() {
            for k in mapped(mode).keys() {
                add_field(k)
            }
        }
    };
    for cmd in [
        "agent version",
        "cluster list",
        "cluster info",
        "cluster remove",
        "server list",
        "server info",
        "server remove",
        "infobase summary list",
        "manager list",
        "process list",
        "session list",
        "connection list",
        "lock list",
        "service list",
        "rule list",
    ] {
        add(cmd, &[], "")
    }
    add("cluster insert", &[], "cluster");
    add("server insert", &[], "server");
    add(
        "cluster update",
        &[
            "security-level",
            "lifetime-limit",
            "expiration-timeout",
            "max-memory-size",
            "max-memory-time-limit",
            "errors-count-threshold",
            "kill-problem-processes",
        ],
        "",
    );
    for mode in ["agent", "cluster"] {
        add(&format!("{mode} admin list"), &[], "");
        add(
            &format!("{mode} admin register"),
            &["name", "descr", "auth", "os-user", "pwd"],
            "",
        );
        add(&format!("{mode} admin remove"), &["name"], "");
    }
    add("infobase info", &["infobase-user", "infobase-pwd"], "");
    add("infobase update", &["descr"], "");
    add("session terminate", &["session", "error-message"], "");
    for cmd in ["rule info", "rule remove"] {
        add(cmd, &["rule"], "")
    }
    add("rule insert", &["position"], "rule");
    add("rule update", &["position", "rule"], "rule");
    if profiles {
        add("profile list", &[], "");
        add("profile update", &[], "profile");
        add("profile remove", &["name"], "");
        for k in mapping()["acl"].as_object().unwrap().keys() {
            let p = format!("profile acl {k}");
            add(&p, &["access"], "");
            add(&format!("{p} list"), &[], "");
            add(&format!("{p} update"), &[], k);
            add(
                &format!("{p} remove"),
                &[if k == "directory" { "alias" } else { "name" }],
                "",
            );
        }
    }
    caps
}
pub(super) async fn discover(cfg: &Config) -> R<(Arc<Caps>, String)> {
    let data = execute(cfg, &["cluster".into(), "list".into()], &Fields::new()).await?;
    let clusters: Vec<V> = serde_json::from_str(&data).map_err(|e| e.to_string())?;
    let mut notice = String::new();
    if !clusters.is_empty() {
        let mut accessible = None;
        for cluster in clusters {
            let opts = objects::one("cluster", cluster.s("cluster"));
            if execute(cfg, &["server".into(), "list".into()], &opts)
                .await
                .is_ok()
            {
                accessible = Some(opts);
                break;
            }
        }
        let opts=accessible.ok_or("Не удалось войти ни в один кластер. Проверьте аутентификацию ОС у администратора кластера.")?;
        if let Err(e) = execute(cfg, &["profile".into(), "list".into()], &opts).await {
            notice = format!("Профили безопасности недоступны через COM. {e}");
        }
    }
    Ok((Arc::new(capabilities(notice.is_empty())), notice))
}
pub(super) async fn execute(cfg: &Config, args: &[String], opts: &Fields) -> R<String> {
    let data =
        serde_json::to_vec(&json!({"endpoint":cfg.agent_endpoint,"args":args,"options":opts}))
            .map_err(|e| e.to_string())?;
    let exe = std::env::current_exe().map_err(|e| e.to_string())?;
    let mut child = local_child(&exe)
        .arg("--com-worker")
        .stdin(Stdio::piped())
        .stdout(Stdio::piped())
        .stderr(Stdio::null())
        .spawn()
        .map_err(|e| e.to_string())?;
    let mut input = child.stdin.take().ok_or("Недоступен ввод COM.")?;
    let reply = tokio::time::timeout(Duration::from_secs(60), async move {
        input.write_all(&data).await?;
        drop(input);
        child.wait_with_output().await
    })
    .await
    .map_err(|_| "Истекло время операции COM. Проверьте состояние объекта перед повтором.")?
    .map_err(|e| e.to_string())?;
    serde_json::from_slice::<R<String>>(&reply.stdout).map_err(|_| {
        "Процесс COM завершился без ответа. Перечитайте объект перед повтором.".to_string()
    })?
}
pub fn worker() -> i32 {
    let req: V = match serde_json::from_reader(std::io::stdin().lock()) {
        Ok(v) => v,
        Err(_) => return 64,
    };
    let result = (|| -> R<String> {
        address(req.s("endpoint"))?;
        let args: Vec<String> =
            serde_json::from_value(req["args"].clone()).map_err(|e| e.to_string())?;
        let opts: Fields =
            serde_json::from_value(req["options"].clone()).map_err(|e| e.to_string())?;
        unsafe {
            CoInitializeEx(None, COINIT_APARTMENTTHREADED)
                .ok()
                .map_err(err)?;
        }
        let result = run(req.s("endpoint"), &args, &opts);
        unsafe {
            CoUninitialize();
        }
        result
    })();
    if serde_json::to_writer(std::io::stdout().lock(), &result).is_ok() {
        0
    } else {
        74
    }
}
fn err(e: windows::core::Error) -> String {
    e.to_string()
}
fn dispatch_id(obj: &Object, name: &str) -> windows::core::Result<i32> {
    let n = HSTRING::from(name);
    let mut id = 0;
    unsafe {
        obj.GetIDsOfNames(&GUID::zeroed(), &PCWSTR(n.as_ptr()), 1, 0x409, &mut id)?;
    }
    Ok(id)
}
fn invoke(obj: &Object, name: &str, flags: DISPATCH_FLAGS, mut args: Vec<Arg>) -> R<Arg> {
    let id = dispatch_id(obj, name).map_err(|e| format!("{name}: {e}"))?;
    args.reverse();
    let mut named = -3_i32;
    let set = flags == DISPATCH_PROPERTYPUT;
    let params = DISPPARAMS {
        rgvarg: args.as_mut_ptr(),
        cArgs: args.len() as u32,
        rgdispidNamedArgs: if set {
            &mut named
        } else {
            std::ptr::null_mut()
        },
        cNamedArgs: u32::from(set),
    };
    let mut value = Arg::default();
    let mut info = EXCEPINFO::default();
    // The arguments and named property ID stay alive for the synchronous invocation.
    let result = unsafe {
        obj.Invoke(
            id,
            &GUID::zeroed(),
            0x409,
            flags,
            &params,
            Some(&mut value),
            Some(&mut info),
            None,
        )
    };
    let detail = info.bstrDescription.to_string();
    unsafe {
        std::mem::ManuallyDrop::drop(&mut info.bstrDescription);
        std::mem::ManuallyDrop::drop(&mut info.bstrHelpFile);
        std::mem::ManuallyDrop::drop(&mut info.bstrSource);
    }
    result.map_err(|e| format!("COM 1С · {name}: {detail} {e}"))?;
    Ok(value)
}
fn call(obj: &Object, name: &str, args: Vec<Arg>) -> R<Arg> {
    invoke(obj, name, DISPATCH_METHOD, args)
}
fn get(obj: &Object, k: &str) -> R<Arg> {
    invoke(obj, k, DISPATCH_PROPERTYGET, vec![])
}
fn put(obj: &Object, k: &str, v: Arg) -> R<()> {
    invoke(obj, k, DISPATCH_PROPERTYPUT, vec![v])?;
    Ok(())
}
fn as_object(v: &Arg) -> R<Object> {
    Object::try_from(v)
        .or_else(|_| IUnknown::try_from(v)?.cast())
        .map_err(err)
}
fn a(obj: &Object) -> Arg {
    obj.clone().into()
}
fn many(obj: &Object, method: &str, params: Vec<Arg>) -> R<Vec<Object>> {
    let array = call(obj, method, params)?;
    let mut result = vec![];
    if array.is_empty() || array.vt() == VT_NULL {
        return Ok(result);
    }
    if ![
        VT_ARRAY | VT_DISPATCH,
        VT_ARRAY | VT_UNKNOWN,
        VT_ARRAY | VT_VARIANT,
    ]
    .contains(&array.vt())
    {
        return Err(format!("{method}: не получен массив COM."));
    }
    // SafeArrayGetElement copies each element including its reference count.
    unsafe {
        let ptr = array.Anonymous.Anonymous.Anonymous.parray;
        if ptr.is_null() || SafeArrayGetDim(ptr) != 1 {
            return Err(format!("{method}: неверная размерность массива."));
        }
        let size = SafeArrayGetElemsize(ptr) as usize;
        for i in
            SafeArrayGetLBound(ptr, 1).map_err(err)?..=SafeArrayGetUBound(ptr, 1).map_err(err)?
        {
            if array.vt() == VT_ARRAY | VT_VARIANT && size == std::mem::size_of::<Arg>() {
                let mut value = Arg::default();
                SafeArrayGetElement(ptr, &i, (&mut value as *mut Arg).cast()).map_err(err)?;
                result.push(as_object(&value)?);
            } else if array.vt() != VT_ARRAY | VT_VARIANT
                && size == std::mem::size_of::<Option<IUnknown>>()
            {
                let mut item: Option<IUnknown> = None;
                SafeArrayGetElement(ptr, &i, (&mut item as *mut Option<IUnknown>).cast())
                    .map_err(err)?;
                if let Some(item) = item {
                    result.push(item.cast::<Object>().map_err(err)?)
                }
            } else {
                return Err("Несовместимый тип массива COM.".into());
            }
        }
    }
    Ok(result)
}
fn text(v: &Arg) -> R<String> {
    match v.vt() {
        VT_BOOL => Ok(if bool::try_from(v).map_err(err)? {
            "yes"
        } else {
            "no"
        }
        .into()),
        VT_DATE => {
            let days = unsafe { v.Anonymous.Anonymous.Anonymous.date };
            let date = chrono::NaiveDate::from_ymd_opt(1899, 12, 30)
                .unwrap()
                .and_hms_opt(0, 0, 0)
                .unwrap()
                .checked_add_signed(chrono::TimeDelta::seconds((days * 86400.0).round() as i64))
                .ok_or("Неверная дата COM.")?;
            Ok(if days <= -693593.0 {
                String::new()
            } else {
                date.format("%Y-%m-%dT%H:%M:%S").to_string()
            })
        }
        VT_EMPTY | VT_NULL => Ok(String::new()),
        _ => {
            let mut b = Arg::default();
            unsafe {
                VariantChangeTypeEx(&mut b, v, 0x409, VAR_CHANGE_FLAGS(0), VT_BSTR).map_err(err)?
            }
            Ok(BSTR::try_from(&b).map_err(err)?.to_string())
        }
    }
}
fn prop(o: &Object, k: &str) -> R<String> {
    text(&get(o, k)?)
}
fn key(mode: &str, o: &Object) -> String {
    let fields: &[&str] = match mode {
        "cluster" | "server" => &["HostName", "MainPort"],
        "process" | "manager" => &["HostName", "MainPort", "PID"],
        "session" => &["SessionID", "StartedAt"],
        "connection" => &["ConnID", "ConnectedAt"],
        "infobase" | "profile" | "admin" => &["Name"],
        _ => &["Name", "Descr", "LockedAt", "LockDescr"],
    };
    let id = fields
        .iter()
        .map(|k| prop(o, k).unwrap_or_default())
        .collect::<Vec<_>>()
        .join("\0");
    format!(
        "com:{mode}:{:.24}",
        format!("{:x}", Sha256::digest(id.as_bytes()))
    )
}
fn find(mode: &str, items: &[Object], target: &str) -> R<Object> {
    items
        .iter()
        .find(|o| key(mode, o) == target)
        .cloned()
        .ok_or("Объект больше не существует. Обновите список.".into())
}

fn record(mode: &str, o: &Object) -> R<V> {
    let mut row = json!({});
    for (k, p) in mapped(mode) {
        let property = p.as_str().unwrap();
        if dispatch_id(o, property).is_err() {
            continue;
        }
        let s = prop(o, property)?;
        row[k] = json!(if access(mode, k) {
            if s == "yes" {
                "full"
            } else {
                "list"
            }
        } else if k == "using" {
            if s == "yes" {
                "main"
            } else {
                "normal"
            }
        } else {
            &s
        });
    }
    if mode == "admin" {
        let mut auth = vec![];
        if prop(o, "PasswordAuthAllowed")? == "yes" {
            auth.push("pwd")
        }
        if prop(o, "SysAuthAllowed")? == "yes" {
            auth.push("os")
        }
        row["auth"] = json!(auth.join(","));
    }
    if matches!(
        mode,
        "cluster"
            | "server"
            | "process"
            | "manager"
            | "session"
            | "connection"
            | "infobase"
            | "lock"
    ) {
        row[mode] = json!(key(mode, o))
    }
    if matches!(mode, "session" | "connection") {
        for (k, p) in [("infobase", "InfoBase"), ("process", "Process")] {
            if let Ok(r) = get(o, p).and_then(|v| as_object(&v)) {
                row[k] = json!(key(k, &r))
            }
        }
    }
    Ok(row)
}
fn set(mode: &str, o: &Object, opts: &Fields) -> R<()> {
    for (k, p) in mapped(mode) {
        let Some(s) = opts.get(k) else { continue };
        let prop = p.as_str().unwrap();
        let value = if access(mode, k) {
            Arg::from(s == "full")
        } else if k == "using" {
            Arg::from(s == "main")
        } else if boolean(k) {
            Arg::from(s == "yes" || s == "1")
        } else {
            let mut v = Arg::from(s.as_str());
            let t = get(o, prop)?.vt();
            if matches!(
                t,
                VT_I2 | VT_I4 | VT_I8 | VT_R8 | VT_UI2 | VT_UI4 | VT_UI8 | VT_BOOL
            ) {
                let mut converted = Arg::default();
                unsafe {
                    VariantChangeTypeEx(&mut converted, &v, 0x409, VAR_CHANGE_FLAGS(0), t)
                        .map_err(err)?
                }
                v = converted;
            }
            v
        };
        put(o, prop, value)?;
    }
    Ok(())
}
fn rows(mode: &str, items: &[Object]) -> R<Vec<V>> {
    items.iter().map(|o| record(mode, o)).collect()
}
fn opt<'a>(opts: &'a Fields, k: &str) -> &'a str {
    opts.get(k).map(String::as_str).unwrap_or_default()
}
fn admin(agent: &Object, cluster: Option<&Object>, op: &str, opts: &Fields) -> R<String> {
    let parent = if cluster.is_some() {
        "Cluster"
    } else {
        "Agent"
    };
    let mut args = cluster.map(|c| vec![a(c)]).unwrap_or_default();
    let admins = many(agent, &format!("Get{parent}Admins"), args.clone())?;
    if op == "list" {
        return Ok(json!(rows("admin", &admins)?).to_string());
    }
    let name = opt(opts, "name");
    if name.is_empty() {
        return Err("Укажите имя администратора.".into());
    }
    if op == "remove" {
        args.push(name.into());
        call(agent, &format!("Unreg{parent}Admin"), args)?;
        return Ok(String::new());
    }
    let (o, default) = if let Some(o) = admins
        .into_iter()
        .find(|o| prop(o, "Name").as_deref() == Ok(name))
    {
        let r = record("admin", &o)?;
        (o, r.s("auth").to_owned())
    } else {
        (
            as_object(&call(agent, "CreateClusterAdminInfo", vec![])?)?,
            "pwd".into(),
        )
    };
    let auth = opts
        .get("auth")
        .unwrap_or(&default)
        .split(',')
        .collect::<Vec<_>>();
    if auth.iter().any(|a| !matches!(*a, "pwd" | "os")) {
        return Err("COM поддерживает авторизацию pwd и os.".into());
    }
    if auth.contains(&"pwd") && !opts.contains_key("pwd") {
        return Err("Для регистрации администратора укажите пароль.".into());
    }
    set("admin", &o, opts)?;
    put(&o, "PasswordAuthAllowed", auth.contains(&"pwd").into())?;
    put(&o, "SysAuthAllowed", auth.contains(&"os").into())?;
    if let Some(pwd) = opts.get("pwd") {
        put(&o, "Password", pwd.as_str().into())?
    }
    args.push(a(&o));
    call(agent, &format!("Reg{parent}Admin"), args)?;
    Ok(String::new())
}
fn profile(agent: &Object, c: &Object, args: &[String], opts: &Fields) -> R<String> {
    let name = args
        .iter()
        .find_map(|s| s.strip_prefix("--name="))
        .unwrap_or_else(|| opt(opts, "name"));
    let op = args.last().unwrap().as_str();
    if args.len() == 2 || opts.contains_key("access") {
        let profiles = many(agent, "GetSecurityProfiles", vec![a(c)])?;
        if op == "list" {
            return Ok(json!(rows("profile", &profiles)?).to_string());
        }
        if op == "remove" {
            call(agent, "UnregSecurityProfile", vec![a(c), name.into()])?;
            return Ok(String::new());
        }
        let obj = match profiles
            .into_iter()
            .find(|o| prop(o, "Name").as_deref() == Ok(name))
        {
            Some(o) => o,
            None if op == "update" => as_object(&call(agent, "CreateSecurityProfile", vec![])?)?,
            _ => return Err("Профиль не найден.".into()),
        };
        if op == "update" {
            set("profile", &obj, opts)?
        } else {
            set("profile", &obj, &objects::one(op, opt(opts, "access")))?
        }
        call(agent, "RegSecurityProfile", vec![a(c), a(&obj)])?;
    } else {
        let kind = args.get(3).ok_or("Не указан вид ACL.")?.as_str();
        let methods = &mapping()["acl"][kind];
        let method = |i: usize| methods[i].as_str().ok_or("Неизвестный вид ACL.");
        let mut params = vec![a(c), Arg::from(name)];
        if op == "list" {
            return Ok(json!(rows(kind, &many(agent, method(0)?, params)?)?).to_string());
        }
        if op == "remove" {
            params.push(opt(opts, if kind == "directory" { "alias" } else { "name" }).into());
            call(agent, method(3)?, params)?;
        } else {
            let obj = as_object(&call(agent, method(1)?, vec![])?)?;
            set(kind, &obj, opts)?;
            params.push(a(&obj));
            call(agent, method(2)?, params)?;
        }
    }
    Ok(String::new())
}
fn rule(agent: &Object, c: &Object, op: &str, opts: &Fields) -> R<String> {
    let server = find(
        "server",
        &many(agent, "GetWorkingServers", vec![a(c)])?,
        opt(opts, "server"),
    )?;
    let items = many(agent, "GetAssignmentRules", vec![a(c), a(&server)])?;
    let mut records = rows("rule", &items)?;
    for (i, r) in records.iter_mut().enumerate() {
        r["rule"] = json!(i.to_string());
        r["position"] = r["rule"].clone();
    }
    if op == "list" {
        return Ok(json!(records).to_string());
    }
    let i = if op == "insert" {
        items.len()
    } else {
        opt(opts, "rule")
            .parse::<usize>()
            .ok()
            .filter(|n| *n < items.len())
            .ok_or("Требование изменилось.")?
    };
    if op == "info" {
        return Ok(json!([records[i]]).to_string());
    }
    if op == "remove" {
        call(
            agent,
            "UnregAssignmentRule",
            vec![a(c), a(&server), a(&items[i])],
        )?;
    } else {
        let item = if op == "insert" {
            as_object(&call(agent, "CreateAssignmentRule", vec![])?)?
        } else {
            items[i].clone()
        };
        set("rule", &item, opts)?;
        let pos = opts
            .get("position")
            .map(|s| s.parse::<i32>())
            .transpose()
            .map_err(|_| "Неверная позиция.")?
            .unwrap_or(i as i32);
        call(
            agent,
            "RegAssignmentRule",
            vec![a(c), a(&server), a(&item), pos.into()],
        )?;
    }
    Ok(String::new())
}
fn base_info(
    connector: &Object,
    agent: &Object,
    c: &Object,
    selected: &Object,
    opts: &Fields,
) -> R<String> {
    let name = prop(selected, "Name")?;
    let process = many(agent, "GetWorkingProcesses", vec![a(c)])?
        .into_iter()
        .find(|o| prop(o, "Running").as_deref() == Ok("yes"))
        .ok_or("Нет доступного рабочего процесса.")?;
    let mut host = prop(&process, "HostName")?;
    if host.contains(':') && !host.starts_with('[') {
        host = format!("[{host}]")
    }
    let url = format!("tcp://{host}:{}", prop(&process, "MainPort")?);
    let conn = as_object(&call(
        connector,
        "ConnectWorkingProcess",
        vec![url.as_str().into()],
    )?)?;
    call(
        &conn,
        "AddAuthentication",
        vec![
            opt(opts, "infobase-user").into(),
            opt(opts, "infobase-pwd").into(),
        ],
    )?;
    let db = many(&conn, "GetInfoBases", vec![])?
        .into_iter()
        .find(|o| prop(o, "Name").as_deref() == Ok(name.as_str()))
        .ok_or("База не найдена.")?;
    let mut row = record("infobase", &db)?;
    row["infobase"] = json!(opt(opts, "infobase"));
    row["scheduled-jobs-deny"] = json!(prop(&db, "ScheduledJobsDenied")?);
    row["sessions-deny"] = json!(prop(&db, "SessionsDenied")?);
    Ok(json!([row]).to_string())
}

fn run(endpoint: &str, args: &[String], opts: &Fields) -> R<String> {
    let cmd = args.join(" ");
    let mode = args.first().ok_or("Укажите команду.")?.as_str();
    let op = args.last().unwrap().as_str();
    let connector: Object = unsafe {
        let cls = CLSIDFromProgID(w!("V83.COMConnector"))
            .map_err(|e| format!("Не зарегистрирован V83.COMConnector x64. {e}"))?;
        CoCreateInstance(&cls, None, CLSCTX_INPROC_SERVER).map_err(err)?
    };
    if cmd == "agent version" {
        return Ok("V83.COMConnector".into());
    }
    let agent = &as_object(&call(&connector, "ConnectAgent", vec![endpoint.into()])?)?;
    if mode == "agent" || cmd == "cluster insert" {
        call(agent, "AuthenticateAgent", vec!["".into(), "".into()])?;
        if mode == "agent" {
            return admin(agent, None, op, opts);
        }
        let cluster = as_object(&call(agent, "CreateClusterInfo", vec![])?)?;
        set("cluster", &cluster, opts)?;
        call(agent, "RegCluster", vec![a(&cluster)])?;
        return Ok(String::new());
    }
    let clusters = many(agent, "GetClusters", vec![])?;
    if cmd == "cluster list" {
        return Ok(json!(rows("cluster", &clusters)?).to_string());
    }
    let c = &find("cluster", &clusters, opt(opts, "cluster"))?;
    call(agent, "Authenticate", vec![a(c), "".into(), "".into()])?;
    if cmd.starts_with("cluster admin ") {
        return admin(agent, Some(c), op, opts);
    }
    if mode == "profile" {
        return profile(agent, c, args, opts);
    }
    if mode == "rule" {
        return rule(agent, c, op, opts);
    }
    match cmd.as_str() {
        "cluster info" => return Ok(json!([record("cluster", c)?]).to_string()),
        "cluster remove" => {
            call(agent, "UnregCluster", vec![a(c)])?;
        }
        "cluster update" => {
            for (k, method) in [
                ("security-level", "SetClusterSecurityLevel"),
                ("lifetime-limit", "SetClusterRecyclingByTime"),
                ("expiration-timeout", "SetClusterRecyclingExpirationTimeout"),
                (
                    "errors-count-threshold",
                    "SetClusterRecyclingErrorsCountThreshold",
                ),
            ] {
                if let Some(value) = opts.get(k) {
                    call(
                        agent,
                        method,
                        vec![
                            a(c),
                            value
                                .parse::<i64>()
                                .map_err(|_| format!("Укажите число для {k}."))?
                                .into(),
                        ],
                    )?;
                }
            }
            if opts.contains_key("max-memory-size") || opts.contains_key("max-memory-time-limit") {
                let number = |k, p| -> R<Arg> {
                    let val = if let Some(v) = opts.get(k) {
                        v.clone()
                    } else {
                        prop(c, p)?
                    };
                    Ok(val
                        .parse::<i64>()
                        .map_err(|_| "Укажите целое число.")?
                        .into())
                };
                call(
                    agent,
                    "SetClusterRecyclingByMemory",
                    vec![
                        a(c),
                        number("max-memory-size", "MaxMemorySize")?,
                        number("max-memory-time-limit", "MaxMemoryTimeLimit")?,
                    ],
                )?;
            }
            if let Some(v) = opts.get("kill-problem-processes") {
                call(
                    agent,
                    "SetClusterRecyclingKillProblemProcesses",
                    vec![a(c), (v == "yes").into()],
                )?;
            }
            let actual = record(
                "cluster",
                &find(
                    "cluster",
                    &many(agent, "GetClusters", vec![])?,
                    opt(opts, "cluster"),
                )?,
            )?;
            for (k, v) in opts {
                if mapped("cluster").contains_key(k) && actual.s(k) != v {
                    return Err(format!("COM 1С не подтвердил сохранение параметра «{k}»."));
                }
            }
        }
        "server insert" => {
            let obj = as_object(&call(agent, "CreateWorkingServerInfo", vec![])?)?;
            set("server", &obj, opts)?;
            call(agent, "RegWorkingServer", vec![a(c), a(&obj), true.into()])?;
        }
        _ => {
            let method = match mode {
                "server" => "GetWorkingServers",
                "infobase" => "GetInfoBases",
                "manager" => "GetClusterManagers",
                "process" => "GetWorkingProcesses",
                "session" => "GetSessions",
                "connection" => "GetConnections",
                "lock" => "GetLocks",
                "service" => "GetClusterServices",
                _ => return Err("Команда недоступна через COM.".into()),
            };
            let items = many(agent, method, vec![a(c)])?;
            if op == "list" {
                let mut records = rows(mode, &items)?;
                if let Some(base) = opts.get("infobase") {
                    records.retain(|r| r.s("infobase") == base)
                }
                if mode == "process" && opts.contains_key("server") {
                    let server = find(
                        "server",
                        &many(agent, "GetWorkingServers", vec![a(c)])?,
                        opt(opts, "server"),
                    )?;
                    let host = prop(&server, "HostName")?;
                    records.retain(|r| r.s("host") == host);
                }
                return Ok(json!(records).to_string());
            }
            let selected = find(mode, &items, opt(opts, mode))?;
            match cmd.as_str() {
                "infobase info" => return base_info(&connector, agent, c, &selected, opts),
                "server info" => return Ok(json!([record(mode, &selected)?]).to_string()),
                "server remove" => {
                    call(agent, "UnregWorkingServer", vec![a(c), a(&selected)])?;
                }
                "infobase update" => {
                    set(mode, &selected, opts)?;
                    call(agent, "UpdateInfoBase", vec![a(c), a(&selected)])?;
                }
                "session terminate" => {
                    call(
                        agent,
                        "TerminateSession",
                        vec![a(c), a(&selected), opt(opts, "error-message").into()],
                    )?;
                }
                _ => return Err("Операция недоступна через COM.".into()),
            }
        }
    }
    Ok(String::new())
}
