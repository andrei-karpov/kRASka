use super::objects::one;
use super::*;
use base64::{engine::general_purpose::STANDARD as B64, Engine as _};
use serde::de::{Deserialize, Deserializer, Error, MapAccess, SeqAccess, Visitor};
use std::collections::{BTreeSet, HashSet};

const KINDS: [&str; 6] = ["directory", "com", "addin", "module", "app", "inet"];
const BOOL: [&str; 5] = [
    "config",
    "full-privileged-mode",
    "crypto",
    "right-extension",
    "all-modules-extension",
];
const LIST: [&str; 4] = [
    "privileged-mode-roles",
    "right-extension-definition-roles",
    "modules-available-for-extension",
    "modules-not-available-for-extension",
];
fn keys(kind: &str) -> &'static [&'static str] {
    match kind {
        "directory" => &[
            "alias",
            "descr",
            "physicalPath",
            "allowedRead",
            "allowedWrite",
        ],
        "com" => &["name", "descr", "fileName", "id", "host"],
        "addin" | "module" => &["name", "descr", "hash"],
        "app" => &["name", "descr", "wild"],
        "inet" => &["name", "descr", "protocol", "url", "port"],
        _ => unreachable!(),
    }
}
pub(super) fn uuid(s: &str) -> bool {
    s.len() == 36
        && s.bytes().enumerate().all(|(i, b)| {
            if matches!(i, 8 | 13 | 18 | 23) {
                b == b'-'
            } else {
                b.is_ascii_hexdigit()
            }
        })
}
// serde_json::Value by itself would silently accept the last of two keys.
struct Unique(V);
impl<'de> Deserialize<'de> for Unique {
    fn deserialize<D: Deserializer<'de>>(d: D) -> Result<Self, D::Error> {
        struct Check;
        impl<'de> Visitor<'de> for Check {
            type Value = Unique;
            fn expecting(&self, f: &mut std::fmt::Formatter) -> std::fmt::Result {
                f.write_str("JSON")
            }
            fn visit_map<A: MapAccess<'de>>(self, mut a: A) -> Result<Unique, A::Error> {
                let mut out = serde_json::Map::new();
                while let Some(k) = a.next_key::<String>()? {
                    if out.contains_key(&k) {
                        return Err(A::Error::custom(format!("Повторяется свойство «{k}».")));
                    }
                    out.insert(k, a.next_value::<Unique>()?.0);
                }
                Ok(Unique(V::Object(out)))
            }
            fn visit_seq<A: SeqAccess<'de>>(self, mut a: A) -> Result<Unique, A::Error> {
                let mut out = vec![];
                while let Some(v) = a.next_element::<Unique>()? {
                    out.push(v.0)
                }
                Ok(Unique(V::Array(out)))
            }
            fn visit_str<E: Error>(self, s: &str) -> Result<Unique, E> {
                Ok(Unique(json!(s)))
            }
            fn visit_u64<E: Error>(self, x: u64) -> Result<Unique, E> {
                Ok(Unique(json!(x)))
            }
            fn visit_i64<E: Error>(self, x: i64) -> Result<Unique, E> {
                Ok(Unique(json!(x)))
            }
            fn visit_f64<E: Error>(self, x: f64) -> Result<Unique, E> {
                Ok(Unique(json!(x)))
            }
            fn visit_bool<E: Error>(self, x: bool) -> Result<Unique, E> {
                Ok(Unique(json!(x)))
            }
            fn visit_unit<E: Error>(self) -> Result<Unique, E> {
                Ok(Unique(V::Null))
            }
        }
        d.deserialize_any(Check)
    }
}
fn check(v: &V, fields: &[&str], path: &str) -> R<()> {
    let obj = v
        .as_object()
        .ok_or_else(|| format!("{path}: требуется объект."))?;
    for f in fields {
        if v[*f].is_null() {
            return Err(format!("{path}: отсутствует поле «{f}»."));
        }
    }
    for k in obj.keys() {
        if !fields.contains(&k.as_str()) {
            return Err(format!("{path}: неизвестное поле «{k}»."));
        }
    }
    Ok(())
}
fn normalize(mut v: V, server: bool) -> R<V> {
    if let Some(schema) = v.as_object_mut().and_then(|o| o.remove("$schema")) {
        if !schema.is_string() {
            return Err("Проверьте $schema.".into());
        }
    }
    check(&v, &["schemaVersion", "profile"], "JSON")?;
    if v["schemaVersion"].as_f64() != Some(1.0) {
        return Err("Поддерживается schemaVersion = 1.".into());
    }
    v["schemaVersion"] = json!(1);
    let p = &mut v["profile"];
    check(
        p,
        &[&["descr", "acl"][..], &BOOL, &LIST].concat(),
        "profile",
    )?;
    if !p["descr"].is_string() {
        return Err("profile.descr: требуется строка.".into());
    }
    for k in BOOL {
        if !p[k].is_boolean() {
            return Err(format!("profile.{k}: требуется true или false."));
        }
    }
    for k in LIST {
        let mut seen = HashSet::new();
        for x in p[k]
            .as_array_mut()
            .ok_or_else(|| format!("profile.{k}: требуется массив."))?
        {
            let s = x.as_str().unwrap_or("").trim();
            if s.is_empty() || s.contains([';', '\n', '\r', '\0']) || !seen.insert(s.to_owned()) {
                return Err(format!(
                    "profile.{k}: нужны непустые уникальные строки без разделителей."
                ));
            }
            *x = json!(s);
        }
    }
    check(&p["acl"], &KINDS, "profile.acl")?;
    for k in KINDS {
        let sec = &mut p["acl"][k];
        let path = format!("profile.acl.{k}");
        check(sec, &["access", "items"], &path)?;
        if !matches!(sec.s("access"), "full" | "list") {
            return Err(format!("{path}.access: допустимы list и full."));
        }
        let items = sec["items"]
            .as_array_mut()
            .ok_or_else(|| format!("{path}.items: требуется массив."))?;
        let fields = keys(k);
        let key = fields[0];
        let mut names = HashSet::new();
        for (i, item) in items.iter_mut().enumerate() {
            let name = item.s(key).to_string();
            let path = format!("«{name}» ({path}.items[{i}])");
            if !names.insert(name) {
                return Err(format!("{path}: повторяется ключ."));
            }
            let expected = if server && fields.contains(&"hash") && item.get("hash").is_none() {
                &fields[..2]
            } else {
                fields
            };
            check(item, expected, &path)?;
            for &f in expected {
                let s = item.s(f);
                let valid = match f {
                    "allowedRead" | "allowedWrite" => item[f].is_boolean(),
                    "port" => {
                        let n = item[f].as_f64().unwrap_or(-1.0);
                        if n.fract() == 0.0 && (0.0..=65535.0).contains(&n) {
                            item[f] = json!(n as u16);
                            true
                        } else {
                            false
                        }
                    }
                    "hash" => {
                        if !server && (!item[f].is_string() || B64.decode(s).is_err()) {
                            return Err(format!("{path}.hash: для загрузки требуется канонический Base64 без пробелов или пустая строка."));
                        }
                        true
                    }
                    "id" if item[f].is_string() && (s.is_empty() || uuid(s)) => {
                        item[f] = json!(if s.is_empty() {
                            "00000000-0000-0000-0000-000000000000".into()
                        } else {
                            s.to_ascii_lowercase()
                        });
                        true
                    }
                    "id" => false,
                    _ => {
                        item[f].is_string()
                            && (matches!(f, "descr" | "fileName" | "host") || !s.trim().is_empty())
                    }
                };
                if !valid {
                    return Err(format!("{path}.{f}: недопустимое значение."));
                }
            }
        }
        items.sort_by(|x, y| x.s(key).cmp(y.s(key)));
    }
    Ok(v)
}
fn parse(s: &str) -> R<V> {
    let doc = serde_json::from_str::<Unique>(s.trim_start_matches('\u{feff}'))
        .map_err(|e| e.to_string())?;
    normalize(doc.0, false)
}
fn acl<'a>(doc: &'a V, k: &str) -> &'a V {
    &doc["profile"]["acl"][k]
}
fn notice(v: &V) -> String {
    let mut messages = vec![];
    for (k, title) in [
        ("module", "Внешний модуль"),
        ("addin", "Внешняя компонента"),
    ] {
        for (i, row) in acl(v, k)["items"].rows().iter().enumerate() {
            let reason = match row["hash"].as_str() {
                None => "сервер не вернул поле hash".into(),
                Some("") => "хеш не задан".into(),
                Some(s) => match B64.decode(s) {
                    Err(_) => "нестандартная запись Base64".into(),
                    Ok(b) if b.len() == 20 => continue,
                    Ok(b) => format!("{} Б вместо 20 Б", b.len()),
                },
            };
            messages.push(format!(
                "{title} «{}» — {reason} (profile.acl.{k}.items[{i}].hash)",
                row.s("name")
            ));
        }
    }
    messages.join("\n")
}
fn scalar(v: &V) -> String {
    match v {
        V::Bool(b) => if *b { "yes" } else { "no" }.into(),
        V::Array(a) => a.iter().filter_map(V::as_str).collect::<Vec<_>>().join(";"),
        V::String(s) => s.clone(),
        _ => v.to_string(),
    }
}
fn index<'a>(v: &'a V, k: &str) -> BTreeMap<&'a str, &'a V> {
    acl(v, k)["items"]
        .rows()
        .iter()
        .map(|r| (r.s(keys(k)[0]), r))
        .collect()
}
pub(super) struct Plan {
    ctx: V,
    handle: String,
    source: PathBuf,
    name: String,
    before: V,
    desired: V,
}
impl Plan {
    fn summary(&self) -> String {
        let mut lines = vec![format!(
            "{} профиль «{}»",
            if self.before.is_null() {
                "Создать"
            } else {
                "Обновить"
            },
            self.name
        )];
        for k in KINDS {
            let old = index(&self.before, k);
            let new = index(&self.desired, k);
            let add = new.keys().filter(|n| !old.contains_key(**n)).count();
            let del = old.keys().filter(|n| !new.contains_key(**n)).count();
            let edit = new
                .iter()
                .filter(|(n, r)| old.get(**n).is_some_and(|x| x != *r))
                .count();
            let title = section(&format!("profile acl {k} list"))
                .map(|s| s.s("title"))
                .unwrap_or(k);
            lines.push(format!(
                "{title}: добавить {add}, изменить {edit}, удалить {del}"
            ));
        }
        lines.push(if self.before==self.desired{"Изменений нет."}else{"Профиль будет приведён к состоянию из JSON. Отсутствующие записи будут удалены, пустой items очистит список."}.into());
        lines.push(notice(&self.desired));
        lines.join("\n")
    }
}
struct Step {
    cmd: String,
    fields: Fields,
    undo: Option<(String, Fields)>,
    target: String,
}
fn record(k: &str, key: &str, v: Option<&V>) -> (String, Fields) {
    if let Some(item) = v {
        (
            format!("profile acl {k} update"),
            item.as_object()
                .unwrap()
                .iter()
                .map(|(f, v)| (f.clone(), scalar(v)))
                .collect(),
        )
    } else {
        (format!("profile acl {k} remove"), one(keys(k)[0], key))
    }
}

