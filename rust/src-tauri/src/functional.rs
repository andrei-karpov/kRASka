//! Functional adapter for the same IPC handler as the desktop app. No OS windows.
use super::register;
mod full;
mod servers;

#[test]
#[ignore = "Offline IPC with a synthetic RAC. Requires a separate empty KRASKA_STATE_DIR."]
fn native_offline_profile() {
    let root = PathBuf::from(std::env::var_os("KRASKA_STATE_DIR").unwrap());
    assert!(root.is_absolute() && root.read_dir().unwrap().next().is_none());
    let rac = root.join(crate::EXE);
    let src = PathBuf::from(env!("CARGO_MANIFEST_DIR")).join("../testing/offline-rac.rs");
    assert!(std::process::Command::new("rustc")
        .env("CARGO_MANIFEST_DIR", env!("CARGO_MANIFEST_DIR"))
        .arg("--edition=2021")
        .arg(src)
        .arg("-o")
        .arg(&rac)
        .status()
        .unwrap()
        .success());
    let (_app, c) = Console::setup(vec![rac.clone()]);
    let call = |op: &str, data: Value| c.invoke("admin", json!({"request":1,"op":op,"data":data}));
    let server=call("saveServer",json!({"settings":{"racPath":rac,"endpoint":"offline.invalid:1545","clusterUser":"fixture"},"clusterPassword":"fake-value","remember":cfg!(windows)})).unwrap();
    let id = &server["id"];
    let live = call("connect", json!({"id":id})).unwrap();
    let cluster = &live["rows"][0]["cluster"];
    let op = |name: &str, mut d: Value| {
        d["id"] = id.clone();
        d["ctx"] = json!({"cluster":cluster});
        d["generation"] = live["generation"].clone();
        d["section"] = json!("profile list");
        call(name, d)
    };
    let selected = json!({"name":"Safe"});
    let current = op("properties", json!({"row":selected})).unwrap();
    assert!(current["fields"]
        .as_array()
        .unwrap()
        .iter()
        .any(|f| f["name"] == "full-privileged-mode" && f["value"] == "yes"));
    let patch = json!({"row":current["row"],"values":{"descr":"Юг"}});
    let preview = op("preview", patch.clone()).unwrap().to_string();
    assert!(preview.contains("Юг") && !preview.contains("fake-value"));
    op("save", patch.clone()).unwrap();
    assert!(op("save", patch)
        .unwrap_err()
        .to_string()
        .contains("изменён"));
    let export = json!({"row":selected,"fixture":"export.json"});
    let msg = op("profileExport", export.clone()).unwrap();
    assert!(msg["warning"].as_str().unwrap().contains("Report0000"));
    let doc = || {
        serde_json::from_slice::<Value>(&std::fs::read(root.join("export.json")).unwrap()).unwrap()
    };
    let first = doc();
    let items = first["profile"]["acl"]["module"]["items"]
        .as_array()
        .unwrap();
    assert_eq!(items.len(), 501);
    assert_eq!(items[0]["hash"], "bad! ");
    let plan = json!({"name":"Safe","update":true,"fixture":"export.json"});
    let error = op("profilePlan", plan.clone()).unwrap_err().to_string();
    assert!(error.contains("Report0000") && error.contains("profile.acl.module.items[0]"));
    std::fs::write(root.join("standard"), "").unwrap();
    op("profileExport", export).unwrap();
    let mut next = doc();
    assert_eq!(next["profile"]["descr"], "Юг");
    assert_eq!(op("profilePlan", plan.clone()).unwrap()["noChanges"], true);
    next["profile"]["descr"] = json!("Запад");
    let updated = "AAAAAAAAAAAAAAAAAAAAAA==";
    next["profile"]["acl"]["module"]["items"][0]["hash"] = json!(updated);
    std::fs::write(root.join("export.json"), next.to_string()).unwrap();
    let checked = op("profilePlan", plan.clone()).unwrap();
    let apply = json!({"handle":checked["handle"],"backup":true,"fixture":"backup.json"});
    op("profileApply", apply.clone()).unwrap();
    assert!(op("profileApply", apply).is_err());
    assert_eq!(
        std::fs::read_to_string(root.join("module-hash")).unwrap(),
        updated
    );
    assert_eq!(
        std::fs::read_to_string(root.join("stub.data")).unwrap(),
        "Запад"
    );
    assert!(std::fs::read_to_string(root.join("backup.json"))
        .unwrap()
        .contains("Юг"));
    assert!(op("profilePlan", plan).unwrap()["noChanges"]
        .as_bool()
        .unwrap());
    assert!(!call("journal", json!({}))
        .unwrap()
        .to_string()
        .contains("fake-value"));
    assert!(!std::fs::read_to_string(root.join("workspace.json"))
        .unwrap()
        .contains("fake-value"));
    let (_app2, second) = Console::setup(vec![]);
    let session = second
        .invoke("admin", json!({"request":1,"op":"startup","data":{}}))
        .unwrap();
    assert_eq!(session["connections"][0]["clusterStored"], cfg!(windows));
    assert_eq!(session["connections"][0]["id"], *id);
}
use serde_json::{json, Value};
use std::path::PathBuf;
use tauri::{
    ipc::{CallbackFn, InvokeBody},
    test::{get_ipc_response, mock_builder, mock_context, noop_assets, MockRuntime, INVOKE_KEY},
    webview::InvokeRequest,
    WebviewWindow, WebviewWindowBuilder,
};

