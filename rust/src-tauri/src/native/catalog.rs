use super::*;
#[derive(Default, Clone)]
pub(super) struct Param {
    pub syntax: String,
    pub text: String,
}
impl Param {
    pub fn required(&self) -> bool {
        let s = self.text.to_lowercase();
        s.starts_with("(обязательн") || s.starts_with("(required)") || s.starts_with("required ")
    }
    pub fn choices(&self) -> Vec<&str> {
        let s = self.syntax.trim_matches(['<', '>']).trim();
        let slash: Vec<_> = s.split('/').map(str::trim).collect();
        if pair(&slash).is_some() {
            return slash;
        }
        if !s.contains('|')
            || ["[", "name", "number", "seconds"]
                .iter()
                .any(|e| s.contains(e))
        {
            return vec![];
        }
        s.split('|').map(str::trim).collect()
    }
}
pub(super) fn pair<'a>(opts: &[&'a str]) -> Option<(&'a str, &'a str)> {
    if opts.len() != 2 {
        return None;
    }
    for (p, n) in [(opts[0], opts[1]), (opts[1], opts[0])] {
        let (a, b) = (p.to_ascii_lowercase(), n.to_ascii_lowercase());
        if matches!(
            (a.as_str(), b.as_str()),
            ("yes", "no")
                | ("true", "false")
                | ("on", "off")
                | ("1", "0")
                | ("enable", "disable")
                | ("enabled", "disabled")
                | ("allow", "deny")
                | ("allowed", "denied")
                | ("all", "none")
        ) || ["not-", "no-", "non-"]
            .iter()
            .any(|prefix| b.strip_prefix(prefix) == Some(&a))
        {
            return Some((p, n));
        }
    }
    None
}
#[derive(Default, Clone)]
pub(super) struct Spec {
    pub help: String,
    pub params: BTreeMap<String, Param>,
}
#[derive(Default)]
pub(super) struct Caps(pub BTreeMap<String, Spec>);
impl Caps {
    pub fn has(&self, cmd: &str) -> bool {
        self.0.contains_key(cmd)
    }
    pub fn spec(&self, cmd: &str) -> R<&Spec> {
        self.0
            .get(cmd)
            .ok_or_else(|| format!("Команда «{cmd}» недоступна на выбранной платформе."))
    }
    pub fn parse(&mut self, mode: &str, text: &str) {
        let mut stack = vec![(0, mode.to_string())];
        let mut commands = false;
        let mut pending = String::new();
        self.0.entry(mode.to_owned()).or_default();
        for line in text.lines() {
            let key = line.trim();
            if matches!(key, "Команды:" | "Commands:") {
                commands = true;
                pending.clear();
                continue;
            }
            let level = line.len() - line.trim_start().len();
            let option = key
                .strip_prefix("--")
                .map(|v| v.split_once('=').unwrap_or((v, "")))
                .filter(|(k, _)| {
                    !matches!(*k, "help" | "version")
                        && k.starts_with(|c: char| c.is_ascii_alphabetic())
                        && k.bytes().all(|c| c.is_ascii_alphanumeric() || c == b'-')
                });
            let node = commands
                && level > 0
                && key.starts_with(|c: char| c.is_ascii_lowercase())
                && key.bytes().all(|c| c.is_ascii_lowercase() || c == b'-');
            if option.is_some() || node {
                while stack.len() > 1 && stack.last().unwrap().0 >= level {
                    stack.pop();
                }
            }
            let path = &stack.last().unwrap().1;
            if let Some((name, syntax)) = option {
                pending = name.into();
                self.0.get_mut(path).unwrap().params.insert(
                    pending.clone(),
                    Param {
                        syntax: syntax.trim().into(),
                        text: String::new(),
                    },
                );
            } else if node {
                let child = format!("{path} {key}");
                self.0.entry(child.clone()).or_default();
                stack.push((level, child));
                pending.clear();
            } else if level > 0 && !key.is_empty() && !key.ends_with(':') {
                let spec = self.0.get_mut(path).unwrap();
                if let Some(o) = spec.params.get_mut(&pending) {
                    if !o.text.is_empty() {
                        o.text.push(' ')
                    }
                    o.text.push_str(key)
                } else if commands && spec.help.is_empty() {
                    spec.help = key.into()
                }
            }
        }
        // Options of an enclosing command also apply to its children.
        let paths = self
            .0
            .keys()
            .filter(|p| p.starts_with(&format!("{mode} ")))
            .cloned()
            .collect::<Vec<_>>();
        for p in paths {
            let parent = p.rsplit_once(' ').unwrap().0;
            let mut inherited = self.0[parent].params.clone();
            let target = self.0.get_mut(&p).unwrap();
            inherited.append(&mut target.params);
            target.params = inherited;
        }
    }
    pub async fn discover(exe: &Path) -> R<Self> {
        let rac = kraska_core::Rac::new(exe.into());
        let modes = kraska_core::modes(&rac.invoke(&["help".into()]).await?)?;
        let mut caps = Self::default();
        for batch in modes.chunks(4) {
            let mut jobs = tokio::task::JoinSet::new();
            for mode in batch {
                let m = mode.clone();
                let cli = kraska_core::Rac::new(exe.into());
                jobs.spawn(async move {
                    let result = cli.invoke(&["help".into(), m.clone()]).await;
                    (m, result)
                });
            }
            while let Some(task) = jobs.join_next().await {
                let (m, page) = task.map_err(|e| e.to_string())?;
                caps.parse(&m, &page?);
            }
        }
        caps.spec("cluster list")?;
        Ok(caps)
    }
}
pub(super) fn records(raw: &str) -> R<Vec<V>> {
    let mut rows = vec![];
    let mut row = json!({});
    let mut column = None;
    let mut last = String::new();
    let mut blanks = 0;
    for line in raw.lines() {
        if line.is_empty() {
            blanks += 1;
            continue;
        }
        if let Some((head, tail)) = line.split_once(':').filter(|(left, _)| {
            let key = left.trim();
            column.is_none_or(|n| n == left.len())
                && key.starts_with(|c: char| c.is_ascii_alphabetic())
                && key
                    .bytes()
                    .all(|b| b.is_ascii_alphanumeric() || b == b'-' || b == b'_')
        }) {
            let key = head.trim();
            if row.get(key).is_some() {
                rows.push(row);
                row = json!({})
            } else if blanks > 0 && !last.is_empty() {
                row[&last] = json!(format!("{}{}", row.s(&last), "\n".repeat(blanks)));
            }
            column = Some(head.len());
            let value = tail.strip_prefix(' ').unwrap_or(tail);
            let value = if key == "hash" {
                value
            } else {
                value.trim_end()
            };
            row[key] = if matches!(
                key,
                "name" | "host" | "user-name" | "os-user" | "infobase-name"
            ) && value.len() >= 2
                && value.starts_with('"')
                && value.ends_with('"')
            {
                json!(value[1..value.len() - 1].replace("\"\"", "\""))
            } else {
                json!(value)
            };
            last = key.into();
        } else if !last.is_empty() {
            row[&last] = json!(format!(
                "{}{}{}",
                row.s(&last),
                "\n".repeat(blanks + 1),
                line
            ))
        } else if !line.trim().is_empty() {
            return Err("Нераспознанная строка в ответе RAC.".into());
        }
        blanks = 0;
    }
    if !last.is_empty() {
        rows.push(row)
    }
    Ok(rows)
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn nested_help_and_server_checksum() {
        let mut caps = Caps::default();
        caps.parse(
            "profile",
            include_str!("../../../../tests/Fixtures/rac-help/8.3.27.2342/profile.txt"),
        );
        let s = caps.spec("profile acl module update").unwrap();
        for k in ["name", "descr", "hash", "cluster"] {
            assert!(s.params.contains_key(k), "{k}");
        }
        assert!(s.params["name"].required());
        assert_eq!(
            pair(&["not-analyze", "analyze"]),
            Some(("analyze", "not-analyze"))
        );
        let rows =
            records("name  : \"Отчёт\"\ndescr : 1\n\n2\nhash  : test! \n\nname  : Б\nhash  : \n")
                .unwrap();
        assert_eq!(rows.len(), 2);
        assert_eq!(rows[0].s("hash"), "test! ");
        assert_eq!(rows[1]["hash"], "");
    }
}
