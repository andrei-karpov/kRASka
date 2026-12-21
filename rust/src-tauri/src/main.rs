#![cfg_attr(all(windows, not(test)), windows_subsystem = "windows")]

mod bridge;
mod native;
mod profile_hash;
use kraska_core::{Endpoint, Rac, Snapshot};
use serde::Serialize;
use std::{
    collections::HashMap,
    path::{Path, PathBuf},
    sync::Mutex,
};
use tauri::State;
use tokio::sync::oneshot;

const EXE: &str = if cfg!(windows) { "rac.exe" } else { "rac" };

#[derive(Default)]
struct Workspace {
    tools: Mutex<Vec<PathBuf>>,
    ras_tools: Mutex<Vec<PathBuf>>,
    pending: Mutex<HashMap<u32, oneshot::Sender<()>>>,
}

#[derive(Serialize)]
struct Tool {
    id: usize,
    version: String,
    path: String,
}
fn describe(id: usize, path: &Path) -> Tool {
    let version = path
        .ancestors()
        .skip(1)
        .filter_map(Path::file_name)
        .filter_map(|s| s.to_str())
        .find(|s| s.starts_with("8.") && s.split('.').all(|n| n.parse::<u32>().is_ok()))
        .unwrap_or("RAC");
    Tool {
        id,
        version: version.to_owned(),
        path: path.display().to_string(),
    }
}

fn installations() -> Vec<PathBuf> {
    #[cfg(windows)]
    let roots = std::env::var_os("ProgramFiles")
        .into_iter()
        .map(|dir| PathBuf::from(dir).join("1cv8"))
        .collect::<Vec<_>>();
    #[cfg(not(windows))]
    let roots = [
        PathBuf::from("/opt/1cv8/x86_64"),
        PathBuf::from("/opt/1cv8"),
    ];
    let mut files = Vec::new();
    for root in roots {
        if let Ok(entries) = std::fs::read_dir(root) {
            for dir in entries.flatten() {
                let base = dir.path();
                for path in [base.join("bin").join(EXE), base.join(EXE)] {
                    if path.is_file() {
                        files.push(path);
                    }
                }
            }
        }
    }
    files.sort_by_cached_key(|p| {
        std::cmp::Reverse(
            describe(0, p)
                .version
                .split('.')
                .filter_map(|n| n.parse::<u32>().ok())
                .collect::<Vec<_>>(),
        )
    });
    files.dedup();
    files
}

#[tauri::command]
fn clients(state: State<'_, Workspace>) -> Vec<Tool> {
    state
        .tools
        .lock()
        .unwrap()
        .iter()
        .enumerate()
        .map(|(i, p)| describe(i, p))
        .collect()
}

#[tauri::command]
async fn choose_client(state: State<'_, Workspace>) -> Result<Option<Tool>, String> {
    let Some(file) = rfd::AsyncFileDialog::new()
        .set_title("Выберите клиент RAC платформы 1С")
        .pick_file()
        .await
    else {
        return Ok(None);
    };
    let path = file.path();
    if path.file_name().and_then(|s| s.to_str()) != Some(EXE) || !path.is_file() {
        return Err(format!("Выберите файл {EXE} из каталога платформы 1С."));
    }
    let mut tools = state.tools.lock().unwrap();
    let id = if let Some(id) = tools.iter().position(|p| p == path) {
        id
    } else {
        tools.push(path.to_path_buf());
        tools.len() - 1
    };
    Ok(Some(describe(id, path)))
}

#[tauri::command]
async fn read_clusters(
    state: State<'_, Workspace>,
    request: u32,
    client: usize,
    host: String,
    port: u16,
) -> Result<Snapshot, String> {
    let endpoint = Endpoint::new(&host, port)?;
    let exe = state
        .tools
        .lock()
        .unwrap()
        .get(client)
        .cloned()
        .ok_or("Сначала выберите RAC.")?;
    let (send, recv) = oneshot::channel();
    {
        let mut pending = state.pending.lock().unwrap();
        if pending.contains_key(&request) || pending.len() >= 8 {
            return Err("Завершите предыдущую попытку подключения.".into());
        }
        pending.insert(request, send);
    }
    let rac = Rac::new(exe);
    let result = tokio::select! {
        biased;
        _=recv=> Err("Чтение отменено.".into()),
        outcome=rac.read(&endpoint)=>outcome,
    };
    state.pending.lock().unwrap().remove(&request);
    result
}

#[tauri::command]
fn cancel_read(state: State<'_, Workspace>, request: u32) {
    if let Some(tx) = state.pending.lock().unwrap().remove(&request) {
        let _ = tx.send(());
    }
}

fn register<R: tauri::Runtime>(
    builder: tauri::Builder<R>,
    tools: Vec<PathBuf>,
) -> tauri::Builder<R> {
    let workspace = Workspace {
        tools: Mutex::new(tools),
        ..Default::default()
    };
    builder
        .manage(workspace)
        .manage(bridge::Bridge::default())
        .invoke_handler(tauri::generate_handler![
            clients,
            choose_client,
            profile_hash::pick_profile_hash,
            read_clusters,
            cancel_read,
            bridge::admin
        ])
}

#[cfg(test)]
mod functional;

fn main() {
    use tauri::Manager;
    #[cfg(windows)]
    if std::env::args_os().nth(1).as_deref() == Some(std::ffi::OsStr::new("--com-worker")) {
        std::process::exit(native::com::worker());
    }
    let mut context = tauri::generate_context!();
    let mut builder = register(tauri::Builder::default(), installations());
    if std::env::args_os().nth(1).as_deref() == Some(std::ffi::OsStr::new("--check-startup")) {
        // A probe never opens the operator's workspace, changes settings or contacts 1C.
        let empty = std::env::var_os("KRASKA_STATE_DIR")
            .and_then(|path| std::fs::read_dir(path).ok())
            .is_some_and(|mut entries| entries.next().is_none());
        if !empty {
            std::process::exit(64);
        }
        let config = context.config_mut().app.windows.remove(0);
        builder = builder.setup(move |app| {
            let handle = app.handle().clone();
            std::thread::spawn(move || {
                std::thread::sleep(std::time::Duration::from_secs(40));
                handle.exit(70);
            });
            tauri::WebviewWindowBuilder::from_config(app, &config)?
                .visible(false)
                .focused(false)
                .skip_taskbar(true)
                .initialization_script(include_str!("../../testing/startup.js"))
                .on_document_title_changed(|window, title| {
                    if let Some(code) = title.strip_prefix("kraska-probe-") {
                        window.app_handle().exit(code.parse().unwrap_or(71));
                    }
                })
                .build()?;
            Ok(())
        });
    }
    builder
        .build(context)
        .expect("Не удалось открыть kRASka")
        .run(|app, event| {
            if matches!(event, tauri::RunEvent::Exit) {
                app.state::<bridge::Bridge>().shutdown()
            }
        });
}