struct Console {
    client: WebviewWindow<MockRuntime>,
}

impl Console {
    fn setup(tools: Vec<PathBuf>) -> (tauri::App<MockRuntime>, Self) {
        let app = register(mock_builder(), tools)
            .build(mock_context(noop_assets()))
            .unwrap();
        let client = WebviewWindowBuilder::new(&app, "main", Default::default())
            .build()
            .unwrap();
        (app, Self { client })
    }
    fn invoke(&self, cmd: &str, body: Value) -> Result<Value, Value> {
        let url = if cfg!(windows) {
            "http://tauri.localhost"
        } else {
            "tauri://localhost"
        };
        get_ipc_response(
            &self.client,
            InvokeRequest {
                cmd: cmd.into(),
                callback: CallbackFn(0),
                error: CallbackFn(1),
                url: url.parse().unwrap(),
                body: InvokeBody::Json(body),
                headers: Default::default(),
                invoke_key: INVOKE_KEY.to_owned(),
            },
        )
        .map(|b| b.deserialize::<Value>().unwrap())
    }
    fn read(&self, id: u32, port: u16) -> Result<Value, Value> {
        self.invoke(
            "read_clusters",
            json!({"request":id,"client":0,"host":"127.0.0.1","port":port}),
        )
    }
}

#[test]
fn rejects_unregistered_executables_and_invalid_commands() {
    let (_app, console) = Console::setup(Vec::new());
    assert_eq!(console.invoke("clients", json!({})).unwrap(), json!([]));
    assert!(console
        .read(1, 1545)
        .unwrap_err()
        .as_str()
        .unwrap()
        .contains("RAC"));
    assert!(console.invoke("run", json!({})).is_err());
    assert!(console.invoke("cancel_read", json!({"request":17})).is_ok());
}

#[test]
fn local_ras_must_be_paired_with_rac_or_picked_by_the_operator() {
    let rac = PathBuf::from("installed").join(super::EXE);
    let (_app, console) = Console::setup(vec![rac.clone()]);
    let settings = json!({"racPath":rac,"rasPath":PathBuf::from("other").join(if cfg!(windows) { "ras.exe" } else { "ras" }),"launchLocalRas":true});
    let result = console.invoke(
        "admin",
        json!({"request":1,"op":"saveServer","data":{"settings":settings}}),
    );
    assert_eq!(result.unwrap_err(), json!("Выберите установленный RAS."));
}

#[test]
fn allows_only_valid_endpoints() {
    let (_app, console) = Console::setup(vec![PathBuf::from("8.5.1/bin/rac")]);
    let list = console.invoke("clients", json!({})).unwrap();
    assert_eq!(list[0]["version"], "8.5.1");
    assert_eq!(list[0]["id"], 0);
    for host in ["--help", "host:1545", "x y"] {
        let err = console
            .invoke(
                "read_clusters",
                json!({"request":2,"host":host,"port":1545,"client":0}),
            )
            .unwrap_err();
        assert!(err.as_str().unwrap().contains("порт"));
    }
}

#[test]
#[ignore = "KRASKA_RAC and KRASKA_TEST_PORT must point to a disposable single-cluster setup"]
fn live_ipc() {
    use std::{
        net::TcpListener,
        thread,
        time::{Duration, Instant},
    };
    let (_app, console) =
        Console::setup(vec![PathBuf::from(std::env::var_os("KRASKA_RAC").unwrap())]);
    let port = std::env::var("KRASKA_TEST_PORT").unwrap().parse().unwrap();
    let pending = TcpListener::bind("127.0.0.1:0").unwrap();
    let slow_port = pending.local_addr().unwrap().port();
    pending.set_nonblocking(true).unwrap();
    thread::scope(|s| {
        let slow = s.spawn(|| console.read(1, slow_port));
        let limit = Instant::now() + Duration::from_secs(12);
        let (_socket, _) = loop {
            if let Ok(connection) = pending.accept() {
                break connection;
            }
            assert!(
                Instant::now() < limit,
                "RAC did not connect to delay fixture"
            );
            thread::sleep(Duration::from_millis(25));
        };
        let snapshot = console.read(2, port).unwrap();
        assert_eq!(snapshot["clusters"].as_array().unwrap().len(), 1);
        assert!(snapshot["capabilities"]["commands"]
            .as_array()
            .unwrap()
            .contains(&json!("cluster list")));
        console.invoke("cancel_read", json!({"request":1})).unwrap();
        assert_eq!(slow.join().unwrap().unwrap_err(), json!("Чтение отменено."));
        assert_eq!(console.read(3, port).unwrap(), snapshot);
    });
}
