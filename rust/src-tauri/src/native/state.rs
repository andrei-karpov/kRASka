use super::*;
use serde::{Deserialize, Serialize};
#[derive(Clone, Deserialize, Serialize)]
#[serde(default, rename_all = "PascalCase")]
pub(super) struct Config {
    pub rac_path: String,
    pub ras_path: String,
    pub endpoint: String,
    pub agent_endpoint: String,
    pub use_windows_authentication: bool,
    pub launch_local_ras: bool,
    pub agent_user: String,
    pub cluster_user: String,
    pub agent_key: String,
    pub cluster_key: String,
    pub agent_authentication: String,
    pub cluster_authentication: String,
    pub theme: String,
    #[serde(skip)]
    pub agent_password: String,
    #[serde(skip)]
    pub cluster_password: String,
}
impl Default for Config {
    fn default() -> Self {
        Self {
            rac_path: String::new(),
            ras_path: String::new(),
            endpoint: "127.0.0.1:1545".into(),
            agent_endpoint: "localhost:1540".into(),
            theme: "Dark".into(),
            use_windows_authentication: false,
            launch_local_ras: false,
            agent_user: String::new(),
            cluster_user: String::new(),
            agent_key: String::new(),
            cluster_key: String::new(),
            agent_authentication: String::new(),
            cluster_authentication: String::new(),
            agent_password: String::new(),
            cluster_password: String::new(),
        }
    }
}
fn rename(value: &V, pascal: bool) -> V {
    let mut out = json!({});
    if let Some(fields) = value.as_object() {
        for (k, v) in fields {
            let mut key = k.clone();
            if let Some(first) = key.get_mut(..1) {
                if pascal {
                    first.make_ascii_uppercase()
                } else {
                    first.make_ascii_lowercase()
                }
            }
            out[key] = v.clone()
        }
    }
    out
}
impl Config {
    pub fn wire(&self) -> V {
        rename(&json!(self), false)
    }
    pub fn validate(&self) -> R<()> {
        if self.use_windows_authentication {
            if !cfg!(windows) {
                return Err("COM доступен только на Windows.".into());
            }
        } else {
            let path = Path::new(&self.rac_path);
            if !path.is_absolute()
                || !path.is_file()
                || path.file_name().and_then(|f| f.to_str()) != Some(crate::EXE)
            {
                return Err("Выберите установленный клиент RAC.".into());
            }
            address(&self.endpoint)?;
            for k in [&self.cluster_key, &self.agent_key] {
                if !k.is_empty() && !Path::new(k).is_file() {
                    return Err("Не найден файл ключа.".into());
                }
            }
            if self.launch_local_ras {
                let path = Path::new(&self.ras_path);
                if !path.is_absolute()
                    || !path.is_file()
                    || path.file_name().and_then(|f| f.to_str()) != Some(RAS)
                {
                    return Err("Выберите установленный RAS.".into());
                }
                if !matches!(
                    self.endpoint.rsplit_once(':').unwrap().0,
                    "localhost" | "127.0.0.1" | "[::1]"
                ) {
                    return Err("Для локального RAS укажите адрес loopback.".into());
                }
            }
        }
        if self.use_windows_authentication || self.launch_local_ras {
            address(&self.agent_endpoint)?;
        }
        Ok(())
    }
}

