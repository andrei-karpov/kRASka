use super::Console;
use serde_json::{json, Value};
use std::fs;
use std::path::PathBuf;

#[test]
#[ignore = "Disposable loopback test cluster only. Creates and removes a unique test profile."]
fn full_console() {
    assert_eq!(
        std::env::var("KRASKA_ISOLATED").as_deref(),
        Ok("disposable")
    );
    let root = PathBuf::from(std::env::var_os("KRASKA_STATE_DIR").unwrap());
    assert!(!root.join("workspace.json").exists());
    let rac = PathBuf::from(std::env::var_os("KRASKA_RAC").unwrap());
    let endpoint = format!("127.0.0.1:{}", std::env::var("KRASKA_TEST_PORT").unwrap());
    let (_app, c) = Console::setup(vec![rac.clone()]);
    let call = |op: &str, data: Value| c.invoke("admin", json!({"request":1,"op":op,"data":data}));
    let start = call("startup", json!({})).unwrap();
    assert_eq!(start["sections"].as_array().unwrap().len(), 24);
    let b = call(
        "saveServer",
        json!({"name":"Тест","settings":{"racPath":rac,"endpoint":endpoint}}),
    )
    .unwrap();
    let id = b["id"].as_str().unwrap();
    println!("Saved server");
    let connected = call("connect", json!({"id":id})).unwrap();
    let cluster = connected["rows"][0]["cluster"].as_str().unwrap();
    let action = |op: &str, section: &str, mut extra: Value| {
        extra["id"] = json!(id);
        extra["generation"] = connected["generation"].clone();
        extra["ctx"]["cluster"] = json!(cluster);
        extra["section"] = json!(section);
        call(op, extra)
    };
    for name in [
        "infobase summary list",
        "server list",
        "cluster admin list",
        "manager list",
        "process list",
        "session list",
        "lock list",
        "connection list",
        "profile list",
        "counter list",
        "limit list",
    ] {
        assert!(
            action("list", name, json!({})).unwrap().is_array(),
            "{name}"
        );
    }
    println!("Read sections");
    let name = format!("KraskaTest{}", std::process::id());
    let sec = "profile list";
    let edited = action("properties", sec, json!({})).unwrap();
    assert!(edited["fields"]
        .as_array()
        .unwrap()
        .iter()
        .any(|f| f["name"] == "name"));
    let data = json!({"values":{"name":name,"descr":"Север"}});
    assert!(action("preview", sec, data.clone())
        .unwrap()
        .as_str()
        .unwrap()
        .contains("profile"));
    action("save", sec, data).unwrap();
    let row = json!({"name":name});
    let original = action("properties", sec, json!({"row":row})).unwrap()["row"].clone();
    assert_eq!(original["descr"], "Север");
    let patch = json!({"row":original,"values":{"descr":"Юг"}});
    action("save", sec, patch.clone()).unwrap();
    assert!(action("save", sec, patch)
        .unwrap_err()
        .as_str()
        .unwrap()
        .contains("изменён"));
    println!("Profile create, edit and stale-write guard");
    let wide = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=";
    let short = "AAAAAAAAAAAAAAAAAAAAAA==";
    for (kind, filename) in [("module", "module.epf"), ("addin", "addin.dll")] {
        let section = format!("profile acl {kind} list");
        let permission = |op: &str, mut data: Value| {
            data["ctx"] = json!({"profile":name});
            action(op, &section, data).unwrap()
        };
        let calculate = |data: &[u8]| {
            fs::write(root.join(filename), data).unwrap();
            let options = c.invoke("pick_profile_hash", json!({"kind":kind})).unwrap();
            assert_eq!(options[0]["name"], filename);
            options[0]["hash"].clone()
        };
        let old = calculate(b"abc");
        assert_eq!(old, "qZk+NkcGgWq6PiVxeFDCbJzQ2J0=");
        let form = permission("properties", json!({}));
        assert!(form["fields"]
            .as_array()
            .unwrap()
            .iter()
            .any(|field| field["name"] == "hash"
                && field["group"] == "Основное"
                && field["locked"] == false));
        let target = json!({"name":"One"});
        for key in ["One", "Two"] {
            permission(
                "save",
                json!({"values":{"name":key,"descr":"Доступ","hash":old}}),
            );
        }
        let existing = permission("properties", json!({"row":target}))["row"].clone();
        assert_eq!(existing["hash"], old);
        let new = calculate(&[0, 1, 2, 255, 0, 128]);
        assert_eq!(new, "o8thf2zYj9ZYxHLKRvvA9r5hYlQ=");
        let patch = json!({"row":existing,"values":{"hash":new}});
        let preview = permission("preview", patch.clone());
        assert!(preview.as_str().unwrap().contains(new.as_str().unwrap()));
        permission("save", patch);
        let rows = permission("list", json!({}));
        let rows = rows.as_array().unwrap();
        assert_eq!(rows.len(), 2);
        for record in rows {
            assert_eq!(record["descr"], "Доступ");
            assert_eq!(
                &record["hash"],
                if record["name"] == "One" { &new } else { &old }
            );
            permission("delete", json!({"row":record}));
        }
        println!("Updated {kind} hash by name, preserved description and sibling");
        let hash = if kind == "module" { wide } else { short };
        for (key, value) in [("First", hash), ("Second", hash), ("Unset", "")] {
            permission(
                "save",
                json!({"values":{"name":key,"descr":"Доступ","hash":value}}),
            );
        }
    }
    let report = action(
        "profileExport",
        sec,
        json!({"row":row,"fixture":"export.json"}),
    )
    .unwrap();
    let warning = report["warning"].as_str().unwrap();
    assert!(warning.contains("First") && warning.contains("32 Б") && warning.contains("16 Б"));
    assert!(warning.contains("хеш не задан") && !warning.contains(wide));
    let mut doc: Value =
        serde_json::from_slice(&fs::read(root.join("export.json")).unwrap()).unwrap();
    for (kind, hash) in [("module", wide), ("addin", short)] {
        let entries = doc["profile"]["acl"][kind]["items"].as_array().unwrap();
        assert_eq!(entries.len(), 3);
        assert_eq!(entries[0]["hash"], hash);
        assert_eq!(entries[1]["hash"], hash);
        assert_eq!(entries[2]["hash"], "");
    }
    let input = json!({"name":name,"update":true,"fixture":"import.json"});
    fs::copy(root.join("export.json"), root.join("import.json")).unwrap();
    let unchanged = action("profilePlan", sec, input.clone()).unwrap();
    assert_eq!(unchanged["noChanges"], true);
    assert!(unchanged["summary"].as_str().unwrap().contains("32 Б"));
    let mut broken = doc.clone();
    broken["profile"]["acl"]["module"]["items"][0]["hash"] = json!("broken!");
    fs::write(
        root.join("import.json"),
        serde_json::to_vec(&broken).unwrap(),
    )
    .unwrap();
    let error = action("profilePlan", sec, input.clone()).unwrap_err();
    assert!(
        error.as_str().unwrap().contains("First") && error.as_str().unwrap().contains("module")
    );
    println!("Preserved 16-byte, 32-byte and empty checksums, rejected malformed Base64");
    doc["profile"]["acl"]["module"]["items"][0]["hash"] = json!(short);
    doc["profile"]["acl"]["module"]["items"][2]["name"] = json!("UnsetCopy");
    doc["profile"]["descr"] = json!("Восстановлен");
    let records = if std::env::var_os("KRASKA_LONG").is_some() {
        601
    } else {
        2
    };
    let entries=(0..records).map(|i|json!({"name":format!("Component{i:04}"),"descr":format!("Компонента {i}"),"hash":"AAAAAAAAAAAAAAAAAAAAAAAAAAA="})).collect();
    doc["profile"]["acl"]["addin"]["items"] = Value::Array(entries);
    fs::write(root.join("import.json"), serde_json::to_vec(&doc).unwrap()).unwrap();
    let plan = action("profilePlan", sec, input.clone()).unwrap();
    assert_eq!(plan["noChanges"], false);
    action(
        "profileApply",
        sec,
        json!({"backup":true,"fixture":"backup.json","handle":plan["handle"]}),
    )
    .unwrap();
    assert_eq!(
        fs::read(root.join("backup.json")).unwrap(),
        fs::read(root.join("export.json")).unwrap()
    );
    assert_eq!(
        action("profilePlan", sec, input).unwrap()["noChanges"],
        true
    );
    action(
        "profileExport",
        sec,
        json!({"row":row,"fixture":"again.json"}),
    )
    .unwrap();
    let reloaded: Value =
        serde_json::from_slice(&fs::read(root.join("again.json")).unwrap()).unwrap();
    assert_eq!(
        reloaded["profile"]["acl"]["addin"]["items"]
            .as_array()
            .unwrap()
            .len(),
        records
    );
    assert!(doc == reloaded);
    println!("Round-trip, backup, idempotency, {records} ACL entries");
    let final_row = action("properties", sec, json!({"row":row})).unwrap()["row"].clone();
    action("delete", sec, json!({"row":final_row})).unwrap();
    let journal = call("journal", json!({})).unwrap();
    assert!(!journal.as_array().unwrap().is_empty());
    call("disconnect", json!({"id":id})).unwrap();
    let startup = call("startup", json!({})).unwrap();
    assert_eq!(startup["connections"][0]["name"], "Тест");
    call("removeServer", json!({"id":id})).unwrap();
    assert!(call("startup", json!({})).unwrap()["connections"]
        .as_array()
        .unwrap()
        .is_empty());
}
