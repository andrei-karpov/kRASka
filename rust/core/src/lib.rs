//! Read-only RAC protocol. Neither the executable nor command names come from the webview.
use serde::Serialize;
use std::collections::BTreeMap;
use std::path::PathBuf;
use std::process::Stdio;
use std::time::Duration;
use tokio::process::Command;

pub type Result<T> = std::result::Result<T, String>;

pub fn decode(bytes: &[u8]) -> String {
    match std::str::from_utf8(bytes) {
        Ok(s) => s.trim_start_matches('\u{feff}').to_owned(),
        Err(_) => encoding_rs::IBM866
            .decode_without_bom_handling(bytes)
            .0
            .into_owned(),
    }
}

fn keyword(s: &str) -> bool {
    s.starts_with(|c: char| c.is_ascii_lowercase())
        && s.bytes().all(|b| b.is_ascii_lowercase() || b == b'-')
}

pub fn modes(root: &str) -> Result<Vec<String>> {
    let found: Vec<_> = root
        .lines()
        .filter_map(|line| {
            let (key, tail) = line.split_once(char::is_whitespace)?;
            (key != "help" && keyword(key) && tail.starts_with(char::is_whitespace))
                .then(|| key.to_owned())
        })
        .collect();
    if found.is_empty() {
        return Err("Не удалось распознать справку RAC.".into());
    }
    Ok(found)
}

pub fn commands(mode: &str, page: &str) -> Vec<String> {
    let mut list = vec![mode.to_string()];
    let mut stack = vec![(0, mode.to_string())];
    let mut started = false;
    for line in page.lines() {
        let key = line.trim();
        if matches!(key, "Команды:" | "Commands:") {
            started = true;
            continue;
        }
        let indent = line.len() - line.trim_start().len();
        if !started || indent == 0 || !keyword(key) {
            continue;
        }
        while stack.last().is_some_and(|(level, _)| *level >= indent) {
            stack.pop();
        }
        let name = format!("{} {}", stack[stack.len() - 1].1, key);
        stack.push((indent, name.clone()));
        list.push(name);
    }
    list
}

#[derive(Debug, Serialize, PartialEq, Eq)]
pub struct Cluster {
    pub id: String,
    pub name: String,
    pub host: String,
    pub port: u16,
}

fn cluster(row: &BTreeMap<&str, String>) -> Result<Cluster> {
    let invalid = || "Некорректная запись кластера в ответе RAC.".to_string();
    let field = |key: &str| {
        row.get(key)
            .filter(|v| !v.trim().is_empty())
            .cloned()
            .ok_or_else(invalid)
    };
    Ok(Cluster {
        id: field("cluster")?,
        name: row.get("name").cloned().unwrap_or_default(),
        host: field("host")?,
        port: field("port")?
            .parse::<u16>()
            .ok()
            .filter(|n| *n > 0)
            .ok_or_else(invalid)?,
    })
}

pub fn clusters(raw: &str) -> Result<Vec<Cluster>> {
    let mut all = Vec::new();
    let mut row = BTreeMap::new();
    let mut column = None;
    let mut last = None;
    let mut blanks = 0;
    for line in raw.lines() {
        if line.is_empty() {
            blanks += 1;
            continue;
        }
        let pair = line.split_once(':').filter(|(left, _)| {
            let key = left.trim();
            column.is_none_or(|n| n == left.len())
                && key.starts_with(|c: char| c.is_ascii_alphabetic())
                && key
                    .bytes()
                    .all(|ch| ch.is_ascii_alphanumeric() || matches!(ch, b'-' | b'_'))
        });
        if let Some((left, right)) = pair {
            let key = left.trim();
            if row.contains_key(key) {
                all.push(cluster(&row)?);
                row.clear();
            } else if let Some(previous) = last {
                if let Some(v) = row.get_mut(previous) {
                    v.push_str(&"\n".repeat(blanks));
                }
            }
            column = Some(left.len());
            let text = right.strip_prefix(' ').unwrap_or(right).trim_end();
            let value = if matches!(key, "name" | "host") {
                text.strip_prefix('"')
                    .and_then(|v| v.strip_suffix('"'))
                    .map(|v| v.replace("\"\"", "\""))
                    .unwrap_or_else(|| text.to_owned())
            } else {
                text.to_string()
            };
            row.insert(key, value);
            last = Some(key);
        } else if let Some(value) = last.and_then(|k| row.get_mut(k)) {
            value.push_str(&"\n".repeat(blanks + 1));
            value.push_str(line);
        } else if !line.trim().is_empty() {
            return Err("Не удалось распознать ответ RAC.".into());
        }
        blanks = 0;
    }
    if !row.is_empty() {
        all.push(cluster(&row)?);
    }
    Ok(all)
}

