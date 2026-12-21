use super::*;
use chrono::{Local, NaiveDateTime};
use sha2::{Digest, Sha256};
use std::io::Read;

pub(super) fn matches(c: &V, row: &V, map: &Fields) -> bool {
    let base = row.s("infobase");
    let name = map.get(base).map(String::as_str).unwrap_or_default();
    let contains = |key, s: &str| s.to_lowercase().contains(&c.s(key).to_lowercase());
    let excluded = |key, values: &[&str]| {
        c.s(key)
            .split([',', ';', '\n'])
            .map(str::trim)
            .any(|s| !s.is_empty() && values.iter().any(|v| s.to_lowercase() == v.to_lowercase()))
    };
    if !contains("base", &format!("{base} {name} {}", row.s("infobase-name")))
        || !contains("user", row.s("user-name"))
        || !contains("app", row.s("app-id"))
        || excluded("excludedUsers", &[row.s("user-name")])
        || excluded("excludedBases", &[base, name, row.s("infobase-name")])
        || excluded("excludedApps", &[row.s("app-id")])
    {
        return false;
    }
    let num = |key| {
        row.s(key)
            .replace(',', ".")
            .parse::<f64>()
            .ok()
            .filter(|x| x.is_finite())
            .unwrap_or_default()
    };
    let sleeping = matches!(row.s("hibernate"), "yes" | "true" | "1");
    let current = num("call-duration-current");
    if matches!(c.s("state"), "sleeping") && !sleeping
        || c.s("state") == "active" && sleeping
        || c.s("state") == "long" && current <= 0.0
        || current < c["minCurrentCallSeconds"].as_f64().unwrap_or_default()
    {
        return false;
    }
    let min = c["minSleepMinutes"].as_f64().unwrap_or_default();
    if min <= 0.0 {
        return true;
    }
    let mut duration = num("hibernate-duration");
    if duration == 0.0 {
        for fmt in [
            "%Y-%m-%dT%H:%M:%S%.f",
            "%Y-%m-%d %H:%M:%S",
            "%d.%m.%Y %H:%M:%S",
        ] {
            if let Ok(date) = NaiveDateTime::parse_from_str(row.s("last-active-at"), fmt) {
                duration = (Local::now().naive_local() - date).num_seconds() as f64;
                break;
            }
        }
    }
    sleeping && duration >= 60.0 * min
}
pub(super) struct Journal(Mutex<Vec<V>>, PathBuf);
impl Journal {
    pub fn new(dir: PathBuf) -> Self {
        let path = dir.join("operations.jsonl");
        let mut rows: Vec<V> = std::fs::read_to_string(&path)
            .unwrap_or_default()
            .lines()
            .rev()
            .take(1000)
            .filter_map(|s| serde_json::from_str(s).ok())
            .collect();
        rows.reverse();
        Self(Mutex::new(rows), path)
    }
    pub fn push(&self, endpoint: &str, cmd: &str, result: &R<String>, duration: Duration) {
        // Never persist RAC arguments, credentials or command output.
        let entry = json!({"time":Local::now().to_rfc3339(),"server":endpoint,"command":cmd,"outcome":if result.is_ok(){"Выполнено"}else{"Ошибка"},"milliseconds":duration.as_millis(),"preview":cmd,"details":if result.is_ok(){""}else{"Команда завершилась с ошибкой."}});
        let mut rows = self.0.lock().unwrap();
        if rows.len() == 1000 {
            rows.remove(0);
        }
        rows.push(entry.clone());
        if let Some(dir) = self.1.parent() {
            let _ = std::fs::create_dir_all(dir);
        }
        if self.1.metadata().is_ok_and(|m| m.len() > 4 * 1024 * 1024) {
            let _ = atomic(&self.1, lines(&rows).as_bytes(), true);
        } else if let Ok(mut f) = std::fs::OpenOptions::new()
            .append(true)
            .create(true)
            .open(&self.1)
        {
            let _ = writeln!(f, "{entry}");
        }
    }
    pub fn entries(&self) -> V {
        V::Array(self.0.lock().unwrap().iter().rev().cloned().collect())
    }
}
fn lines(rows: &[V]) -> String {
    rows.iter().map(|r| format!("{r}\n")).collect()
}
fn quote(raw: &str) -> String {
    let guard = if raw.trim_start().starts_with(['=', '+', '-', '@']) && raw.parse::<f64>().is_err()
        || raw.starts_with(['\t', '\r'])
    {
        "'"
    } else {
        ""
    };
    format!("\"{guard}{}\"", raw.replace('"', "\"\""))
}
fn xlsx(rows: &[Vec<&str>]) -> R<Vec<u8>> {
    use zip::{write::SimpleFileOptions, ZipWriter};
    let mut z = ZipWriter::new(std::io::Cursor::new(Vec::new()));
    let mut part = |file: &str, body: &str| -> R<()> {
        z.start_file(file, SimpleFileOptions::default())
            .map_err(|e| e.to_string())?;
        z.write_all(body.as_bytes()).map_err(|e| e.to_string())
    };
    part(
        "[Content_Types].xml",
        r#"<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/></Types>"#,
    )?;
    part(
        "_rels/.rels",
        r#"<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>"#,
    )?;
    part(
        "xl/workbook.xml",
        r#"<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="kRASka" sheetId="1" r:id="rId1"/></sheets></workbook>"#,
    )?;
    part(
        "xl/_rels/workbook.xml.rels",
        r#"<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/></Relationships>"#,
    )?;
    let mut sheet = String::from(
        r#"<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>"#,
    );
    for (i, row) in rows.iter().enumerate() {
        sheet.push_str("<row>");
        for v in row {
            if i > 0
                && v.parse::<f64>().is_ok_and(f64::is_finite)
                && v.len() < 16
                && !v.starts_with('0')
            {
                sheet.push_str(&format!("<c><v>{v}</v></c>"));
            } else {
                let value = v
                    .chars()
                    .filter(|&c| c >= ' ' || matches!(c, '\r' | '\n' | '\t'))
                    .collect::<String>()
                    .replace('&', "&amp;")
                    .replace('<', "&lt;")
                    .replace('>', "&gt;");
                sheet.push_str(&format!(
                    r#"<c t="inlineStr"><is><t xml:space="preserve">{value}</t></is></c>"#
                ));
            }
        }
        sheet.push_str("</row>");
    }
    sheet.push_str("</sheetData></worksheet>");
    part("xl/worksheets/sheet1.xml", &sheet)?;
    Ok(z.finish().map_err(|e| e.to_string())?.into_inner())
}
fn export(path: &Path, d: &V) -> R<()> {
    let fields = d["fields"]
        .rows()
        .iter()
        .filter_map(V::as_str)
        .collect::<Vec<_>>();
    let rows = d["rows"].rows();
    let ext = path
        .extension()
        .and_then(|e| e.to_str())
        .unwrap_or("")
        .to_ascii_lowercase();
    if matches!(ext.as_str(), "json" | "jsonl") {
        let values = rows
            .iter()
            .map(|r| V::Object(fields.iter().map(|&f| (f.into(), json!(r.s(f)))).collect()))
            .collect::<Vec<_>>();
        if ext == "json" {
            return write_json(path, &V::Array(values), true);
        }
        return atomic(path, lines(&values).as_bytes(), true);
    }
    let mut table = vec![fields.iter().map(|f| label(f)).collect::<Vec<_>>()];
    table.extend(
        rows.iter()
            .map(|r| fields.iter().map(|f| r.s(f)).collect::<Vec<_>>()),
    );
    match ext.as_str() {
        "xlsx" => atomic(path, &xlsx(&table)?, true),
        "csv" => {
            let mut csv = String::from("\u{feff}");
            for row in table {
                csv.push_str(&row.into_iter().map(quote).collect::<Vec<_>>().join(";"));
                csv.push_str("\r\n");
            }
            atomic(path, csv.as_bytes(), true)
        }
        _ => Err("Выберите формат CSV, XLSX, JSON или JSONL.".into()),
    }
}

