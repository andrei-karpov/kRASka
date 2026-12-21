use kraska_core::{clusters, commands, decode, modes, Endpoint, Rac};
use std::path::{Path, PathBuf};

fn fixtures() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).join("../../tests/Fixtures/rac-help")
}
#[test]
fn same_commands_and_records_as_dotnet() {
    let expected: serde_json::Value =
        serde_json::from_str(include_str!("../../parity/expected.json")).unwrap();
    for (version, baseline) in expected["commands"].as_object().unwrap() {
        let read = |key: &str| {
            std::fs::read_to_string(fixtures().join(version).join(format!("{key}.txt"))).unwrap()
        };
        let mut paths = Vec::new();
        for mode in modes(&read("root")).unwrap() {
            paths.extend(commands(&mode, &read(&mode)));
        }
        paths.sort();
        assert_eq!(serde_json::json!(paths), *baseline, "{version}");
    }
    let raw = include_str!("../../parity/clusters.txt");
    let rows = clusters(raw).unwrap();
    assert_eq!(serde_json::json!(rows), expected["clusters"]);
    for charset in [encoding_rs::IBM866, encoding_rs::UTF_8] {
        let (bytes, _, replaced) = charset.encode(raw);
        assert!(!replaced);
        assert_eq!(clusters(&decode(&bytes)).unwrap(), rows);
    }
}
#[test]
fn quick_blank_corrupt_and_unsupported_are_distinct() {
    assert!(clusters("\r\n  ").unwrap().is_empty());
    assert!(clusters("error: access denied").is_err());
    assert!(clusters("cluster : id\nport    : 0").is_err());
    assert!(modes("Error").is_err());
    assert_eq!(
        commands("cluster", "Commands:\n    admin\n        list"),
        ["cluster", "cluster admin", "cluster admin list"]
    );
    assert_eq!(
        modes("help   help\r\ncluster    manage\nnew-mode    test\n").unwrap(),
        ["cluster", "new-mode"]
    );
    assert_eq!(decode(b"\xef\xbb\xbfhello"), "hello");
}
#[test]
fn quick_endpoint_cannot_be_a_switch_or_command() {
    for h in ["", "--help", "a b", "a/b", "a:8888", "a\nb", "@user"] {
        assert!(Endpoint::new(h, 1545).is_err(), "{h}");
    }
    assert!(Endpoint::new("localhost", 0).is_err());
    assert!(Endpoint::new("127.0.0.1", 1545).is_ok());
}
#[tokio::test]
#[ignore = "set KRASKA_RAC to a trusted installed RAC"]
async fn installed_client_help() {
    let exe = PathBuf::from(std::env::var_os("KRASKA_RAC").unwrap());
    let client = Rac::new(exe);
    let caps = client.probe().await.unwrap();
    assert!(caps.commands.iter().any(|name| name == "cluster list"));
    println!(
        "{} modes, {} cluster commands",
        caps.modes.len(),
        caps.commands.len()
    );
}
#[tokio::test]
#[ignore = "requires a disposable local 1C cluster and KRASKA_RAC / KRASKA_TEST_PORT"]
async fn isolated_cluster() {
    let exe = PathBuf::from(std::env::var_os("KRASKA_RAC").unwrap());
    let port = std::env::var("KRASKA_TEST_PORT").unwrap().parse().unwrap();
    let result = Rac::new(exe)
        .read(&Endpoint::new("127.0.0.1", port).unwrap())
        .await
        .unwrap();
    assert_eq!(result.clusters.len(), 1);
    let first = &result.clusters[0];
    assert!(!first.id.is_empty() && first.port > 0 && !first.name.is_empty());
    assert!(!first.name.contains('\u{fffd}'));
    println!("{} cluster(s) returned", result.clusters.len());
}