pub struct Endpoint(String);
impl Endpoint {
    pub fn new(host: &str, port: u16) -> Result<Self> {
        if port == 0
            || host.len() > 253
            || host.split('.').any(|label| {
                label.is_empty()
                    || label.len() > 63
                    || label.starts_with('-')
                    || label.ends_with('-')
                    || !label
                        .chars()
                        .all(|c| c.is_alphanumeric() || c == '-' || c == '_')
            })
        {
            return Err("Укажите имя узла или IPv4 и порт от 1 до 65535.".into());
        }
        Ok(Self(format!("{host}:{port}")))
    }
}

#[derive(Debug, Serialize)]
pub struct Capabilities {
    pub modes: Vec<String>,
    pub commands: Vec<String>,
}
#[derive(Debug, Serialize)]
pub struct Snapshot {
    pub capabilities: Capabilities,
    pub clusters: Vec<Cluster>,
}

pub struct Rac {
    exe: PathBuf,
}

fn cluster_commands(page: &str) -> Result<Vec<String>> {
    let paths = commands("cluster", page);
    if paths.iter().any(|m| m == "cluster list") {
        Ok(paths)
    } else {
        Err("Выбранный RAC не поддерживает команду cluster list.".into())
    }
}
impl Rac {
    pub fn new(exe: PathBuf) -> Self {
        Self { exe }
    }
    pub async fn invoke(&self, args: &[String]) -> Result<String> {
        self.run(&args.iter().map(String::as_str).collect::<Vec<_>>())
            .await
    }
    async fn run(&self, args: &[&str]) -> Result<String> {
        let mut cmd = Command::new(&self.exe);
        cmd.args(args).kill_on_drop(true).stdin(Stdio::null());
        #[cfg(windows)]
        cmd.creation_flags(0x0800_0000); // CREATE_NO_WINDOW
        run_process(cmd, Duration::from_secs(45)).await
    }
    pub async fn probe(&self) -> Result<Capabilities> {
        let available = modes(&self.run(&["help"]).await?)?;
        let missing = || "Выбранный RAC не поддерживает команду cluster list.".to_string();
        if !available.iter().any(|m| m == "cluster") {
            return Err(missing());
        }
        let paths = cluster_commands(&self.run(&["help", "cluster"]).await?)?;
        Ok(Capabilities {
            modes: available,
            commands: paths,
        })
    }
    pub async fn read(&self, endpoint: &Endpoint) -> Result<Snapshot> {
        let capabilities = self.probe().await?;
        let result = self.run(&["cluster", "list", &endpoint.0]).await?;
        Ok(Snapshot {
            capabilities,
            clusters: clusters(&result)?,
        })
    }
}

// Dropping the output future kills only the RAC child, never the RAS server.
async fn run_process(mut cmd: Command, deadline: Duration) -> Result<String> {
    let out = tokio::time::timeout(deadline, cmd.kill_on_drop(true).output())
        .await
        .map_err(|_| "RAC не ответил вовремя. Проверьте адрес и порт RAS.")?
        .map_err(|_| "Не удалось запустить RAC. Проверьте установку платформы и права.")?;
    if !out.status.success() {
        let reason = decode(&out.stderr);
        let detail = reason
            .lines()
            .find(|line| !line.trim().is_empty())
            .unwrap_or("Проверьте доступность RAS и права.")
            .chars()
            .take(240)
            .collect::<String>();
        return Err(format!(
            "Ошибка RAC ({}). {}",
            out.status.code().unwrap_or(-1),
            detail
        ));
    }
    Ok(decode(&out.stdout))
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn nested_list_does_not_authorize_cluster_list() {
        let nested = "Команды:\n    admin\n        list";
        assert!(cluster_commands(nested).is_err());
        assert!(cluster_commands(&format!("{nested}\n    list")).is_ok());
    }
    #[tokio::test]
    async fn nonzero_and_timeout() {
        let mut failure = Command::new(std::env::current_exe().unwrap());
        failure.arg("--unknown-test-flag");
        assert!(run_process(failure, Duration::from_secs(10))
            .await
            .unwrap_err()
            .contains("Ошибка RAC"));
        let mut hanging = Command::new(std::env::current_exe().unwrap());
        hanging.args(["--ignored", "--exact", "tests::wait_for_timeout"]);
        assert!(run_process(hanging, Duration::from_millis(100))
            .await
            .unwrap_err()
            .contains("вовремя"));
    }
    #[test]
    #[ignore = "child of timeout test"]
    fn wait_for_timeout() {
        std::thread::sleep(Duration::from_secs(6));
    }
}