impl Session {
    async fn snapshot(&self, ctx: &V, name: &str) -> R<V> {
        let Some(row) = self
            .list("profile list", ctx)
            .await?
            .into_iter()
            .find(|r| r.s("name") == name)
        else {
            return Ok(V::Null);
        };
        let mut p = json!({"descr":row.s("descr"),"acl":{}});
        for k in BOOL {
            let source = if k == "full-privileged-mode" && row[k].is_null() {
                "priv"
            } else {
                k
            };
            p[k] = json!(matches!(row.s(source), "yes" | "true" | "1"))
        }
        for k in LIST {
            let mut seen = HashSet::new();
            p[k] = json!(row
                .s(k)
                .split(';')
                .map(str::trim)
                .filter(|s| !s.is_empty() && seen.insert(*s))
                .collect::<Vec<_>>());
        }
        let mut scope = ctx.clone();
        scope["profile"] = json!(name);
        for k in KINDS {
            let cmd = format!("profile acl {k} list");
            let mut items = vec![];
            if self.caps.has(&cmd) {
                for item in self.list(&cmd, &scope).await? {
                    let mut out = json!({});
                    for &f in keys(k) {
                        out[f] = match f {
                            "allowedRead" | "allowedWrite" => {
                                json!(matches!(item.s(f), "yes" | "1" | "true"))
                            }
                            "port" => json!(item
                                .s(f)
                                .parse::<u16>()
                                .map_err(|_| format!("Неверный порт у «{}».", item.s("name")))?),
                            "hash" if item.get(f).is_none() => continue,
                            _ => json!(item.s(f)),
                        };
                    }
                    items.push(out);
                }
            }
            p["acl"][k] = json!({"access":if row.s(k)=="full"{"full"}else{"list"},"items":items});
        }
        normalize(json!({"schemaVersion":1,"profile":p}), true)
    }
    async fn stable(&self, ctx: &V, name: &str) -> R<V> {
        let v = self.snapshot(ctx, name).await?;
        if v.is_null() {
            return Err("Профиль не найден. Обновите список.".into());
        }
        if self.snapshot(ctx, name).await? != v {
            return Err("Профиль изменился во время чтения. Повторите операцию.".into());
        }
        Ok(v)
    }
    fn changes(&self, before: &V, desired: &V, name: &str) -> R<Vec<Step>> {
        let mut steps = vec![];
        let mut access = vec![];
        for k in KINDS {
            let old = index(before, k);
            let new = index(desired, k);
            let cmd = format!("profile acl {k}");
            if !new.is_empty() || acl(desired, k).s("access") == "full" {
                self.caps.spec(&format!("{cmd} update"))?;
            }
            for key in old
                .keys()
                .chain(new.keys())
                .copied()
                .collect::<BTreeSet<_>>()
            {
                if old.get(key) == new.get(key) {
                    continue;
                }
                let (cmd, fields) = record(k, key, new.get(key).copied());
                let supported = &self.caps.spec(&cmd)?.params;
                for f in fields.keys() {
                    if !supported.contains_key(f) {
                        return Err(format!("«{key}» ({k}): не поддерживается поле {f}."));
                    }
                }
                steps.push(Step {
                    cmd,
                    fields,
                    undo: Some(record(k, key, old.get(key).copied())),
                    target: format!("{k} «{key}»"),
                });
            }
            let (prev, next) = (acl(before, k).s("access"), acl(desired, k).s("access"));
            if prev != next && !(before.is_null() && next == "list") {
                self.caps
                    .spec(&cmd)?
                    .params
                    .get("access")
                    .ok_or_else(|| format!("Не поддерживается изменение доступа {k}."))?;
                access.push(Step {
                    cmd: cmd.clone(),
                    fields: one("access", next),
                    undo: Some((cmd, one("access", prev))),
                    target: format!("Режим доступа {k}"),
                })
            }
        }
        steps.extend(access);
        let props = &self.caps.spec("profile update")?.params;
        let mut edits = one("name", name);
        let mut undo = edits.clone();
        for field in ["descr"].into_iter().chain(BOOL).chain(LIST) {
            let k = if field == "full-privileged-mode" && !props.contains_key(field) {
                "priv"
            } else {
                field
            };
            let value = &desired["profile"][field];
            let orig = &before["profile"][field];
            if !props.contains_key(k) {
                if !matches!(scalar(value).as_str(), "" | "no")
                    || !before.is_null() && orig != value
                {
                    return Err(format!(
                        "Выбранная платформа не поддерживает поле «{field}»."
                    ));
                }
                continue;
            }
            if orig != value {
                edits.insert(k.into(), scalar(value));
                undo.insert(k.into(), scalar(orig));
            }
        }
        if edits.len() > 1 {
            steps.push(Step {
                cmd: "profile update".into(),
                fields: edits,
                undo: Some(("profile update".into(), undo)),
                target: format!("Профиль «{name}»"),
            });
        }
        Ok(steps)
    }
    async fn restore(
        &self,
        ctx: &V,
        name: &str,
        baseline: &V,
        written: &[Step],
        new: bool,
    ) -> R<()> {
        let actual = self.snapshot(ctx, name).await?;
        if actual.is_null() {
            return if new {
                Ok(())
            } else {
                Err("Профиль удалён.".into())
            };
        }
        // Only undo changes whose current values still match the attempted writes.
        let delta = self.changes(baseline, &actual, name)?;
        let mut conflict = false;
        for s in delta.iter().rev() {
            if !written
                .iter()
                .any(|w| w.cmd == s.cmd && w.fields == s.fields)
            {
                conflict = true;
                continue;
            }
            if let Some((cmd, args)) = &s.undo {
                self.execute(cmd, ctx, args.clone()).await?;
            }
        }
        if conflict || self.snapshot(ctx, name).await? != *baseline {
            return Err("Профиль изменился. Чужие изменения сохранены.".into());
        }
        if new {
            self.execute("profile remove", ctx, one("name", name))
                .await?;
        }
        Ok(())
    }
    async fn apply_plan(&self, p: Plan, file: &Path) -> R<V> {
        let name = &p.name;
        let mut scope = p.ctx.clone();
        scope["profile"] = json!(name);
        let ctx = &scope;
        if self.snapshot(ctx, name).await? != p.before {
            return Err("Профиль изменился после проверки. Проверьте изменения заново.".into());
        }
        if p.before == p.desired {
            return Ok(json!("Изменений нет."));
        }
        let new = p.before.is_null();
        let baseline = if new {
            self.execute("profile update", ctx, one("name", name))
                .await?;
            self.stable(ctx, name).await?
        } else {
            if file.as_os_str().is_empty() || p.source == file {
                return Err("Выберите отдельный файл резервной копии.".into());
            }
            write_json(file, &p.before, false)?;
            if self.stable(ctx, name).await? != p.before {
                return Err("Профиль изменился во время сохранения копии.".into());
            }
            p.before
        };
        let mut written = vec![];
        let result = async {
            let changes = self.changes(&baseline, &p.desired, name)?;
            let mut check_acl = true;
            for step in changes {
                if check_acl && (step.cmd == "profile update" || step.fields.contains_key("access"))
                {
                    let fresh = self.snapshot(ctx, name).await?;
                    if fresh.is_null() {
                        return Err("Профиль удалён во время загрузки.".to_string());
                    }
                    let pending = self.changes(&baseline, &fresh, name)?;
                    if pending.len() != written.len()
                        || pending
                            .iter()
                            .zip(&written)
                            .any(|(a, b): (&Step, &Step)| a.cmd != b.cmd || a.fields != b.fields)
                    {
                        return Err("Профиль изменился во время загрузки.".into());
                    }
                    check_acl = false;
                }
                written.push(step);
                let step = written.last().unwrap();
                self.execute(&step.cmd, ctx, step.fields.clone())
                    .await
                    .map_err(|e| format!("{}: {e}", step.target))?;
            }
            if self.stable(ctx, name).await? != p.desired {
                return Err("Профиль после записи отличается от JSON.".into());
            }
            Ok(json!(if new {
                format!("Профиль «{name}» создан.")
            } else {
                format!("Профиль «{name}» обновлён. Копия: {}", file.display())
            }))
        }
        .await;
        if let Err(e) = &result {
            if let Err(error) = self.restore(ctx, name, &baseline, &written, new).await {
                return Err(format!(
                    "{e} Не удалось полностью восстановить профиль. {error}"
                ));
            }
        }
        result
    }
    pub(super) async fn profiles(&mut self, op: &str, d: &V) -> R<V> {
        let ctx = &d["ctx"];
        let path = Path::new(d.s("file"));
        match op {
            "profileExport" => {
                let name = d["row"].s("name");
                let doc = self
                    .stable(ctx, name)
                    .await
                    .map_err(|e| format!("Профиль «{name}». {e}"))?;
                write_json(path, &doc, true)?;
                Ok(json!({"warning":notice(&doc)}))
            }
            "profilePlan" => {
                self.plan = None;
                let name = d.s("name").trim();
                if name.is_empty() || name.contains(['\n', '\r', '\0']) {
                    return Err("Укажите имя профиля без перевода строки.".into());
                }
                let desired = parse(&std::fs::read_to_string(path).map_err(|e| e.to_string())?)
                    .map_err(|e| format!("Профиль «{name}». {e}"))?;
                let update = d.b("update");
                let before = if update {
                    self.stable(ctx, name).await?
                } else {
                    if !self.snapshot(ctx, name).await?.is_null() {
                        return Err("Профиль уже существует. Выберите обновление.".into());
                    }
                    V::Null
                };
                self.changes(&before, &desired, name)?;
                let plan = Plan {
                    ctx: ctx.clone(),
                    handle: id()?,
                    source: path.into(),
                    name: name.into(),
                    before,
                    desired,
                };
                let result = json!({"handle":plan.handle,"summary":plan.summary(),"noChanges":plan.before==plan.desired,"update":update});
                self.plan = Some(plan);
                Ok(result)
            }
            _ => {
                let plan = self
                    .plan
                    .take()
                    .filter(|p| p.handle == d.s("handle"))
                    .ok_or("Заново проверьте план.")?;
                self.apply_plan(plan, path).await
            }
        }
    }
}
