use super::Console;
use serde_json::{json, Value};
use std::fs;
use std::path::PathBuf;

#[test]
#[ignore = "Disposable loopback only. Starts a private RAS on the test agent."]
fn connections_and_files() {
    assert_eq!(
        std::env::var("KRASKA_ISOLATED").as_deref(),
        Ok("disposable")
    );
    let root = PathBuf::from(std::env::var_os("KRASKA_STATE_DIR").unwrap());
    assert!(!root.join("workspace.json").exists());
    let rac = PathBuf::from(std::env::var_os("KRASKA_RAC").unwrap());
    let ras = rac.with_file_name(if cfg!(windows) { "ras.exe" } else { "ras" });
    let req = |c: &Console, op: &str, data: Value| {
        c.invoke("admin", json!({"request":1,"op":op,"data":data}))
    };
    let address = "127.0.0.1:26546";
    let settings = json!({"racPath":rac,"rasPath":ras,"endpoint":address,"agentEndpoint":"127.0.0.1:26540","launchLocalRas":true});
    {
        let (_app, c) = Console::setup(vec![rac.clone()]);
        let run = |op: &str, d| req(&c, op, d).unwrap();
        let a = run("saveServer", json!({"name":"A","settings":settings}))["id"].clone();
        let b = run("saveServer", json!({"name":"B","settings":settings}))["id"].clone();
        let first = run("connect", json!({"id":a}));
        let second = run("connect", json!({"id":b}));
        assert_eq!(first["rows"], second["rows"]);
        run("disconnect", json!({"id":a}));
        let rows = run(
            "list",
            json!({"id":b,"generation":second["generation"],"section":"cluster list"}),
        );
        assert_eq!(rows, second["rows"]);
        let mut bad = settings.clone();
        bad["agentEndpoint"] = json!("127.0.0.1:26542");
        run("saveServer", json!({"id":b,"settings":bad,"name":"B"}));
        assert!(req(&c, "connect", json!({"id":b})).is_err());
        assert_eq!(
            run(
                "list",
                json!({"id":b,"generation":second["generation"],"section":"cluster list"})
            ),
            rows
        );
        run("disconnect", json!({"id":b}));
        println!("Shared local RAS kept across disconnect and failed reconnect");
        let reserve = run(
            "saveServer",
            json!({"name":"Reserve","settings":{"racPath":rac,"endpoint":"127.0.0.1:26549"},"reserves":["127.0.0.1:26545"]}),
        );
        let alt = run("connect", json!({"id":reserve["id"]}));
        assert_eq!(alt["endpoint"], "127.0.0.1:26545");
        run("disconnect", json!({"id":reserve["id"]}));
        println!("Reserve endpoint OK");
        for ext in ["csv", "json", "jsonl", "xlsx"] {
            let fixture = format!("export.{ext}");
            run(
                "export",
                json!({"rows":rows,"fields":["name","cluster"],"fixture":fixture,"format":ext}),
            );
            assert!(fs::metadata(root.join(fixture)).unwrap().len() > 1);
        }
        run("journalSave", json!({"fixture":"journal.jsonl"}));
        println!("Table export CSV, XLSX, JSON, JSONL and journal OK");
        if cfg!(windows) {
            let mut cfg = settings.clone();
            cfg["agentUser"] = json!("test");
            let pass = "only-a-generated-local-fixture";
            let result = run(
                "saveServer",
                json!({"id":a,"name":"A","settings":cfg,"agentPassword":pass,"remember":true}),
            );
            assert!(!result.to_string().contains(pass));
            run(
                "baseAuth",
                json!({"id":a,"ctx":{"cluster":"a"},"baseId":"b","user":"fixture","password":pass,"remember":true}),
            );
            let bytes = fs::read_to_string(root.join("workspace.json")).unwrap();
            assert!(bytes.contains("dpapi1:") && !bytes.contains(pass));
            let before = run("journal", json!({})).as_array().unwrap().len();
            let result = req(&c, "connect", json!({"id":a}));
            assert!(!format!("{result:?}").contains(pass));
            if result.is_ok() {
                run("disconnect", json!({"id":a}));
            }
            run("journalSave", json!({"fixture":"journal.jsonl"}));
            let journal = fs::read_to_string(root.join("journal.jsonl")).unwrap();
            assert!(journal.lines().count() > before);
            assert!(!journal.contains(pass));
            println!("Scoped encrypted settings OK");
            let com = run(
                "saveServer",
                json!({"name":"COM","settings":{"useWindowsAuthentication":true,"agentEndpoint":"127.0.0.1:26540"}}),
            );
            match req(&c, "connect", json!({"id":com["id"]})) {
                Ok(r) => {
                    assert_eq!(r["rows"].as_array().unwrap().len(), 1);
                    println!("COM default cluster access OK");
                    run("disconnect", json!({"id":com["id"]}));
                }
                Err(e) => {
                    if std::env::var_os("KRASKA_EXPECT_COM").is_some() {
                        panic!("Windows COM failed: {e}");
                    }
                    println!("COM not confirmed: {e}");
                }
            }
        }
        run(
            "preferences",
            json!({"theme":"Light","seconds":15,"width":294}),
        );
    }
    let (_app, c) = Console::setup(Vec::new());
    let pref = req(&c, "startup", json!({})).unwrap();
    assert_eq!(
        c.invoke("clients", json!({})).unwrap()[0]["path"],
        json!(rac)
    );
    assert_eq!(pref["theme"], "Light");
    assert_eq!(pref["autoRefreshSeconds"], 15);
    assert!(pref["warnings"].as_array().unwrap().is_empty());
    assert!(pref["connections"].as_array().unwrap().len() >= 3);
    if cfg!(windows) {
        assert_eq!(pref["connections"][0]["agentStored"], true);
    }
    println!("Workspace reopened OK");
}
