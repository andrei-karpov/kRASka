//! An offline process fixture for the Tauri IPC test. No network or 1C access.
use std::{env, fs, path::PathBuf};
fn main() {
    let root = PathBuf::from(env::var_os("KRASKA_STATE_DIR").unwrap());
    let path = root.join("stub.data");
    let args = env::args().skip(1).collect::<Vec<_>>();
    let cmd = args
        .iter()
        .map(String::as_str)
        .take_while(|a| !a.starts_with("--") && !a.contains(':'))
        .collect::<Vec<_>>();
    let arg = |k: &str| {
        args.iter()
            .find_map(|s| s.strip_prefix(&format!("--{k}=")))
            .unwrap_or_default()
    };
    let fixture = |name: &str| {
        fs::read_to_string(
            PathBuf::from(env!("CARGO_MANIFEST_DIR"))
                .join("../../tests/Fixtures/rac-help/8.3.27.2342")
                .join(format!("{name}.txt")),
        )
        .unwrap()
    };
    let desc = fs::read_to_string(&path).unwrap_or_else(|_| "Север".to_owned());
    match cmd.as_slice() {
        ["help"] => println!("agent   test\ncluster   test\nprofile   test"),
        ["help", mode] => print!("{}", fixture(mode)),
        ["agent", "version"] => println!("8.3.27"),
        ["cluster", "list"] => {
            println!("cluster : 00000000-0000-0000-0000-000000000001\nname    : Тест")
        }
        ["profile", "list"] => println!("name    : Safe\ndescr   : {desc}\npriv    : yes"),
        ["profile", "update"] => {
            assert_eq!(arg("name"), "Safe");
            fs::write(&path, arg("descr")).unwrap()
        }
        ["profile", "acl"] => {
            assert_eq!(arg("name"), "Safe");
            let checksum = root.join("module-hash");
            if args.contains(&"update".to_string()) {
                assert!(args.contains(&"module".to_string()));
                assert!(args.contains(&"--name=Report0000".to_string()));
                assert_eq!(arg("descr"), "Отчёт");
                fs::write(checksum, arg("hash")).unwrap();
                return;
            }
            assert!(args.contains(&"list".to_string()));
            if args.contains(&"module".to_string()) {
                let updated = fs::read_to_string(checksum).ok();
                for i in 0..501 {
                    let hash = if i == 0 && !root.join("standard").is_file() {
                        "bad! "
                    } else if i == 0 && updated.is_some() {
                        updated.as_deref().unwrap()
                    } else {
                        "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA="
                    };
                    println!("name  : Report{i:04}\ndescr : Отчёт\nhash  : {hash}\n");
                }
            }
        }
        _ => panic!("Unexpected test command {cmd:?}"),
    }
}
