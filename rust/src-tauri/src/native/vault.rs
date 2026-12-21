use super::R;
use base64::{engine::general_purpose::STANDARD as B64, Engine};
pub(super) struct Vault<'a>(&'a str);
const ERROR: &str = "Защищённый пароль недоступен. Проверьте учётную запись и системное хранилище.";
fn decode(s: &str) -> R<Vec<u8>> {
    B64.decode(s).map_err(|_| ERROR.into())
}
impl<'a> Vault<'a> {
    pub fn new(id: &'a str) -> Self {
        Self(id)
    }
    fn scope(&self, purpose: &str) -> Vec<u8> {
        format!("kRASka|{}|{purpose}", self.0).into_bytes()
    }
    pub fn seal(&self, s: &str, purpose: &str) -> R<String> {
        if s.is_empty() {
            return Ok(String::new());
        }
        let scope = self.scope(purpose);
        #[cfg(windows)]
        {
            Ok(format!(
                "dpapi1:{}",
                B64.encode(protect(s.as_bytes(), &scope, true)?)
            ))
        }
        #[cfg(target_os = "linux")]
        {
            use aes_gcm::{aead::AeadInPlace, Aes256Gcm, KeyInit};
            let key = self.key(true)?;
            let mut nonce = [0u8; 12];
            getrandom::fill(&mut nonce).map_err(|_| ERROR)?;
            let mut data = s.as_bytes().to_vec();
            let tag = Aes256Gcm::new_from_slice(&key)
                .map_err(|_| ERROR)?
                .encrypt_in_place_detached((&nonce).into(), &scope, &mut data)
                .map_err(|_| ERROR)?;
            Ok(format!(
                "aes1:{}:{}:{}",
                B64.encode(nonce),
                B64.encode(tag),
                B64.encode(data)
            ))
        }
    }
    pub fn open(&self, s: &str, purpose: &str) -> R<String> {
        if s.is_empty() {
            return Ok(String::new());
        }
        let scope = self.scope(purpose);
        #[cfg(windows)]
        let data = protect(
            &decode(s.strip_prefix("dpapi1:").ok_or(ERROR)?)?,
            &scope,
            false,
        )?;
        #[cfg(target_os = "linux")]
        let data = {
            use aes_gcm::{aead::AeadInPlace, Aes256Gcm, KeyInit};
            let parts: Vec<_> = s.split(':').collect();
            let ["aes1", nonce, tag, blob] = parts.as_slice() else {
                return Err(ERROR.into());
            };
            let nonce: [u8; 12] = decode(nonce)?.try_into().map_err(|_| ERROR)?;
            let tag: [u8; 16] = decode(tag)?.try_into().map_err(|_| ERROR)?;
            let mut data = decode(blob)?;
            Aes256Gcm::new_from_slice(&self.key(false)?)
                .map_err(|_| ERROR)?
                .decrypt_in_place_detached((&nonce).into(), &scope, &mut data, (&tag).into())
                .map_err(|_| ERROR)?;
            data
        };
        String::from_utf8(data).map_err(|_| ERROR.into())
    }
    #[cfg(target_os = "linux")]
    fn key(&self, create: bool) -> R<Vec<u8>> {
        use std::{
            io::Write,
            process::{Command, Stdio},
            time::{Duration, Instant},
        };
        let run = |value: Option<&str>| -> R<String> {
            let mut cmd = Command::new("secret-tool");
            if value.is_some() {
                cmd.args(["store", "--label=kRASka passwords"]);
            } else {
                cmd.arg("lookup");
            }
            let mut child = cmd
                .args(["application", "kRASka", "vault", self.0])
                .stdin(Stdio::piped())
                .stdout(Stdio::piped())
                .stderr(Stdio::piped())
                .spawn()
                .map_err(|_| "Для хранения паролей нужен secret-tool.")?;
            if let Some(secret) = value {
                writeln!(child.stdin.take().ok_or(ERROR)?, "{secret}").map_err(|_| ERROR)?;
            }
            drop(child.stdin.take());
            let start = Instant::now();
            while child.try_wait().map_err(|_| ERROR)?.is_none() {
                if start.elapsed() > Duration::from_secs(15) {
                    let _ = child.kill();
                    let _ = child.wait();
                    return Err(ERROR.into());
                }
                std::thread::sleep(Duration::from_millis(20));
            }
            let result = child.wait_with_output().map_err(|_| ERROR)?;
            if !result.status.success()
                && !(value.is_none() && result.status.code() == Some(1) && result.stderr.is_empty())
            {
                return Err(ERROR.into());
            }
            Ok(String::from_utf8_lossy(&result.stdout).trim().into())
        };
        let mut stored = run(None)?;
        if stored.is_empty() && create {
            let mut key = [0u8; 32];
            getrandom::fill(&mut key).map_err(|_| ERROR)?;
            stored = B64.encode(key);
            run(Some(&stored))?;
        }
        let bytes = decode(&stored)?;
        if bytes.len() != 32 {
            return Err(ERROR.into());
        }
        Ok(bytes)
    }
}
#[cfg(windows)]
fn protect(data: &[u8], entropy: &[u8], encrypt: bool) -> R<Vec<u8>> {
    use windows::{
        core::PCWSTR,
        Win32::{
            Foundation::{LocalFree, HLOCAL},
            Security::Cryptography::{
                CryptProtectData, CryptUnprotectData, CRYPTPROTECT_UI_FORBIDDEN, CRYPT_INTEGER_BLOB,
            },
        },
    };
    let blob = |s: &[u8]| CRYPT_INTEGER_BLOB {
        cbData: s.len() as u32,
        pbData: s.as_ptr().cast_mut(),
    };
    let mut out = CRYPT_INTEGER_BLOB::default();
    let input = blob(data);
    let scope = blob(entropy);
    // Both inputs remain alive for the synchronous DPAPI call. Windows allocates the result.
    unsafe {
        if encrypt {
            CryptProtectData(
                &input,
                PCWSTR::null(),
                Some(&scope),
                None,
                None,
                CRYPTPROTECT_UI_FORBIDDEN,
                &mut out,
            )
        } else {
            CryptUnprotectData(
                &input,
                None,
                Some(&scope),
                None,
                None,
                CRYPTPROTECT_UI_FORBIDDEN,
                &mut out,
            )
        }
        .map_err(|_| ERROR)?;
        if out.pbData.is_null() {
            return Err(ERROR.into());
        }
        let bytes = std::slice::from_raw_parts_mut(out.pbData, out.cbData as usize);
        let value = bytes.to_vec();
        bytes.fill(0);
        let _ = LocalFree(Some(HLOCAL(out.pbData.cast())));
        Ok(value)
    }
}

#[cfg(all(test, windows))]
mod tests {
    use super::*;
    #[test]
    fn protected_password_scope() {
        let vault = Vault::new("offline");
        let purpose = "server/cluster/base";
        let value = "synthetic пароль";
        let protected = vault.seal(value, purpose).unwrap();
        assert!(protected.starts_with("dpapi1:"));
        assert_eq!(vault.open(&protected, purpose).unwrap(), value);
        assert!(vault.open(&protected, "server/cluster/other").is_err());
        if let Ok(legacy) = std::env::var("KRASKA_DPAPI_FIXTURE") {
            assert_eq!(vault.open(&legacy, purpose).unwrap(), value)
        }
    }
}
