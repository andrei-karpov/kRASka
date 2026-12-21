//! A profile permission stores the 1C SHA-1 value, never the source file or its local path.
use base64::{engine::general_purpose::STANDARD, Engine};
use serde::{Deserialize, Serialize};
use sha1::{Digest, Sha1};
use std::fs::File;
use std::io::{BufReader, Read, Seek};
use std::path::{Path, PathBuf};

#[derive(Clone, Copy, Deserialize)]
#[serde(rename_all = "lowercase")]
pub enum Kind {
    Module,
    Addin,
}

#[derive(Serialize, Debug)]
pub struct FileHash {
    name: String,
    hash: String,
}

type Result<T> = std::result::Result<T, String>;
const READ_ERROR: &str = "Не удалось прочитать файл. Проверьте доступ и целостность файла.";
const ZIP_BUDGET: u64 = 512 * 1024 * 1024;

#[cfg(not(test))]
async fn select(kind: Kind) -> Option<PathBuf> {
    let dialog = rfd::AsyncFileDialog::new();
    let dialog = match kind {
        Kind::Module => dialog
            .set_title("Выберите внешнюю обработку или отчёт")
            .add_filter("Обработки и отчёты 1С", &["epf", "erf", "EPF", "ERF"]),
        Kind::Addin => dialog
            .set_title("Выберите библиотеку или ZIP внешней компоненты")
            .add_filter(
                "Внешние компоненты 1С",
                &["dll", "so", "zip", "DLL", "SO", "ZIP"],
            ),
    };
    dialog.pick_file().await.map(|file| file.path().to_owned())
}

#[cfg(test)]
async fn select(kind: Kind) -> Option<PathBuf> {
    // The test adapter supplies an isolated file, never a path from WebView.
    if std::env::var("KRASKA_ISOLATED").as_deref() != Ok("disposable") {
        return None;
    }
    let dir = PathBuf::from(std::env::var_os("KRASKA_STATE_DIR")?);
    Some(dir.join(match kind {
        Kind::Module => "module.epf",
        Kind::Addin => "addin.dll",
    }))
}

#[tauri::command]
pub async fn pick_profile_hash(kind: Kind) -> Result<Option<Vec<FileHash>>> {
    let Some(path) = select(kind).await else {
        return Ok(None);
    };
    tauri::async_runtime::spawn_blocking(move || from_path(&path, kind))
        .await
        .map_err(|_| "Не удалось вычислить контрольную сумму.".to_string())?
        .map(Some)
}

fn extension(path: &Path) -> String {
    path.extension()
        .and_then(|v| v.to_str())
        .unwrap_or_default()
        .to_ascii_lowercase()
}

fn from_path(path: &Path, kind: Kind) -> Result<Vec<FileHash>> {
    let ext = extension(path);
    match (kind, ext.as_str()) {
        (Kind::Module, "epf" | "erf") | (Kind::Addin, "dll" | "so" | "zip") => {}
        (Kind::Module, _) => return Err("Выберите обработку EPF или отчёт ERF.".into()),
        _ => return Err("Выберите библиотеку DLL, SO или ZIP с библиотеками.".into()),
    }
    let file = File::open(path).map_err(|_| READ_ERROR)?;
    let before = file.metadata().map_err(|_| READ_ERROR)?;
    if !before.is_file() || before.len() == 0 {
        return Err("Выберите непустой файл.".into());
    }
    let mut reader = BufReader::new(&file);
    let entries = if ext == "zip" {
        libraries(&mut reader)?
    } else {
        let name = path
            .file_name()
            .unwrap_or_default()
            .to_string_lossy()
            .into_owned();
        vec![checksum(name, reader, before.len())?]
    };
    let after = file.metadata().map_err(|_| READ_ERROR)?;
    if before.len() != after.len() || before.modified().ok() != after.modified().ok() {
        return Err("Файл изменился во время чтения. Выберите его заново.".into());
    }
    Ok(entries)
}

fn checksum(name: String, mut reader: impl Read, expected: u64) -> Result<FileHash> {
    let mut digest = Sha1::new();
    let mut buffer = [0u8; 65536];
    let mut total = 0u64;
    loop {
        let n = reader.read(&mut buffer).map_err(|_| READ_ERROR)?;
        if n == 0 {
            break;
        }
        total += n as u64;
        if total > expected {
            return Err(READ_ERROR.into());
        }
        digest.update(&buffer[..n]);
    }
    if total == 0 || total != expected {
        return Err(READ_ERROR.into());
    }
    Ok(FileHash {
        name,
        hash: STANDARD.encode(digest.finalize()),
    })
}

fn libraries(reader: impl Read + Seek) -> Result<Vec<FileHash>> {
    let mut zip =
        zip::ZipArchive::new(reader).map_err(|_| "Не удалось открыть ZIP внешней компоненты.")?;
    let mut remaining = ZIP_BUDGET;
    let mut result = Vec::new();
    for index in 0..zip.len() {
        let item = zip.by_index_raw(index).map_err(|_| READ_ERROR)?;
        if !item.is_file() || !matches!(extension(Path::new(item.name())).as_str(), "dll" | "so") {
            continue;
        }
        let name = item.name().to_owned();
        let size = item.size();
        drop(item);
        remaining = remaining.checked_sub(size).ok_or(
            "Библиотеки в ZIP занимают больше 512 МБ. Выберите нужную библиотеку отдельно.",
        )?;
        let data = zip
            .by_index(index)
            .map_err(|_| "Не удалось прочитать библиотеку из ZIP. Выберите её отдельно.")?;
        result.push(checksum(name, data, size)?);
    }
    if result.is_empty() {
        return Err("В ZIP нет библиотек DLL или SO.".into());
    }
    Ok(result)
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::io::{Cursor, Write};
    const ABC: &str = "qZk+NkcGgWq6PiVxeFDCbJzQ2J0=";

    #[test]
    fn hashes_raw_bytes_including_multiple_buffers() {
        assert_eq!(checksum("a.epf".into(), &b"abc"[..], 3).unwrap().hash, ABC);
        let big = vec![b'a'; 1_000_000];
        assert_eq!(
            checksum("a.erf".into(), &big[..], 1_000_000).unwrap().hash,
            "NKqXPNTE2qT2Husr260nMWU0AW8="
        );
        assert!(checksum("empty".into(), &b""[..], 0).is_err());
        assert!(checksum("short".into(), &b"ab"[..], 3).is_err());
        assert!(checksum("long".into(), &b"abcd"[..], 3).is_err());
    }

    fn archive(files: &[(&str, &[u8])]) -> Cursor<Vec<u8>> {
        let mut writer = zip::ZipWriter::new(Cursor::new(Vec::new()));
        for (name, data) in files {
            writer
                .start_file(*name, zip::write::SimpleFileOptions::default())
                .unwrap();
            writer.write_all(data).unwrap();
        }
        writer.finish().unwrap()
    }

    #[test]
    fn hashes_libraries_separately_and_skips_manifest() {
        let entries = libraries(archive(&[
            ("MANIFEST.XML", b"xml"),
            ("win64/test.DLL", b"abc"),
            ("linux/test.so", b"hello"),
        ]))
        .unwrap();
        assert_eq!(entries.len(), 2);
        assert_eq!(entries[0].name, "win64/test.DLL");
        assert_eq!(entries[0].hash, ABC);
        assert_eq!(entries[1].hash, "qvTGHdzF6KLavt4PO0gs2a6pQ00=");
        assert!(libraries(archive(&[("MANIFEST.XML", b"abc")])).is_err());
        assert!(libraries(Cursor::new(b"broken")).is_err());
    }
}
