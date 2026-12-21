//! Native commands. Only OS-selected files are forwarded to the administration engine.
use crate::native::Engine;
use serde_json::{json, Value};
use std::{
    collections::HashMap,
    path::{Path, PathBuf},
    sync::{Mutex, OnceLock},
};
use tauri::State;
use tokio::sync::oneshot;
type Result<T> = std::result::Result<T, String>;
pub(super) const RAS: &str = if cfg!(windows) { "ras.exe" } else { "ras" };

#[derive(Default)]
pub struct Bridge {
    engine: OnceLock<Result<Engine>>,
    pending: Mutex<HashMap<u32, oneshot::Sender<()>>>,
}
impl Bridge {
    pub fn shutdown(&self) {
        if let Some(Ok(engine)) = self.engine.get() {
            engine.shutdown()
        }
    }
}
fn remember(tools: &Mutex<Vec<PathBuf>>, path: &Path, name: &str) {
    if path.is_absolute()
        && path.file_name().and_then(|s| s.to_str()) == Some(name)
        && path.is_file()
    {
        let mut known = tools.lock().unwrap();
        if !known.iter().any(|tool| tool == path) {
            known.push(path.to_owned());
        }
    }
}
async fn file_dialog(op: &str, data: &Value) -> Result<Option<PathBuf>> {
    #[cfg(test)]
    if let Some(name) = data["fixture"].as_str() {
        assert!(matches!(
            name,
            "export.json"
                | "backup.json"
                | "import.json"
                | "again.json"
                | "export.xlsx"
                | "export.csv"
                | "export.jsonl"
                | "journal.jsonl"
        ));
        return Ok(Some(
            PathBuf::from(std::env::var_os("KRASKA_STATE_DIR").unwrap()).join(name),
        ));
    }
    let dialog = rfd::AsyncFileDialog::new();
    let file = match op {
        "profilePlan" => dialog.add_filter("Профиль 1С", &["json"]).pick_file().await,
        "profileApply" if data["backup"] == true => {
            dialog
                .set_file_name("profile.backup.json")
                .add_filter("Копия профиля", &["json"])
                .save_file()
                .await
        }
        "profileExport" => {
            dialog
                .set_file_name("profile.json")
                .add_filter("Профиль 1С", &["json"])
                .save_file()
                .await
        }
        "journalSave" => {
            dialog
                .set_file_name("operations.jsonl")
                .add_filter("Журнал", &["jsonl"])
                .save_file()
                .await
        }
        "export" => {
            let ext = data["format"]
                .as_str()
                .filter(|x| matches!(*x, "csv" | "json" | "jsonl" | "xlsx"))
                .ok_or("Недопустимый формат")?;
            dialog
                .add_filter(ext, &[ext])
                .set_file_name(format!("export.{ext}"))
                .save_file()
                .await
        }
        "download" => {
            dialog
                .set_file_name(if cfg!(windows) {
                    "kRASka.zip"
                } else {
                    "kRASka.tar.gz"
                })
                .save_file()
                .await
        }
        "pickKey" | "pickRas" => dialog.pick_file().await,
        _ => return Ok(None),
    };
    let path = file.ok_or("Выбор файла отменён.")?.path().to_path_buf();
    if op == "pickRas"
        && path.file_name().and_then(|f| f.to_str())
            != Some(if cfg!(windows) { "ras.exe" } else { "ras" })
    {
        return Err("Выберите программу ras из поставки 1С.".into());
    }
    Ok(Some(path))
}

#[tauri::command]
pub async fn admin(
    bridge: State<'_, Bridge>,
    workspace: State<'_, super::Workspace>,
    request: u32,
    op: String,
    mut data: Value,
) -> Result<Value> {
    if request == 0 || request > i32::MAX as u32 || !data.is_object() {
        return Err("Проверьте параметры операции.".into());
    }
    let path = file_dialog(&op, &data).await?;
    if op == "pickRas" {
        if let Some(selected) = path.as_deref() {
            remember(&workspace.ras_tools, selected, RAS);
        }
    }
    if op == "pickKey" || op == "pickRas" {
        return Ok(json!(path));
    }
    data.as_object_mut().unwrap().remove("file");
    if let Some(path) = path {
        data["file"] = json!(path)
    }
    if op == "saveServer" {
        let config = data
            .get_mut("settings")
            .and_then(Value::as_object_mut)
            .ok_or("Проверьте настройки сервера.")?;
        if config.get("useWindowsAuthentication") != Some(&Value::Bool(true)) {
            let p = config
                .get("racPath")
                .and_then(Value::as_str)
                .ok_or("Выберите RAC.")?;
            if !workspace
                .tools
                .lock()
                .unwrap()
                .iter()
                .any(|t| t == Path::new(p))
            {
                return Err("Выберите установленный RAC.".into());
            }
            if config.get("launchLocalRas") == Some(&Value::Bool(true)) {
                let ras = Path::new(
                    config
                        .get("rasPath")
                        .and_then(Value::as_str)
                        .unwrap_or_default(),
                );
                if ras != Path::new(p).with_file_name(RAS)
                    && !workspace
                        .ras_tools
                        .lock()
                        .unwrap()
                        .iter()
                        .any(|tool| tool == ras)
                {
                    return Err("Выберите установленный RAS.".into());
                }
            }
        }
    }
    if op == "cancel" {
        if let Some(tx) = bridge.pending.lock().unwrap().remove(&request) {
            let _ = tx.send(());
        }
        return Ok(Value::Null);
    }
    let engine = bridge
        .engine
        .get_or_init(|| {
            let folder = if let Some(dir) = std::env::var_os("KRASKA_STATE_DIR") {
                PathBuf::from(dir)
            } else {
                std::env::current_exe()
                    .map_err(|e| e.to_string())?
                    .parent()
                    .ok_or("Недоступен каталог программы.")?
                    .to_owned()
            };
            Engine::open(&folder)
        })
        .as_ref()
        .map_err(Clone::clone)?;
    let value = if matches!(
        op.as_str(),
        "connect"
            | "properties"
            | "list"
            | "restrictions"
            | "profilePlan"
            | "profileExport"
            | "preview"
    ) {
        let (tx, rx) = oneshot::channel();
        {
            let mut current = bridge.pending.lock().unwrap();
            if current.contains_key(&request) {
                return Err("Повторный номер запроса.".into());
            }
            current.insert(request, tx);
        }
        let result = tokio::select! {biased;
          _=rx=>Err("Чтение отменено.".into()),
          result=engine.handle(&op,data)=>result
        };
        bridge.pending.lock().unwrap().remove(&request);
        result?
    } else {
        engine.handle(&op, data).await?
    };
    if op == "startup" {
        if let Some(saved) = value["connections"].as_array() {
            for entry in saved {
                let settings = &entry["settings"];
                if let Some(path) = settings["racPath"].as_str() {
                    remember(&workspace.tools, Path::new(path), super::EXE);
                }
                if let Some(path) = settings["rasPath"].as_str() {
                    remember(&workspace.ras_tools, Path::new(path), RAS);
                }
            }
        }
    }
    Ok(value)
}
