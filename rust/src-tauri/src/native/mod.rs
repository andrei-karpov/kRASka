use crate::bridge::RAS;
use serde_json::{json, Value as V};
use std::collections::{BTreeMap, HashMap};
use std::io::Write;
use std::path::{Path, PathBuf};
use std::sync::{Arc, Mutex, OnceLock, Weak};
use std::time::Duration;
use tokio::sync::Mutex as Gate;

mod catalog;
#[cfg(windows)]
pub mod com;
mod objects;
mod profile;
mod state;
mod tools;
mod vault;

use catalog::{records, Caps};
use state::{Config, Store};
type R<T> = Result<T, String>;
type Fields = BTreeMap<String, String>;
const FLAG: &str = "\u{1}";

trait Obj {
    fn s(&self, k: &str) -> &str;
    fn b(&self, k: &str) -> bool;
    fn rows(&self) -> &[V];
}
impl Obj for V {
    fn s(&self, k: &str) -> &str {
        self[k].as_str().unwrap_or("")
    }
    fn b(&self, k: &str) -> bool {
        self[k].as_bool() == Some(true)
    }
    fn rows(&self) -> &[V] {
        self.as_array().map(Vec::as_slice).unwrap_or_default()
    }
}
fn id() -> R<String> {
    let mut v = [0u8; 16];
    getrandom::fill(&mut v).map_err(|e| e.to_string())?;
    Ok(format!("{:032x}", u128::from_be_bytes(v)))
}
fn catalog() -> &'static V {
    static DATA: OnceLock<V> = OnceLock::new();
    DATA.get_or_init(|| {
        serde_json::from_str(include_str!("../../../src/catalog.json")).expect("catalog")
    })
}
fn section(path: &str) -> R<&'static V> {
    catalog()["sections"]
        .rows()
        .iter()
        .find(|r| r.s("listCommand") == path)
        .ok_or_else(|| "Раздел не найден.".into())
}
fn label(field: &str) -> &str {
    catalog()["labels"][field].as_str().unwrap_or(field)
}
fn atomic(path: &Path, bytes: &[u8], replace: bool) -> R<()> {
    let mut temp = tempfile::NamedTempFile::new_in(path.parent().ok_or("Укажите файл.")?)
        .map_err(|e| e.to_string())?;
    temp.write_all(bytes)
        .and_then(|_| temp.as_file().sync_all())
        .map_err(|e| e.to_string())?;
    if replace {
        temp.persist(path)
    } else {
        temp.persist_noclobber(path)
    }
    .map_err(|e| e.error.to_string())?;
    Ok(())
}
fn write_json(path: &Path, value: &V, replace: bool) -> R<()> {
    atomic(
        path,
        &serde_json::to_vec_pretty(value).map_err(|e| e.to_string())?,
        replace,
    )
}
fn secret(k: &str) -> bool {
    ["pwd", "password", "secret", "token"]
        .iter()
        .any(|needle| k.to_ascii_lowercase().contains(needle))
}
fn address(txt: &str) -> R<u16> {
    let (host, port) = txt.rsplit_once(':').ok_or("Укажите сервер и порт.")?;
    let n = port
        .parse::<u16>()
        .ok()
        .filter(|n| *n > 0)
        .ok_or("Укажите порт от 1 до 65535.")?;
    if !(host.starts_with('[')
        && host.ends_with(']')
        && host[1..host.len() - 1]
            .parse::<std::net::Ipv6Addr>()
            .is_ok())
    {
        kraska_core::Endpoint::new(host, n)?;
    }
    Ok(n)
}
fn local_child(path: &Path) -> tokio::process::Command {
    let mut c = tokio::process::Command::new(path);
    #[cfg(windows)]
    c.creation_flags(0x0800_0000);
    c.kill_on_drop(true).stdin(std::process::Stdio::null());
    c
}