pub(super) struct Update {
    url: String,
    digest: String,
}
fn version(s: &str) -> Option<Vec<u32>> {
    s.trim_start_matches('v')
        .split('.')
        .map(|x| x.parse().ok())
        .collect()
}
fn check(repo: &str) -> R<(V, Option<Update>)> {
    let _ = rustls::crypto::ring::default_provider().install_default();
    if !regex::Regex::new(r"^[A-Za-z0-9_-][A-Za-z0-9._-]*/[A-Za-z0-9_-][A-Za-z0-9._-]*$")
        .unwrap()
        .is_match(repo)
    {
        return Err("Укажите владельца и репозиторий GitHub через /.".into());
    }
    let v = ureq::get(format!(
        "https://api.github.com/repos/{repo}/releases/latest"
    ))
    .header("User-Agent", "kRASka")
    .call()
    .map_err(|e| e.to_string())?
    .body_mut()
    .read_json::<V>()
    .map_err(|e| e.to_string())?;
    let tag = v.s("tag_name");
    if version(tag) <= version(env!("CARGO_PKG_VERSION")) {
        return Ok((json!({"update":null}), None));
    }
    for asset in v["assets"].rows() {
        let url = asset.s("browser_download_url");
        let file = asset.s("name");
        let f = file.to_ascii_lowercase();
        if !url.starts_with(&format!("https://github.com/{repo}/releases/download/"))
            || file.contains(['/', '\\'])
            || !f.contains("x64")
            || !f.contains("kraska")
            || f.contains("net8")
        {
            continue;
        }
        if if cfg!(windows) {
            f.contains("win") && f.ends_with(".zip")
        } else {
            f.contains("linux") && f.ends_with(".tar.gz")
        } {
            return Ok((
                json!({"update":{"version":tag,"fileName":file}}),
                Some(Update {
                    url: url.into(),
                    digest: asset.s("digest").to_owned(),
                }),
            ));
        }
    }
    Ok((json!({"update":{"version":tag}}), None))
}
fn download(asset: Update, path: &Path) -> R<V> {
    let mut temp = tempfile::NamedTempFile::new_in(path.parent().ok_or("Укажите путь.")?)
        .map_err(|e| e.to_string())?;
    let mut body = ureq::get(asset.url)
        .call()
        .map_err(|e| e.to_string())?
        .into_body()
        .into_reader();
    let mut digest = Sha256::new();
    let mut chunk = [0; 65536];
    loop {
        let n = body.read(&mut chunk).map_err(|e| e.to_string())?;
        if n == 0 {
            break;
        }
        digest.update(&chunk[..n]);
        temp.write_all(&chunk[..n]).map_err(|e| e.to_string())?;
    }
    if !asset.digest.is_empty() && asset.digest != format!("sha256:{:x}", digest.finalize()) {
        return Err("Контрольная сумма загруженного архива не совпадает.".into());
    }
    temp.persist(path).map_err(|e| e.to_string())?;
    Ok(json!(true))
}
#[cfg(not(windows))]
async fn service(_: &V) -> R<V> {
    Err("Управление службой доступно в Windows.".into())
}
#[cfg(windows)]
async fn service(d: &V) -> R<V> {
    let name = d.s("service");
    if name.is_empty() || name.contains(['/', '\\', '\n', '\r']) || name.len() > 256 {
        return Err("Укажите имя службы RAS.".into());
    }
    let exe = PathBuf::from(std::env::var_os("SystemRoot").ok_or("Не найден Windows.")?)
        .join("System32/sc.exe");
    let exe = &exe;
    let run = |cmd: &'static str| async move {
        let out = local_child(&exe)
            .args([cmd, name])
            .output()
            .await
            .map_err(|e| e.to_string())?;
        let text = String::from_utf8_lossy(&out.stdout).into_owned();
        if !out.status.success() {
            return Err(format!("Служба {name}: {text}"));
        }
        Ok(text)
    };
    let cfg = run("qc").await?;
    let action = d.s("action");
    if !action.is_empty() {
        if !cfg.to_lowercase().contains("ras.exe") {
            return Err("Выбрана не служба RAS.".into());
        }
        if !matches!(action, "start" | "stop" | "restart") {
            return Err("Неверное действие.".into());
        }
        if action == "restart" {
            run("stop").await?;
            let stopped = regex::Regex::new(r":\s*1\s+STOPPED").unwrap();
            for i in 0..60 {
                if stopped.is_match(&run("query").await?) {
                    break;
                }
                if i == 59 {
                    return Err("Служба не остановилась.".into());
                }
                tokio::time::sleep(Duration::from_millis(500)).await
            }
            run("start").await?;
        } else if action == "stop" {
            run("stop").await?;
        } else {
            run("start").await?;
        }
    }
    Ok(json!({"description":run("query").await?,"configuration":cfg}))
}
impl Engine {
    pub(super) async fn tool(&self, op: &str, d: V) -> R<V> {
        let path = PathBuf::from(d.s("file"));
        match op {
            "service" => service(&d).await,
            "journalSave" => {
                atomic(&path, lines(self.journal.entries().rows()).as_bytes(), true)?;
                Ok(json!(true))
            }
            "export" => {
                export(&path, &d)?;
                Ok(json!(true))
            }
            "updates" => {
                let (reply, asset) =
                    tauri::async_runtime::spawn_blocking(move || check(d.s("repository")))
                        .await
                        .map_err(|e| e.to_string())??;
                *self.update.lock().unwrap() = asset;
                Ok(reply)
            }
            _ => {
                let asset = self
                    .update
                    .lock()
                    .unwrap()
                    .take()
                    .ok_or("Сначала проверьте наличие обновлений.")?;
                tauri::async_runtime::spawn_blocking(move || download(asset, &path))
                    .await
                    .map_err(|e| e.to_string())?
            }
        }
    }
}
