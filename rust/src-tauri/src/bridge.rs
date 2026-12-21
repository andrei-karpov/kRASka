//! Private stdio bridge to the 1.12.1 administration model.
//! Process execution and native file selection stay on the Rust side.
use kraska_core::Rac;
use serde_json::{json, Value};
use std::{
    collections::HashMap,
    io::{BufRead, BufReader, Write},
    path::{Path, PathBuf},
    process::{Child, ChildStdin, Command, Stdio},
    sync::{Arc, Mutex, OnceLock},
};
use tauri::State;
use tokio::sync::oneshot;

type Result<T> = std::result::Result<T, String>;
type Replies = Arc<Mutex<HashMap<u32, oneshot::Sender<Result<Value>>>>>;
type Input = Arc<Mutex<Option<ChildStdin>>>;
const RAS: &str = if cfg!(windows) { "ras.exe" } else { "ras" };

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
const LOST:&str="Модуль 1.12.1 недоступен. Проверьте папку compat и .NET 8. Перед повтором изменения перечитайте состояние.";
#[derive(Default)]
pub struct Bridge(OnceLock<Result<Pipe>>);
struct Pipe {
    process: Mutex<Child>,
    input: Input,
    replies: Replies,
}

fn send(pipe: &Input, data: Value) -> Result<()> {
    let line = serde_json::to_vec(&data).map_err(|e| e.to_string())?;
    let mut guard = pipe.lock().unwrap();
    let input = guard.as_mut().ok_or(LOST)?;
    input
        .write_all(&line)
        .and_then(|_| input.write_all(b"\n"))
        .map_err(|_| LOST.to_string())
}

impl Drop for Pipe {
    fn drop(&mut self) {
        self.input.lock().unwrap().take();
        let process = self.process.get_mut().unwrap();
        let _ = process.wait();
    }
}

impl Pipe {
    fn start() -> Result<Self> {
        let mut dir = std::env::current_exe().map_err(|e| e.to_string())?;
        dir.pop();
        #[cfg(test)]
        if let Some(base) = std::env::var_os("KRASKA_TEST_BUILD") {
            dir = base.into();
        }
        let exe = dir.join("compat").join(if cfg!(windows) {
            "kraska-compat.exe"
        } else {
            "kraska-compat"
        });
        let mut cmd = Command::new(exe);
        let state = std::env::var_os("KRASKA_STATE_DIR")
            .map(PathBuf::from)
            .unwrap_or(dir);
        cmd.arg("--pipe")
            .arg(state)
            .stdin(Stdio::piped())
            .stdout(Stdio::piped())
            .stderr(Stdio::null());
        #[cfg(windows)]
        {
            use std::os::windows::process::CommandExt;
            cmd.creation_flags(0x0800_0000);
        }
        let mut child = cmd.spawn().map_err(|_| LOST.to_string())?;
        let input = Arc::new(Mutex::new(child.stdin.take()));
        let mut reader = BufReader::new(child.stdout.take().ok_or(LOST)?);
        let replies: Replies = Default::default();
        let pending = replies.clone();
        let sink = input.clone();
        std::thread::spawn(move || {
            let jobs: Arc<Mutex<HashMap<u64, oneshot::Sender<()>>>> = Default::default();
            let mut line = String::new();
            loop {
                line.clear();
                if !matches!(reader.read_line(&mut line),Ok(n) if n>0) {
                    break;
                }
                let Ok(msg) = serde_json::from_str::<Value>(line.trim_start_matches('\u{feff}'))
                else {
                    break;
                };
                if let Some(id) = msg["run"].as_u64() {
                    let exe = PathBuf::from(msg["exe"].as_str().unwrap_or_default());
                    let args = serde_json::from_value::<Vec<String>>(msg["args"].clone())
                        .unwrap_or_default();
                    let (tx, rx) = oneshot::channel();
                    jobs.lock().unwrap().insert(id, tx);
                    let writer = sink.clone();
                    let tracked = jobs.clone();
                    tauri::async_runtime::spawn(async move {
                        let result = tokio::select! {
                            _=rx=>json!({"complete":id,"error":"Чтение отменено."}),
                            out=execute(&exe,args)=>match out{
                                Ok(s)=>json!({"complete":id,"output":s}),
                                Err(e)=>json!({"complete":id,"unknown":e.contains("вовремя"),"error":e}),
                            }
                        };
                        tracked.lock().unwrap().remove(&id);
                        let _ = tauri::async_runtime::spawn_blocking(move || send(&writer, result))
                            .await;
                    });
                } else if let Some(id) = msg["stop"].as_u64() {
                    if let Some(cancel) = jobs.lock().unwrap().remove(&id) {
                        let _ = cancel.send(());
                    }
                } else if let Some(id) = msg["id"].as_u64() {
                    if let Some(tx) = pending.lock().unwrap().remove(&(id as u32)) {
                        let result = match msg["error"].as_str() {
                            Some(e) => Err(e.to_owned()),
                            None => Ok(msg["value"].clone()),
                        };
                        let _ = tx.send(result);
                    }
                }
            }
            sink.lock().unwrap().take();
            jobs.lock().unwrap().clear();
            pending.lock().unwrap().clear();
        });
        Ok(Self {
            process: Mutex::new(child),
            input,
            replies,
        })
    }
}

async fn execute(exe: &Path, args: Vec<String>) -> Result<String> {
    if exe.file_name().and_then(|f| f.to_str()) != Some(super::EXE)
        || !exe.is_absolute()
        || args.is_empty()
    {
        return Err("Выберите локальный клиент RAC.".into());
    }
    Rac::new(exe.to_owned()).invoke(&args).await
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
    let pipe = bridge
        .0
        .get_or_init(Pipe::start)
        .as_ref()
        .map_err(Clone::clone)?;
    let writer = pipe.input.clone();
    if op == "cancel" {
        send(&writer, json!({"cancel":request}))?;
        return Ok(Value::Null);
    }
    let (tx, rx) = oneshot::channel();
    {
        let mut map = pipe.replies.lock().unwrap();
        if map.contains_key(&request) {
            return Err("Повторный номер запроса.".into());
        }
        map.insert(request, tx);
    }
    let startup = op == "startup";
    let sent = tauri::async_runtime::spawn_blocking(move || {
        send(&writer, json!({"id":request,"op":op,"data":data}))
    })
    .await;
    if !matches!(sent, Ok(Ok(()))) {
        pipe.replies.lock().unwrap().remove(&request);
        return Err(LOST.into());
    }
    let value = rx.await.map_err(|_| LOST.to_string())??;
    // Custom installations picked in an earlier session come from the local
    // workspace returned by the worker, never from a webview request.
    if startup {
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