type Db = Arc<Mutex<Store>>;
type Sessions = Mutex<HashMap<String, Arc<Gate<Option<Session>>>>>;
struct Host {
    proc: Mutex<tokio::process::Child>,
    ras: String,
    agent: String,
}
impl Drop for Host {
    fn drop(&mut self) {
        let _ = self.proc.get_mut().unwrap().start_kill();
    }
}
pub struct Engine {
    store: Db,
    sessions: Sessions,
    hosts: Gate<HashMap<u16, Weak<Host>>>,
    capabilities: Gate<HashMap<PathBuf, (std::time::SystemTime, u64, Arc<Caps>)>>,
    journal: Arc<tools::Journal>,
    update: Mutex<Option<tools::Update>>,
}
struct Session {
    id: String,
    generation: String,
    cfg: Config,
    caps: Arc<Caps>,
    _local: Option<Arc<Host>>,
    store: Db,
    journal: Arc<tools::Journal>,
    plan: Option<profile::Plan>,
}
impl Engine {
    pub fn shutdown(&self) {
        if let Ok(hosts) = self.hosts.try_lock() {
            for host in hosts.values().filter_map(Weak::upgrade) {
                if let Ok(mut child) = host.proc.lock() {
                    let _ = child.start_kill();
                }
            }
        }
    }
    pub fn open(dir: &Path) -> R<Self> {
        let store = Store::open(dir)?;
        Ok(Self {
            store: Arc::new(Mutex::new(store)),
            sessions: Mutex::default(),
            hosts: Gate::default(),
            capabilities: Gate::default(),
            journal: Arc::new(tools::Journal::new(dir.join("logs"))),
            update: Mutex::default(),
        })
    }
    async fn local(&self, cfg: &Config) -> R<Option<Arc<Host>>> {
        if !cfg.launch_local_ras || cfg.use_windows_authentication {
            return Ok(None);
        }
        let port = address(&cfg.endpoint)?;
        let mut hosts = self.hosts.lock().await;
        if let Some(h) = hosts.get(&port).and_then(Weak::upgrade) {
            if h.proc
                .lock()
                .unwrap()
                .try_wait()
                .map_err(|e| e.to_string())?
                .is_none()
            {
                if h.ras != cfg.ras_path || h.agent != cfg.agent_endpoint {
                    return Err("Этот порт RAS уже используется для другого агента.".into());
                }
                return Ok(Some(h));
            }
        }
        let local = if cfg.endpoint.starts_with('[') {
            std::net::IpAddr::V6(std::net::Ipv6Addr::LOCALHOST)
        } else {
            std::net::IpAddr::V4(std::net::Ipv4Addr::LOCALHOST)
        };
        let available = || {
            std::net::TcpStream::connect_timeout(&(local, port).into(), Duration::from_millis(90))
                .is_ok()
        };
        if available() {
            return Err(
                "Порт RAS занят. Подключитесь к работающему RAS или укажите другой порт.".into(),
            );
        }
        let mut child = local_child(Path::new(&cfg.ras_path))
            .args(["cluster", &format!("--port={port}"), &cfg.agent_endpoint])
            .stdout(std::process::Stdio::null())
            .stderr(std::process::Stdio::null())
            .spawn()
            .map_err(|e| format!("Не удалось запустить RAS: {e}"))?;
        for _ in 0..80 {
            tokio::time::sleep(Duration::from_millis(125)).await;
            if child.try_wait().map_err(|e| e.to_string())?.is_some() {
                return Err("RAS завершился при запуске. Проверьте адрес агента.".into());
            }
            if available() {
                let host = Arc::new(Host {
                    proc: Mutex::new(child),
                    ras: cfg.ras_path.clone(),
                    agent: cfg.agent_endpoint.clone(),
                });
                hosts.insert(port, Arc::downgrade(&host));
                return Ok(Some(host));
            }
        }
        Err("Истекло время запуска RAS.".into())
    }
    async fn discover(&self, cfg: &Config) -> R<(Arc<Caps>, String)> {
        if cfg.use_windows_authentication {
            #[cfg(windows)]
            return com::discover(cfg).await;
            #[cfg(not(windows))]
            return Err("COM доступен только на Windows.".into());
        }
        let exe = Path::new(&cfg.rac_path);
        let info = exe.metadata().map_err(|e| e.to_string())?;
        let time = info.modified().map_err(|e| e.to_string())?;
        if let Some((old, size, caps)) = self.capabilities.lock().await.get(exe) {
            if time == *old && *size == info.len() {
                return Ok((caps.clone(), String::new()));
            }
        }
        let result = Arc::new(Caps::discover(exe).await?);
        self.capabilities
            .lock()
            .await
            .insert(exe.into(), (time, info.len(), result.clone()));
        Ok((result, String::new()))
    }
    async fn connect(&self, server: state::Bookmark) -> R<(Session, V)> {
        let mut cfg = server.settings;
        cfg.validate()?;
        let host = self.local(&cfg).await?;
        let (caps, notice) = self.discover(&cfg).await?;
        let com = cfg.use_windows_authentication;
        let mut endpoints = vec![if com {
            cfg.agent_endpoint.clone()
        } else {
            cfg.endpoint.clone()
        }];
        if !com && !cfg.launch_local_ras {
            endpoints.extend(server.reserve_endpoints)
        }
        let mut reason = String::new();
        for endpoint in endpoints {
            address(&endpoint)?;
            if !com {
                cfg.endpoint = endpoint.clone()
            }
            let s = Session {
                id: server.id.clone(),
                generation: id()?,
                cfg: cfg.clone(),
                caps: caps.clone(),
                _local: host.clone(),
                store: self.store.clone(),
                journal: self.journal.clone(),
                plan: None,
            };
            let version = match s.execute("agent version", &V::Null, Fields::new()).await {
                Err(e) => {
                    reason = e;
                    continue;
                }
                Ok(v) => v,
            };
            match s.list("cluster list", &V::Null).await {
                Ok(rows) => {
                    let reply = json!({"generation":s.generation,"version":version.trim(),"endpoint":endpoint,"windows":com,"commands":caps.0.keys().collect::<Vec<_>>(),"rows":rows,"settings":cfg.wire(),"notice":notice});
                    return Ok((s, reply));
                }
                Err(e) => reason = e,
            }
        }
        Err(reason)
    }
    async fn configure(&self, op: &str, data: V) -> R<V> {
        let db = self.store.clone();
        let operation = op.to_owned();
        tauri::async_runtime::spawn_blocking(move || db.lock().unwrap().update(&operation, &data))
            .await
            .map_err(|e| e.to_string())?
    }
    pub async fn handle(&self, op: &str, d: V) -> R<V> {
        match op {
            "startup" => return Ok(self.store.lock().unwrap().startup()),
            "preferences" | "saveServer" | "baseAuth" => return self.configure(op, d).await,
            "journal" => return Ok(self.journal.entries()),
            "journalSave" | "export" | "service" | "updates" | "download" => {
                return self.tool(op, d).await
            }
            _ => {}
        }
        let server = d.s("id").to_owned();
        let slot = self
            .sessions
            .lock()
            .unwrap()
            .entry(server.clone())
            .or_default()
            .clone();
        let mut session = slot.lock().await;
        let book = self.store.lock().unwrap().server(&server)?;
        match op {
            "removeServer" => {
                let v = self.configure(op, d).await?;
                *session = None;
                Ok(v)
            }
            "disconnect" => {
                *session = None;
                Ok(json!(true))
            }
            "connect" => {
                let (live, reply) = self.connect(book).await?;
                *session = Some(live);
                Ok(reply)
            }
            _ => {
                let s = session
                    .as_mut()
                    .filter(|s| s.generation == d.s("generation"))
                    .ok_or("Подключение изменилось. Обновите список.")?;
                s.admin(op, &d).await
            }
        }
    }
}

