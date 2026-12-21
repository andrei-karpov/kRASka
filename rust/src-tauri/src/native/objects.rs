use super::*;
fn group(kind: &str, k: &str) -> &'static str {
    let has = |words: &[&str]| words.iter().any(|w| k.contains(w));
    match k {
        "name" | "descr" | "host" | "port" | "cluster" | "server" | "infobase" | "session"
        | "connection" | "manager" | "process" | "alias" | "agent-host" | "agent-port"
        | "cluster-port" | "user-name" | "app-id" | "started-at" | "last-active-at"
        | "connected-at" | "hibernate" | "session-id" | "conn-id" | "pid" | "using" | "running"
        | "is-enable" => "Основное",
        "allowedRead" | "allowedWrite" | "access" => "Доступ",
        _ if kind == "acl" => "Основное",
        "config" | "priv" | "full-privileged-mode" | "crypto" => "Основное",
        _ if kind == "profile" && has(&["extension", "roles"]) => "Расширения и роли",
        "auth" | "pwd" | "os-user" | "publickey" => "Аутентификация",
        "dbms" | "locale" => "СУБД",
        _ if k.starts_with("db-") => "СУБД",
        _ if has(&["security-profile", "security-level", "license-distribution"]) => "Безопасность",
        _ if has(&[
            "denied-",
            "sessions-deny",
            "scheduled-jobs-deny",
            "permission-code",
        ]) =>
        {
            "Ограничения сеансов"
        }
        "group" | "filter" | "filter-type" | "collection-time" | "counter" | "action" => "Условия",
        _ if has(&["memory", "cpu", "limit", "capacity", "performance"]) => "Ресурсы",
        _ if has(&[
            "restart",
            "lifetime",
            "expiration",
            "ping-",
            "fault-tolerance",
            "kill-",
            "errors-",
        ]) =>
        {
            "Устойчивость"
        }
        _ => "Дополнительно",
    }
}
fn hidden(k: &str, ctx: &V) -> bool {
    matches!(
        k,
        "agent-user"
            | "agent-pwd"
            | "agent-key"
            | "cluster-user"
            | "cluster-pwd"
            | "cluster-key"
            | "infobase-user"
            | "infobase-pwd"
            | "create-database"
            | "drop-database"
    ) || matches!(k, "cluster" | "infobase" | "server" | "manager") && !ctx.s(k).is_empty()
}
fn form(spec: Option<&catalog::Spec>, sec: &V, ctx: &V, row: &V, manual: bool) -> Vec<V> {
    let key = if manual { "" } else { sec.s("key") };
    let kind = if sec.s("listCommand").starts_with("profile acl ") {
        "acl"
    } else {
        sec.s("mode")
    };
    let mut fields = Vec::new();
    let readonly;
    let params = if let Some(spec) = spec {
        &spec.params
    } else {
        readonly = row
            .as_object()
            .into_iter()
            .flat_map(|m| m.keys())
            .map(|k| {
                (
                    k.clone(),
                    catalog::Param {
                        syntax: if matches!(
                            k.as_str(),
                            "hibernate" | "running" | "is-enable" | "main-only"
                        ) {
                            "yes|no"
                        } else {
                            "<value>"
                        }
                        .into(),
                        text: String::new(),
                    },
                )
            })
            .collect();
        &readonly
    };
    for (name, p) in params {
        let k = name.as_str();
        if (spec.is_some() && hidden(k, ctx))
            || (k == "priv" && params.contains_key("full-privileged-mode"))
        {
            continue;
        }
        let opt = p.choices();
        let pair = catalog::pair(&opt);
        let (yes, no) = (pair.map(|x| x.0), pair.map(|x| x.1));
        let source = if k == "full-privileged-mode" && row[k].is_null() {
            "priv"
        } else {
            k
        };
        let value = if secret(k) {
            json!("")
        } else {
            match (pair, row.s(source)) {
                (Some((y, n)), s) if s == y || s == n => json!(s),
                (Some(("yes", "no")), "1") => json!("yes"),
                (Some(("yes", "no")), "0") => json!("no"),
                (Some(_), _) => V::Null,
                (_, s) => json!(s),
            }
        };
        let full = matches!(
            k,
            "descr"
                | "publickey"
                | "physicalPath"
                | "wild"
                | "url"
                | "hash"
                | "denied-message"
                | "cluster"
                | "infobase"
                | "server"
                | "process"
                | "session"
                | "connection"
                | "manager"
        ) || p.syntax == "<uuid>"
            || ["roles", "modules-", "connection-string", "path"]
                .iter()
                .any(|s| k.to_lowercase().contains(s));
        let analyze = yes == Some("analyze");
        let title = if analyze && p.text.starts_with("анализировать ") {
            p.text.replacen('а', "А", 1)
        } else {
            label(k).to_string()
        };
        fields.push(json!({"name":k,"label":title,"group":if analyze{"Показатели"}else{group(kind,k)},"fullWidth":full,"value":value,"required":p.required(),"description":p.text,"syntax":p.syntax,"secret":secret(k),"isFlag":p.syntax.is_empty(),"choices":opt,"yes":yes,"no":no,"locked":spec.is_none()||(!row.is_null()&&k==key)}));
    }
    fields.sort_by_key(|f| match f.s("name") {
        k if k == key => 0,
        "name" => 1,
        "descr" => 2,
        _ => 3,
    });
    fields
}
fn restrictions(row: &V) -> V {
    let denied = |k| match row.s(k) {
        "yes" | "true" | "1" => Some(true),
        "no" | "false" | "0" => Some(false),
        _ => None,
    };
    let (state, title) = match (denied("scheduled-jobs-deny"), denied("sessions-deny")) {
        (Some(true), Some(true)) => ("All", "Заблокированы начало сеансов и регламентные задания"),
        (Some(false), Some(true)) => ("Sessions", "Заблокировано начало сеансов"),
        (Some(true), Some(false)) => ("Jobs", "Заблокированы регламентные задания"),
        (Some(false), Some(false)) => ("Free", "Начало сеансов и регламентные задания разрешены"),
        _ => (
            "Unknown",
            "Нет данных о блокировках. Проверьте права на информационную базу.",
        ),
    };
    json!({"state":state,"title":title})
}
fn expand(s: &str, vars: &Fields) -> R<String> {
    let mut out = String::new();
    let mut tail = s;
    while let Some((head, rest)) = tail.split_once("$\u{7b}") {
        out.push_str(head);
        let (key, end) = rest.split_once('}').ok_or("Незакрытая переменная.")?;
        out.push_str(
            vars.get(key)
                .ok_or_else(|| format!("Неизвестная переменная «{key}»."))?,
        );
        tail = end;
    }
    out.push_str(tail);
    Ok(out)
}
pub(super) fn one(k: &str, v: &str) -> Fields {
    Fields::from([(k.into(), v.into())])
}
const STALE: &str = "Объект изменён. Обновите список перед выполнением действия.";
impl Session {
    async fn read(&self, sec: &V, ctx: &V, row: &V) -> R<V> {
        let key = sec.s("key");
        let name = row.s(key);
        let info = sec.s("infoCommand");
        if !info.is_empty() && self.caps.has(info) {
            let opt = match sec.s("mode") {
                m @ ("counter" | "limit") => m,
                _ => key,
            };
            return self
                .query(info, ctx, one(opt, name))
                .await?
                .into_iter()
                .next()
                .ok_or("Объект не найден.".into());
        }
        self.list(sec.s("listCommand"), ctx)
            .await?
            .into_iter()
            .find(|r| r.s(key) == name)
            .ok_or("Объект не найден.".into())
    }
    async fn remove(&self, sec: &V, ctx: &V, row: &V, guard: Option<(&V, &Fields)>) -> R<bool> {
        let key = sec.s("key");
        let now = self.read(sec, ctx, row).await?;
        if let Some((criteria, map)) = guard {
            if !tools::matches(criteria, &now, map) {
                return Ok(false);
            }
        }
        let same = if matches!(sec.s("mode"), "session" | "connection") {
            row[key] == now[key] && row["started-at"] == now["started-at"]
        } else {
            row == &now
        };
        if !same || row.s(key).is_empty() {
            return Err(STALE.into());
        }
        self.execute(sec.s("deleteCommand"), ctx, one(key, row.s(key)))
            .await?;
        Ok(true)
    }
    async fn grouped(&self, op: &str, sec: &V, ctx: &V, d: &V) -> R<V> {
        let filter = op == "cleanup" || op == "list";
        let c = &d["criteria"];
        if op == "cleanup"
            && (sec.s("mode") != "session"
                || !(c["minCurrentCallSeconds"].as_f64().unwrap_or_default() > 0.0
                    || c.s("state") == "sleeping"
                        && c["minSleepMinutes"].as_f64().unwrap_or_default() > 0.0))
        {
            return Err("Задайте порог текущего вызова или время сна спящих сеансов.".into());
        }
        let mut map = Fields::new();
        let rows = if filter {
            for r in self
                .list(
                    "infobase summary list",
                    &json!({"cluster":ctx.s("cluster")}),
                )
                .await?
            {
                map.insert(r.s("infobase").into(), r.s("name").into());
            }
            self.list("session list", ctx)
                .await?
                .into_iter()
                .filter(|r| tools::matches(c, r, &map))
                .collect::<Vec<_>>()
        } else {
            d["rows"].rows().to_vec()
        };
        if op == "list" {
            return Ok(V::Array(rows));
        }
        let mut result = vec![];
        for row in rows {
            let key = row.s(sec.s("key"));
            let (outcome, message) = if d.b("dry") {
                ("Проверка", String::new())
            } else {
                match self
                    .remove(sec, ctx, &row, filter.then_some((c, &map)))
                    .await
                {
                    Ok(true) => ("Выполнено", String::new()),
                    Ok(false) => (
                        "Пропущено",
                        "Запись больше не соответствует условиям.".into(),
                    ),
                    Err(e) => ("Ошибка", e),
                }
            };
            result
                .push(json!({"key":key,"name":row.s("name"),"outcome":outcome,"message":message}));
        }
        Ok(V::Array(result))
    }