#[derive(Clone, Deserialize, Serialize, Default)]
#[serde(default, rename_all = "PascalCase")]
pub(super) struct Bookmark {
    pub id: String,
    pub name: String,
    pub settings: Config,
    pub reserve_endpoints: Vec<String>,
    save_passwords: bool,
    protected_agent_password: String,
    protected_cluster_password: String,
}
impl Bookmark {
    fn wire(&self) -> V {
        json!({"id":self.id,"name":self.name,"settings":self.settings.wire(),"reserveEndpoints":self.reserve_endpoints,"savePasswords":self.save_passwords,"agentStored":!self.settings.agent_password.is_empty(),"clusterStored":!self.settings.cluster_password.is_empty()})
    }
}
#[derive(Clone, Deserialize, Serialize, Default)]
#[serde(default, rename_all = "PascalCase")]
struct Base {
    connection_id: String,
    cluster: String,
    infobase: String,
    user_name: String,
    save_passwords: bool,
    protected_password: String,
    #[serde(skip)]
    password: String,
}
impl Base {
    fn purpose(&self) -> String {
        format!("{}/{}/{}", self.connection_id, self.cluster, self.infobase)
    }
}
#[derive(Clone, Deserialize, Serialize, Default)]
#[serde(default, rename_all = "PascalCase")]
struct Data {
    connections: Vec<Bookmark>,
    infobase_authentication: Vec<Base>,
    secret_vault_id: String,
    selected_connection_id: String,
    server_profiles_version: u32,
    grids: BTreeMap<String, V>,
    variables: Fields,
    auto_refresh_seconds: u32,
    tree_width: f64,
    ras_service_name: String,
    update_repository: String,
}
#[derive(Clone)]
pub(super) struct Store {
    folder: PathBuf,
    prefs: Data,
    settings: V,
    warnings: Vec<String>,
}
fn load(path: &Path) -> R<V> {
    match std::fs::read_to_string(path) {
        Ok(s) => serde_json::from_str::<V>(s.trim_start_matches('\u{feff}'))
            .map_err(|e| format!("Ошибка чтения настроек: {e}")),
        Err(e) if e.kind() == std::io::ErrorKind::NotFound => Ok(json!({})),
        Err(e) => Err(e.to_string()),
    }
}
impl Store {
    pub fn open(folder: &Path) -> R<Self> {
        let mut prefs: Data = serde_json::from_value(load(&folder.join("workspace.json"))?)
            .map_err(|e| e.to_string())?;
        let settings = load(&folder.join("settings.json"))?;
        if !settings.is_object() {
            return Err("Ошибка формата settings.json".into());
        }
        if prefs.secret_vault_id.is_empty() {
            prefs.secret_vault_id = id()?
        }
        if prefs.tree_width < 100.0 {
            prefs.tree_width = 320.0
        }
        if prefs.ras_service_name.is_empty() {
            prefs.ras_service_name = "1C:Enterprise 8.3 Remote Server".into()
        }
        if prefs.update_repository.is_empty() {
            prefs.update_repository = "andrei-karpov/kRASka".into()
        }
        let mut warnings = vec![];
        let vault = vault::Vault::new(&prefs.secret_vault_id);
        for b in &mut prefs.connections {
            if !b.save_passwords {
                continue;
            }
            for (slot, source, kind) in [
                (
                    &mut b.settings.agent_password,
                    &b.protected_agent_password,
                    "agent",
                ),
                (
                    &mut b.settings.cluster_password,
                    &b.protected_cluster_password,
                    "cluster",
                ),
            ] {
                match vault.open(source, &format!("{}/{kind}", b.id)) {
                    Ok(pass) => *slot = pass,
                    Err(_) => warnings.push(format!(
                        "Для «{}» введите пароль заново: хранилище недоступно.",
                        b.name
                    )),
                }
            }
        }
        for base in &mut prefs.infobase_authentication {
            if base.save_passwords {
                match vault.open(&base.protected_password, &base.purpose()) {
                    Ok(pass) => base.password = pass,
                    Err(_) => warnings.push("Введите пароль администратора базы заново.".into()),
                }
            }
        }
        Ok(Self {
            prefs,
            settings,
            folder: folder.into(),
            warnings,
        })
    }
    pub fn startup(&self) -> V {
        let p = &self.prefs;
        let grids: BTreeMap<_, _> = p
            .grids
            .iter()
            .map(|(key, g)| (key, rename(g, false)))
            .collect();
        json!({"connections":p.connections.iter().map(Bookmark::wire).collect::<Vec<_>>(),
 "selectedConnectionId":p.selected_connection_id,"treeWidth":p.tree_width,"autoRefreshSeconds":p.auto_refresh_seconds,
 "rasServiceName":p.ras_service_name,"updateRepository":p.update_repository,"grids":grids,"variables":p.variables,
 "theme":self.settings["Theme"].as_str().unwrap_or("Dark"),"windows":cfg!(windows),"warnings":self.warnings,
 "sections":catalog()["sections"],"labels":catalog()["labels"],"flags":FLAG})
    }
    pub fn vars(&self) -> Fields {
        self.prefs.variables.clone()
    }
    pub fn server(&self, key: &str) -> R<Bookmark> {
        self.prefs
            .connections
            .iter()
            .find(|b| b.id == key)
            .cloned()
            .ok_or_else(|| "Сначала сохраните настройки сервера.".into())
    }
    pub fn auth(&self, server: &str, cluster: &str, base: &str) -> (String, String, bool) {
        self.prefs
            .infobase_authentication
            .iter()
            .find(|b| b.connection_id == server && b.cluster == cluster && b.infobase == base)
            .map(|b| (b.user_name.clone(), b.password.clone(), b.save_passwords))
            .unwrap_or_default()
    }
    pub fn update(&mut self, op: &str, d: &V) -> R<V> {
        let mut next = self.clone();
        let out = next.change(op, d)?;
        std::fs::create_dir_all(&self.folder).map_err(|e| e.to_string())?;
        if next.settings != self.settings {
            write_json(&self.folder.join("settings.json"), &next.settings, true)?;
        }
        write_json(
            &self.folder.join("workspace.json"),
            &json!(next.prefs),
            true,
        )?;
        *self = next;
        Ok(out)
    }
    fn change(&mut self, op: &str, d: &V) -> R<V> {
        let key = d.s("id");
        let remember = d.b("remember");
        let p = &mut self.prefs;
        let vault = vault::Vault::new(&p.secret_vault_id);
        match op {
            "preferences" => {
                if let Some(theme) = d["theme"].as_str() {
                    self.settings["Theme"] = json!(theme)
                }
                if let Some(s) = d["seconds"].as_u64() {
                    p.auto_refresh_seconds = s.min(86400) as u32;
                }
                if let Some(w) = d["width"].as_f64() {
                    p.tree_width = w;
                }
                if d["grid"].is_object() {
                    p.grids
                        .insert(d.s("section").into(), rename(&d["grid"], true));
                }
                if let Some(service) = d["service"].as_str() {
                    p.ras_service_name = service.into()
                }
                if let Some(repo) = d["repository"].as_str() {
                    p.update_repository = repo.into()
                }
                if d["variables"].is_object() {
                    let vars: Fields = serde_json::from_value(d["variables"].clone())
                        .map_err(|e| e.to_string())?;
                    if vars.keys().any(|k| secret(k)) {
                        return Err("Пароли нельзя сохранять как переменные.".into());
                    }
                    p.variables = vars;
                }
            }
            "removeServer" => {
                p.connections.retain(|b| b.id != key);
                p.infobase_authentication.retain(|b| b.connection_id != key);
                if p.selected_connection_id == key {
                    p.selected_connection_id.clear()
                }
            }
            "baseAuth" => {
                let cluster = d["ctx"].s("cluster");
                let base = d.s("baseId");
                if !p.connections.iter().any(|b| b.id == key)
                    || cluster.is_empty()
                    || base.is_empty()
                {
                    return Err("Выберите информационную базу.".into());
                }
                let mut entry = Base {
                    connection_id: key.into(),
                    cluster: cluster.into(),
                    infobase: base.into(),
                    user_name: d.s("user").into(),
                    save_passwords: remember,
                    ..Default::default()
                };
                let scope = entry.purpose();
                let old = p
                    .infobase_authentication
                    .iter()
                    .find(|e| e.purpose() == scope);
                entry.password = d["password"]
                    .as_str()
                    .or_else(|| {
                        old.filter(|o| o.user_name == entry.user_name)
                            .map(|o| o.password.as_str())
                    })
                    .unwrap_or("")
                    .into();
                if remember {
                    entry.protected_password = vault.seal(&entry.password, &scope)?;
                }
                p.infobase_authentication.retain(|e| e.purpose() != scope);
                p.infobase_authentication.push(entry);
            }
            "saveServer" => {
                let mut cfg: Config = serde_json::from_value(rename(&d["settings"], true))
                    .map_err(|e| e.to_string())?;
                cfg.validate()?;
                let old = p.connections.iter().position(|b| b.id == key);
                if old.is_none() && !key.is_empty() {
                    return Err("Сервер уже удалён.".into());
                }
                let key = if key.is_empty() {
                    id()?
                } else {
                    key.to_string()
                };
                let previous = old.map(|i| &p.connections[i].settings);
                let com = cfg.use_windows_authentication;
                let remember = remember && !com;
                if !com {
                    if !cfg.agent_user.is_empty() && cfg.agent_key.is_empty() {
                        cfg.agent_password = d["agentPassword"]
                            .as_str()
                            .or_else(|| {
                                previous
                                    .filter(|c| c.agent_user == cfg.agent_user)
                                    .map(|c| c.agent_password.as_str())
                            })
                            .unwrap_or("")
                            .into();
                    }
                    if !cfg.cluster_user.is_empty() && cfg.cluster_key.is_empty() {
                        cfg.cluster_password = d["clusterPassword"]
                            .as_str()
                            .or_else(|| {
                                previous
                                    .filter(|c| c.cluster_user == cfg.cluster_user)
                                    .map(|c| c.cluster_password.as_str())
                            })
                            .unwrap_or("")
                            .into();
                    }
                }
                let mut b = Bookmark {
                    id: key.clone(),
                    name: d.s("name").trim().into(),
                    settings: cfg,
                    save_passwords: remember,
                    ..Default::default()
                };
                if b.name.is_empty() {
                    b.name = if com {
                        b.settings.agent_endpoint.clone()
                    } else {
                        b.settings.endpoint.clone()
                    }
                }
                for addr in d["reserves"]
                    .rows()
                    .iter()
                    .filter_map(V::as_str)
                    .map(str::trim)
                    .filter(|s| !s.is_empty())
                {
                    address(addr)?;
                    if !b.reserve_endpoints.iter().any(|s| s == addr) {
                        b.reserve_endpoints.push(addr.into())
                    }
                }
                if remember {
                    b.protected_agent_password =
                        vault.seal(&b.settings.agent_password, &format!("{key}/agent"))?;
                    b.protected_cluster_password =
                        vault.seal(&b.settings.cluster_password, &format!("{key}/cluster"))?;
                }
                let result = b.wire();
                p.selected_connection_id = key;
                p.server_profiles_version = 1;
                if let Some(i) = old {
                    p.connections[i] = b
                } else {
                    p.connections.push(b)
                }
                return Ok(result);
            }
            _ => return Err("Неизвестная настройка.".into()),
        }
        Ok(json!(true))
    }
}