impl Session {
    fn invocation(&self, cmd: &str, ctx: &V, fields: Fields) -> R<(Vec<String>, Fields)> {
        let options = &self.caps.spec(cmd)?.params;
        let mut values = Fields::new();
        let mut set = |k: &str, val: &str, required: bool| -> R<()> {
            if !val.is_empty() {
                if options.contains_key(k) {
                    values.insert(k.into(), val.into());
                } else if required {
                    return Err(format!("Команда {cmd} не поддерживает --{k}."));
                }
            }
            Ok(())
        };
        for k in ["cluster", "infobase", "server", "manager"] {
            set(k, ctx.s(k), k == "cluster")?;
        }
        let c = &self.cfg;
        if !c.use_windows_authentication {
            for (kind, user, pwd, key) in [
                ("agent", &c.agent_user, &c.agent_password, &c.agent_key),
                (
                    "cluster",
                    &c.cluster_user,
                    &c.cluster_password,
                    &c.cluster_key,
                ),
            ] {
                let login = format!("{kind}-user");
                if options.contains_key(&login) {
                    set(&login, user, false)?;
                    set(&format!("{kind}-pwd"), pwd, false)?;
                    set(&format!("{kind}-key"), key, true)?;
                }
            }
        }
        let context = |k: &str| {
            fields
                .get(k)
                .map(|s| s.as_str())
                .unwrap_or_else(|| ctx.s(k))
        };
        let (user, pwd, _) =
            self.store
                .lock()
                .unwrap()
                .auth(&self.id, context("cluster"), context("infobase"));
        set("infobase-user", &user, false)?;
        set("infobase-pwd", &pwd, false)?;
        for (k, v) in fields {
            if !options.contains_key(&k) {
                return Err(format!("Команда «{cmd}» не поддерживает --{k}."));
            }
            values.insert(k, v);
        }
        let mut args = cmd
            .split_whitespace()
            .map(str::to_string)
            .collect::<Vec<_>>();
        if cmd.starts_with("profile acl ") {
            if ctx.s("profile").is_empty() {
                return Err("Выберите профиль безопасности.".into());
            }
            args.insert(2, format!("--name={}", ctx.s("profile")));
        }
        Ok((args, values))
    }
    fn endpoint(&self) -> &str {
        if self.cfg.use_windows_authentication {
            &self.cfg.agent_endpoint
        } else {
            &self.cfg.endpoint
        }
    }
    fn args(&self, cmd: Vec<String>, values: &Fields, preview: bool) -> Vec<String> {
        let mut args = cmd;
        for (k, v) in values {
            if v == FLAG {
                args.push(format!("--{k}"))
            } else {
                let v = if preview && secret(k) {
                    "••••"
                } else {
                    v
                };
                args.push(format!("--{k}={v}"))
            }
        }
        args.push(self.endpoint().into());
        args
    }
    fn preview(&self, cmd: &str, ctx: &V, fields: Fields) -> R<String> {
        let (args, values) = self.invocation(cmd, ctx, fields)?;
        let quote = |s: &str| format!("'{}'", s.replace('\'', "''"));
        let prefix = if self.cfg.use_windows_authentication {
            "COM".into()
        } else {
            format!("& {}", quote(&self.cfg.rac_path))
        };
        Ok(format!(
            "{} {}",
            prefix,
            self.args(args, &values, true)
                .iter()
                .map(|s| quote(s))
                .collect::<Vec<_>>()
                .join(" ")
        ))
    }
    async fn execute(&self, cmd: &str, ctx: &V, fields: Fields) -> R<String> {
        let (args, values) = self.invocation(cmd, ctx, fields)?;
        let started = std::time::Instant::now();
        let result = if self.cfg.use_windows_authentication {
            #[cfg(windows)]
            {
                com::execute(&self.cfg, &args, &values).await
            }
            #[cfg(not(windows))]
            {
                Err("COM доступен только на Windows.".into())
            }
        } else {
            kraska_core::Rac::new((&self.cfg.rac_path).into())
                .invoke(&self.args(args, &values, false))
                .await
        };
        let mask = |mut s: String| {
            let mut sensitive = values
                .iter()
                .filter(|(k, v)| secret(k) && !v.is_empty())
                .map(|(_, v)| v)
                .collect::<Vec<_>>();
            sensitive.sort_by_key(|s| std::cmp::Reverse(s.len()));
            for value in sensitive {
                s = s.replace(value, "••••")
            }
            s
        };
        let result = result.map_err(mask);
        self.journal
            .push(self.endpoint(), cmd, &result, started.elapsed());
        result
    }
    async fn query(&self, cmd: &str, ctx: &V, fields: Fields) -> R<Vec<V>> {
        let raw = self.execute(cmd, ctx, fields).await?;
        if self.cfg.use_windows_authentication {
            return serde_json::from_str(&raw).map_err(|_| "Неверный ответ COM.".into());
        }
        records(&raw)
    }
    async fn list(&self, cmd: &str, ctx: &V) -> R<Vec<V>> {
        self.query(cmd, ctx, Fields::new()).await
    }
}