    pub(super) async fn admin(&mut self, op: &str, d: &V) -> R<V> {
        let path = d.s("section");
        let sec = section(path)?;
        let ctx = &d["ctx"];
        let row = &d["row"];
        let key = sec.s("key");
        let mode = sec.s("mode");
        match op {
            "capabilities" => {
                return Ok(json!(self
                    .caps
                    .0
                    .iter()
                    .map(|(k, s)| format!(
                        "{k} · {}\n{}",
                        s.help,
                        s.params
                            .keys()
                            .map(|k| format!("--{k}"))
                            .collect::<Vec<_>>()
                            .join(", ")
                    ))
                    .collect::<Vec<_>>()
                    .join("\n\n")))
            }
            "list" => {
                if path == "counter values" {
                    return Ok(V::Array(
                        self.query(path, ctx, one("counter", d.s("counter")))
                            .await?,
                    ));
                }
                if path == "service list"
                    && ctx.s("manager").is_empty()
                    && self.caps.has("manager list")
                {
                    let mut rows = vec![];
                    for m in self.list("manager list", ctx).await? {
                        let mut scope = ctx.clone();
                        scope["manager"] = m["manager"].clone();
                        rows.extend(self.list(path, &scope).await?);
                    }
                    return Ok(V::Array(rows));
                }
                if mode == "session" && !d["criteria"].is_null() {
                    return self.grouped(op, sec, ctx, d).await;
                }
                return Ok(V::Array(self.list(path, ctx).await?));
            }
            "ibAuth" => {
                let (user, pwd, remember) =
                    self.store
                        .lock()
                        .unwrap()
                        .auth(&self.id, ctx.s("cluster"), row.s(key));
                return Ok(json!({"user":user,"remember":remember,"stored":!pwd.is_empty()}));
            }
            "restrictions" => {
                return Ok(restrictions(
                    &self.read(sec, ctx, row).await.unwrap_or_default(),
                ))
            }
            "delete" => return Ok(json!(self.remove(sec, ctx, row, None).await?)),
            "batch" | "cleanup" => return self.grouped(op, sec, ctx, d).await,
            "apply" if matches!(mode, "rule" | "service-setting") => {
                return Ok(json!(
                    self.execute(&format!("{mode} apply"), ctx, Fields::new())
                        .await?
                ))
            }
            "profileExport" | "profilePlan" | "profileApply" => return self.profiles(op, d).await,
            "properties" | "save" | "preview" => {}
            _ => return Err("Операция недоступна.".into()),
        }
        let manual = !d.s("command").is_empty();
        let create = row.is_null();
        let cmd = if manual {
            d.s("command")
        } else if create {
            sec.s("createCommand")
        } else {
            sec.s("updateCommand")
        };
        let spec = if create || manual {
            Some(self.caps.spec(cmd)?)
        } else {
            self.caps.0.get(cmd)
        };
        if op == "properties" {
            let current = if create || manual {
                row.clone()
            } else {
                self.read(sec, ctx, row).await?
            };
            let fields = form(spec, sec, ctx, &current, manual);
            return Ok(
                json!({"row":current,"fields":fields,"readOnly":spec.is_none(),"command":spec.map(|_|cmd),"help":spec.map(|s|&s.help).cloned().unwrap_or_default()}),
            );
        }
        let spec = spec.ok_or("Раздел доступен только для чтения.")?;
        if manual && self.cfg.use_windows_authentication {
            return Err("Произвольные команды доступны через RAC.".into());
        }
        let mut vars = self.store.lock().unwrap().vars();
        for k in ["cluster", "infobase", "server", "profile"] {
            vars.insert(k.into(), ctx.s(k).into());
        }
        vars.insert("rac".into(), self.cfg.rac_path.clone());
        vars.insert("endpoint".into(), self.endpoint().into());
        let mut fields = Fields::new();
        let repeat = !manual
            && !create
            && (matches!(mode, "counter" | "limit" | "rule") || path.starts_with("profile acl "));
        for f in form(Some(spec), sec, ctx, row, manual) {
            let k = f.s("name");
            let input = d["values"][k].as_str().filter(|_| !f.b("locked"));
            if f.b("locked") {
                fields.insert(k.into(), row.s(k).into());
                continue;
            }
            if input.is_none() && !f.b("required") && (!repeat || row[k].is_null() || secret(k)) {
                continue;
            }
            let raw = input.unwrap_or_else(|| f.s("value"));
            let mut val = if secret(k) {
                raw.to_string()
            } else {
                expand(raw, &vars)?
            };
            if f.b("isFlag") {
                if matches!(val.as_str(), "true" | "yes" | "1" | FLAG) {
                    fields.insert(k.into(), FLAG.into());
                }
                continue;
            }
            if f.b("required") && k != "filter" && val.is_empty() {
                return Err(format!("Заполните «{}».", f.s("label")));
            }
            if val.is_empty() && (secret(k) || create && !f.b("required") && input.is_none()) {
                continue;
            }
            let syntax = f.s("syntax");
            if !val.is_empty()
                && val != "current-call"
                && (syntax.starts_with("<number")
                    || matches!(
                        syntax,
                        "<seconds>"
                            | "<milliseconds>"
                            | "<bytes>"
                            | "<port>"
                            | "<Kb>"
                            | "<num>"
                            | "<priority>"
                    ))
            {
                val = val.replace(',', ".");
                if !val.parse::<f64>().is_ok_and(f64::is_finite) {
                    return Err(format!("Укажите число для «{}».", label(k)));
                }
                if syntax == "<port>" && val.parse::<u16>().is_err() {
                    return Err("Порт должен быть целым числом от 0 до 65535.".into());
                }
            }
            if syntax == "<uuid>" && !val.is_empty() && !profile::uuid(&val) {
                return Err(format!("Укажите UUID для «{}».", label(k)));
            }
            fields.insert(k.into(), val);
        }
        let physical = d.b("physical");
        if physical {
            if !create || manual || cmd != "infobase create" || self.cfg.use_windows_authentication
            {
                return Err("Физическое создание базы доступно через RAC/RAS.".into());
            }
            for k in ["name", "dbms", "db-server", "db-name"] {
                if fields.get(k).is_none_or(|v| v.trim().is_empty()) {
                    return Err(format!("Заполните «{}».", label(k)));
                }
            }
            fields.insert("create-database".into(), FLAG.into());
        }
        if op == "preview" {
            return Ok(json!(self.preview(cmd, ctx, fields)?));
        }
        if !manual {
            if !create {
                if self.read(sec, ctx, row).await? != *row {
                    return Err(STALE.into());
                }
            } else {
                let k = if physical { "name" } else { key };
                if let Some(v) = fields.get(k) {
                    if self.list(path, ctx).await?.iter().any(|r| {
                        r.s(k) == v || physical && r.s(k).to_lowercase() == v.to_lowercase()
                    }) {
                        return Err("Объект уже существует. Обновите список.".into());
                    }
                }
            }
        }
        let reply = self.execute(cmd, ctx, fields).await?;
        Ok(if manual {
            json!(reply)
        } else {
            json!("Изменения сохранены.")
        })
    }
}
