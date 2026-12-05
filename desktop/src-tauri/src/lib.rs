use base64::{engine::general_purpose::STANDARD as BASE64, Engine as _};
use parking_lot::Mutex;
use portable_pty::{native_pty_system, CommandBuilder, MasterPty, PtySize};
use serde::{Deserialize, Serialize};
use std::collections::HashMap;
use std::fs;
use std::io::{BufRead, BufReader, Read, Write};
use std::path::{Path, PathBuf};
use std::process::{Command, Stdio};
use std::sync::Arc;
use std::thread;
use tauri::Manager;
use uuid::Uuid;

#[derive(Default, Clone)]
struct AppState {
    operations: Arc<Mutex<HashMap<String, u32>>>,
    terminals: Arc<Mutex<HashMap<String, PtySession>>>,
}

struct PtySession {
    master: Box<dyn MasterPty + Send>,
    writer: Mutex<Box<dyn Write + Send>>,
    child: Mutex<Box<dyn portable_pty::Child + Send>>,
}

#[derive(Debug, Serialize)]
#[serde(rename_all = "camelCase")]
struct DeckInfo {
    path: String,
    version: String,
}

#[derive(Debug, Serialize)]
#[serde(rename_all = "camelCase")]
struct ResourceFile {
    name: String,
    size: u64,
}

/// 发现到的已有项目容器配置组（与 CLI `deck discover` 语义一致）。
#[derive(Debug, Serialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase")]
struct DiscoveredConfig {
    directory: String,
    files: Vec<String>,
    /// complete：compose + Dockerfile + .env 齐全；partial：仅部分文件。
    completeness: String,
    suggested_name: String,
}

const COMPOSE_FILE_NAMES: [&str; 4] = ["compose.yaml", "compose.yml", "docker-compose.yaml", "docker-compose.yml"];
const DOCKERFILE_NAMES: [&str; 3] = ["Dockerfile", "Dockerfile.dev", "dockerfile"];
const COMMON_CONFIG_SUBDIRS: [&str; 6] = ["docker", "deploy", "dev", ".devcontainer", "container", "compose"];

/// 扫描一个目录下是否有容器配置组；deep 时额外扫描常见配置子目录。只读，不写任何文件。
fn discover_config_groups(root: &Path, deep: bool) -> Vec<DiscoveredConfig> {
    if !root.is_dir() {
        return Vec::new();
    }
    let mut candidates = vec![root.to_path_buf()];
    if deep {
        for sub in COMMON_CONFIG_SUBDIRS {
            let path = root.join(sub);
            if path.is_dir() {
                candidates.push(path);
            }
        }
    }
    let mut results = Vec::new();
    for dir in candidates {
        let mut files = Vec::new();
        for name in COMPOSE_FILE_NAMES {
            if dir.join(name).is_file() {
                files.push(name.to_string());
            }
        }
        if let Some(name) = DOCKERFILE_NAMES.iter().find(|name| dir.join(name).is_file()) {
            files.push((*name).to_string());
        }
        if dir.join(".env").is_file() {
            files.push(".env".to_string());
        }
        if files.is_empty() {
            continue;
        }
        let has_compose = files.iter().any(|f| COMPOSE_FILE_NAMES.contains(&f.as_str()));
        let has_dockerfile = files.iter().any(|f| DOCKERFILE_NAMES.contains(&f.as_str()));
        let has_env = files.iter().any(|f| f == ".env");
        let suggested = safe_resource_name(dir.file_name().and_then(|n| n.to_str()));
        results.push(DiscoveredConfig {
            directory: dir.to_string_lossy().to_string(),
            files,
            completeness: if has_compose && has_dockerfile && has_env { "complete" } else { "partial" }.to_string(),
            suggested_name: suggested,
        });
    }
    results
}

/// 把目录名转为合法的 Deck 资源名。
fn safe_resource_name(raw: Option<&str>) -> String {
    let raw = raw.unwrap_or("").trim();
    let cleaned: String = raw
        .chars()
        .map(|c| if c.is_ascii_alphanumeric() || c == '.' || c == '_' || c == '-' { c } else { '-' })
        .collect();
    let cleaned = cleaned.trim_matches('-');
    if cleaned.is_empty() { "imported".to_string() } else { cleaned.to_string() }
}

#[tauri::command]
fn discover_configs(root: String, deep: bool) -> Result<Vec<DiscoveredConfig>, String> {
    let path = PathBuf::from(&root);
    if !path.is_dir() {
        return Err(format!("目录不存在: {root}"));
    }
    Ok(discover_config_groups(&path, deep))
}

#[derive(Debug, Serialize)]
#[serde(rename_all = "camelCase")]
struct ResourceInfo {
    name: String,
    path: String,
    kind: String,
    complete: bool,
    tags: Vec<String>,
    /// 模板是否有仓库管理（deck-template.json 的 managed 字段）；非模板为 None
    managed: Option<bool>,
    container_name: Option<String>,
    /// images 的上游配置名（来自 .deck-metadata.sourceConfig）
    source_config: Option<String>,
    build_status: Option<String>,
    created_at: Option<String>,
    last_started: Option<String>,
    /// images 构建时使用的容器引擎
    engine: Option<String>,
    files: Vec<ResourceFile>,
}

#[derive(Debug, Serialize)]
#[serde(rename_all = "camelCase")]
struct ProjectSnapshot {
    root: String,
    config: Option<serde_json::Value>,
    /// Deck 的核心：模板配置的来源仓库。桌面端把它提升为一等公民展示。
    template_source: TemplateSourceInfo,
    templates: Vec<ResourceInfo>,
    custom: Vec<ResourceInfo>,
    images: Vec<ResourceInfo>,
    /// custom 配置是否纳入项目版本控制（Deck 的价值主张之一）。
    custom_tracked: bool,
    /// 项目是否有可用的版本控制根目录。
    has_vcs: bool,
}

/// 与 CLI 的 DeckConfig.RemoteTemplates 对应的桌面端只读视图。
#[derive(Debug, Serialize)]
#[serde(rename_all = "camelCase")]
struct TemplateSourceInfo {
    /// 仓库地址（HTTP(S) 或 SSH）。
    repository: String,
    branch: String,
    cache_ttl: String,
    auto_update: bool,
    /// 是否指向 Deck 官方模板仓库。
    official: bool,
    /// config.json 是否存在；缺省时展示 CLI 默认值。
    configured: bool,
    /// 仓库地址是否是用户自定义（非官方）。
    custom: bool,
}

/// 与 CLI 默认值保持一致：gitee 官方仓库 / main / 24h / 自动更新。
const OFFICIAL_REPOSITORIES: &[&str] = &[
    "https://gitee.com/zhaoquan/deck.git",
    "https://github.com/chatterzhao/deck.git",
    "git@gitee.com:zhaoquan/deck.git",
    "git@github.com:chatterzhao/deck.git",
];
const DEFAULT_REPOSITORY: &str = "https://gitee.com/zhaoquan/deck.git";
const DEFAULT_BRANCH: &str = "main";
const DEFAULT_CACHE_TTL: &str = "24h";

/// 从 config.json 解析 remoteTemplates；值缺失时回退到 CLI 默认，保持前端只处理一种形状。
fn parse_template_source(root: &Path) -> TemplateSourceInfo {
    let config_path = root.join(".deck").join("config.json");
    let text = fs::read_to_string(&config_path).ok();
    let value: Option<serde_json::Value> = text.as_deref().and_then(|raw| serde_json::from_str(raw).ok());

    let repository = value
        .as_ref()
        .and_then(|config| config.get("remoteTemplates")?.get("repository")?.as_str())
        .filter(|value| !value.trim().is_empty())
        .unwrap_or(DEFAULT_REPOSITORY)
        .to_string();
    let branch = value
        .as_ref()
        .and_then(|config| config.get("remoteTemplates")?.get("branch")?.as_str())
        .filter(|value| !value.trim().is_empty())
        .unwrap_or(DEFAULT_BRANCH)
        .to_string();
    let cache_ttl = value
        .as_ref()
        .and_then(|config| config.get("remoteTemplates")?.get("cacheTtl")?.as_str())
        .filter(|value| !value.trim().is_empty())
        .unwrap_or(DEFAULT_CACHE_TTL)
        .to_string();
    let auto_update = value
        .as_ref()
        .and_then(|config| config.get("remoteTemplates")?.get("autoUpdate")?.as_bool())
        .unwrap_or(true);

    let normalized = repository.trim_end_matches(".git").to_lowercase();
    let official = OFFICIAL_REPOSITORIES
        .iter()
        .any(|candidate| candidate.trim_end_matches(".git").to_lowercase() == normalized);

    TemplateSourceInfo {
        repository,
        branch,
        cache_ttl,
        auto_update,
        official,
        configured: value.is_some(),
        custom: !official,
    }
}

/// 判断 git 是否跟踪了 .deck/custom（Deck 的价值主张：配置以 git 管理，而非锁死在工具内）。
fn custom_is_tracked(root: &Path) -> bool {
    let output = Command::new("git")
        .args(["check-ignore", "-q", ".deck/custom"])
        .current_dir(root)
        .output();
    match output {
        Ok(result) => !result.status.success(),
        Err(_) => false,
    }
}

#[derive(Debug, Serialize)]
#[serde(rename_all = "camelCase")]
struct ProjectRootInfo {
    has_vcs: bool,
    vcs_root: Option<String>,
    has_deck: bool,
    /// 根目录是否已有可被 Deck 接管的容器配置（Dockerfile + 任一常见 compose 文件名）。
    root_container_config: bool,
}

#[derive(Debug, Default, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
struct DesktopSettings {
    cli_path: Option<String>,
    engine: Option<String>,
    /// 桌面端管理的项目根目录列表
    #[serde(default)]
    projects: Vec<String>,
    #[serde(default)]
    active_project: Option<String>,
    #[serde(default)]
    lang: Option<String>,
    #[serde(default)]
    theme: Option<String>,
    #[serde(default)]
    auto_download: Option<bool>,
}

#[derive(Debug, Serialize, Clone)]
#[serde(tag = "kind", rename_all = "camelCase")]
enum OperationMessage {
    Stdout {
        #[serde(rename = "operationId")]
        operation_id: String,
        line: String,
    },
    Stderr {
        #[serde(rename = "operationId")]
        operation_id: String,
        line: String,
    },
    Exit {
        #[serde(rename = "operationId")]
        operation_id: String,
        code: i32,
    },
}

#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
struct ImageMetadata {
    container_name: Option<String>,
    source_config: Option<String>,
    build_status: Option<u8>,
    created_at: Option<String>,
    last_started: Option<String>,
    engine: Option<String>,
    /// 规范格式标识；旧快照没有此字段。
    format: Option<String>,
    /// 规范 schema 版本；旧快照没有此字段（视为 0）。
    schema_version: Option<u8>,
}

/// .deck-metadata 的唯一读取入口：`format`/`schemaVersion` 决定规范格式，
/// 无标识的旧 JSON 与 KEY=VALUE 仅作只读兼容，由 CLI `deck images migrate` 升级。
fn parse_image_metadata(text: &str) -> Option<ImageMetadata> {
    let trimmed = text.trim_start_matches(|c: char| {
        matches!(c, '\u{feff}' | ' ' | '\t' | '\r' | '\n')
    });

    if trimmed.starts_with('{') {
        if let Ok(metadata) = serde_json::from_str::<ImageMetadata>(trimmed) {
            // 显式标识决定格式；未知格式或未来版本明确拒绝，避免静默误读。
            if metadata
                .format
                .as_deref()
                .is_some_and(|format| format != "deck-image-metadata")
            {
                return None;
            }
            if metadata.schema_version.is_some_and(|version| version > 1) {
                return None;
            }
            return Some(metadata);
        }
    }

    let mut metadata = ImageMetadata {
        container_name: None,
        source_config: None,
        build_status: None,
        created_at: None,
        last_started: None,
        engine: None,
        format: None,
        schema_version: None,
    };
    let mut found = false;
    for line in trimmed.lines() {
        let Some((key, value)) = line.split_once('=') else {
            continue;
        };
        let value = value.trim();
        if value.is_empty() {
            continue;
        }
        match key.trim() {
            "CONTAINER_NAME" => metadata.container_name = Some(value.to_string()),
            "SOURCE_CONFIG" => metadata.source_config = Some(value.to_string()),
            "ENGINE" => metadata.engine = Some(value.to_string()),
            "BUILD_STATUS" => metadata.build_status = parse_build_status(value),
            "CREATED_AT" => metadata.created_at = Some(value.to_string()),
            "LAST_STARTED" => metadata.last_started = Some(value.to_string()),
            _ => continue,
        }
        found = true;
    }
    found.then_some(metadata)
}

fn parse_build_status(value: &str) -> Option<u8> {
    if let Ok(number) = value.parse::<u8>() {
        return Some(number);
    }
    match value.to_ascii_lowercase().as_str() {
        "prepared" => Some(0),
        "building" => Some(1),
        "built" => Some(2),
        "running" => Some(3),
        "stopped" => Some(4),
        "failed" => Some(5),
        _ => None,
    }
}

impl ImageMetadata {
    fn build_status_label(&self) -> Option<String> {
        let label = match self.build_status? {
            0 => "Prepared",
            1 => "Building",
            2 => "Built",
            3 => "Running",
            4 => "Stopped",
            5 => "Failed",
            _ => "Unknown",
        };
        Some(label.to_string())
    }
}

pub fn run() {
    tauri::Builder::default()
        .plugin(tauri_plugin_dialog::init())
        .manage(AppState::default())
        .invoke_handler(tauri::generate_handler![
            deck_info,
            load_settings,
            save_settings,
            read_ssh_aliases,
            scan_project,
            discover_configs,
            inspect_project_root,
            save_template_source,
            read_config_file,
            write_config_file,
            git_custom_status,
            git_custom_commit,
            git_push,
            run_deck_json,
            run_deck,
            cancel_operation,
            check_update,
            terminal_open,
            terminal_write,
            terminal_resize,
            terminal_close
        ])
        .on_window_event(|window, event| {
            if matches!(event, tauri::WindowEvent::Destroyed) {
                let state = window.state::<AppState>();
                let terminals = state.terminals.clone();
                thread::spawn(move || {
                    for (_, session) in terminals.lock().drain() {
                        session.child.lock().kill().ok();
                    }
                });
            }
        })
        .run(tauri::generate_context!())
        .expect("error while running Deck Desktop");
}

#[tauri::command]
fn deck_info(explicit_path: Option<String>) -> Result<DeckInfo, String> {
    let path = find_deck(explicit_path.as_deref())?;
    let output = Command::new(&path)
        .arg("-V")
        .output()
        .map_err(|error| format!("无法执行 Deck CLI: {error}"))?;
    if !output.status.success() {
        return Err(String::from_utf8_lossy(&output.stderr).trim().to_string());
    }
    let version = String::from_utf8_lossy(&output.stdout).trim().to_string();
    Ok(DeckInfo {
        path: path.to_string_lossy().to_string(),
        version,
    })
}

fn find_deck(explicit_path: Option<&str>) -> Result<PathBuf, String> {
    if let Some(path) = explicit_path.filter(|value| !value.trim().is_empty()) {
        let candidate = PathBuf::from(path);
        if candidate.is_file() {
            return Ok(candidate);
        }
    }

    if let Ok(current) = std::env::current_exe() {
        let name = if cfg!(windows) { "deck.exe" } else { "deck" };
        let candidate = current.with_file_name(name);
        if candidate.is_file() {
            return Ok(candidate);
        }
    }

    if let Some(path) = std::env::var_os("DECK_CLI_PATH") {
        let candidate = PathBuf::from(path);
        if candidate.is_file() {
            return Ok(candidate);
        }
    }

    let name = if cfg!(windows) { "deck.exe" } else { "deck" };
    for directory in std::env::split_paths(&std::env::var_os("PATH").unwrap_or_default()) {
        let candidate = directory.join(name);
        if candidate.is_file() {
            return Ok(candidate);
        }
    }

    Err("未在应用目录、DECK_CLI_PATH 或 PATH 环境变量中检查到 deck CLI。请在设置中指定有效路径。".to_string())
}

#[tauri::command]
fn load_settings() -> Result<DesktopSettings, String> {
    let path = settings_path();
    if !path.is_file() {
        return Ok(DesktopSettings::default());
    }
    let json = fs::read_to_string(path).map_err(|error| error.to_string())?;
    serde_json::from_str(&json).map_err(|error| error.to_string())
}

#[tauri::command]
fn save_settings(settings: DesktopSettings) -> Result<(), String> {
    let path = settings_path();
    if let Some(parent) = path.parent() {
        fs::create_dir_all(parent).map_err(|error| error.to_string())?;
    }
    let json = serde_json::to_string_pretty(&settings).map_err(|error| error.to_string())?;
    fs::write(path, json).map_err(|error| error.to_string())
}

fn settings_path() -> PathBuf {
    PathBuf::from(std::env::var_os("USERPROFILE").or_else(|| std::env::var_os("HOME")).unwrap_or_default())
        .join(".deck")
        .join("desktop")
        .join("settings.json")
}

#[tauri::command]
fn scan_project(root: String) -> Result<ProjectSnapshot, String> {
    let root_path = PathBuf::from(&root);
    if !root_path.is_dir() {
        return Err(format!("项目目录不存在: {root}"));
    }
    let deck_dir = root_path.join(".deck");
    let config = fs::read_to_string(deck_dir.join("config.json"))
        .ok()
        .and_then(|text| serde_json::from_str(&text).ok());

    let custom_tracked = custom_is_tracked(&root_path);
    let has_vcs = root_path.join(".git").is_dir()
        || root_path.join(".hg").is_dir()
        || root_path.join(".svn").is_dir();

    Ok(ProjectSnapshot {
        template_source: parse_template_source(&root_path),
        root,
        templates: scan_resources(&deck_dir.join("templates"), "template"),
        custom: scan_resources(&deck_dir.join("custom"), "custom"),
        images: scan_resources(&deck_dir.join("images"), "image"),
        config,
        custom_tracked,
        has_vcs,
    })
}

/// 受控地切换模板仓库：只改 .deck/config.json 的 remoteTemplates.repository/branch，
/// 保留 registry 等其余字段。仓库地址必须是常见 git URL，防止写入任意内容。
#[tauri::command]
fn save_template_source(root: String, repository: String, branch: String) -> Result<TemplateSourceInfo, String> {
    let root_path = PathBuf::from(&root);
    let config_path = root_path.join(".deck").join("config.json");
    if !config_path.is_file() {
        return Err("项目尚未初始化 .deck/config.json，请先运行 deck start。".to_string());
    }

    let repository = repository.trim().to_string();
    if !is_valid_repository(&repository) {
        return Err("仓库地址无效：仅支持 http://、https://、git@ 或 ssh:// 开头的 git 仓库地址。".to_string());
    }
    let branch = branch.trim().to_string();
    if !is_simple_name(&branch) && !branch.contains('/') {
        return Err("分支名无效。".to_string());
    }
    if branch.contains("..") || branch.contains('\0') || branch.trim() != branch {
        return Err("分支名无效。".to_string());
    }

    let text = fs::read_to_string(&config_path).map_err(|error| format!("读取配置失败: {error}"))?;
    let mut config: serde_json::Value =
        serde_json::from_str(&text).map_err(|error| format!("配置不是合法 JSON: {error}"))?;
    let remote = config
        .as_object_mut()
        .ok_or("config.json 顶层必须是对象")?
        .entry("remoteTemplates")
        .or_insert_with(|| serde_json::json!({}));
    let remote = remote.as_object_mut().ok_or("remoteTemplates 必须是对象")?;
    remote.insert("repository".to_string(), serde_json::Value::String(repository));
    remote.insert("branch".to_string(), serde_json::Value::String(branch));

    let pretty = serde_json::to_string_pretty(&config).map_err(|error| error.to_string())?;
    fs::write(&config_path, pretty).map_err(|error| format!("保存配置失败: {error}"))?;
    Ok(parse_template_source(&root_path))
}

fn is_valid_repository(value: &str) -> bool {
    if value.is_empty() || value.len() > 512 || value.contains('\n') || value.contains('\r') || value.contains('\0') {
        return false;
    }
    value.starts_with("http://")
        || value.starts_with("https://")
        || value.starts_with("git@")
        || value.starts_with("ssh://")
}

/// 检查所选目录是否是项目根目录：
/// 版本控制目录是根目录的可靠标记；同时报告 .deck 是否已初始化。
#[tauri::command]
fn inspect_project_root(path: String) -> Result<ProjectRootInfo, String> {
    let start = PathBuf::from(&path);
    if !start.is_dir() {
        return Err(format!("目录不存在或不是文件夹: {path}"));
    }

    let mut vcs_root = None;
    let mut current = Some(start.as_path());

    for _ in 0..12 {
        let Some(directory) = current else { break };

        if [".git", ".hg", ".svn"]
            .iter()
            .any(|marker| directory.join(marker).exists())
        {
            vcs_root = Some(directory.to_string_lossy().to_string());
            break;
        }

        current = directory.parent();
    }

    let has_vcs = [".git", ".hg", ".svn"]
        .iter()
        .any(|marker| start.join(marker).exists());

    let compose_files = ["compose.yaml", "compose.yml", "docker-compose.yaml", "docker-compose.yml"];
    let root_container_config = start.join("Dockerfile").is_file()
        && compose_files.iter().any(|name| start.join(name).is_file());

    Ok(ProjectRootInfo {
        has_vcs,
        vcs_root,
        has_deck: start.join(".deck").is_dir(),
        root_container_config,
    })
}

fn scan_resources(directory: &Path, kind: &str) -> Vec<ResourceInfo> {
    let Ok(entries) = fs::read_dir(directory) else {
        return Vec::new();
    };
    let mut resources = Vec::new();
    for entry in entries.flatten() {
        let path = entry.path();
        if !path.is_dir() {
            continue;
        }
        let complete = ["Dockerfile", "compose.yaml", ".env"]
            .iter()
            .all(|file| path.join(file).is_file());

        let metadata: Option<ImageMetadata> = fs::read_to_string(path.join(".deck-metadata"))
            .ok()
            .and_then(|text| parse_image_metadata(&text));

        resources.push(ResourceInfo {
            name: entry.file_name().to_string_lossy().to_string(),
            path: path.to_string_lossy().to_string(),
            kind: kind.to_string(),
            complete,
            tags: read_template_tags(&path),
            managed: read_template_managed(&path),
            container_name: metadata.as_ref().and_then(|item| item.container_name.clone()),
            source_config: metadata.as_ref().and_then(|item| item.source_config.clone()),
            build_status: metadata.as_ref().and_then(ImageMetadata::build_status_label),
            created_at: metadata.as_ref().and_then(|item| item.created_at.clone()),
            last_started: metadata.as_ref().and_then(|item| item.last_started.clone()),
            engine: metadata.as_ref().and_then(|item| item.engine.clone()),
            files: scan_config_files(&path),
        });
    }
    resources.sort_by(|left, right| left.name.cmp(&right.name));
    resources
}

/// 模板标签来自配置目录中的 deck-template.json（模板仓库可版本化该文件）。
#[derive(Debug, Deserialize)]
struct TemplateMeta {
    #[serde(default)]
    tags: Vec<String>,
    #[serde(default)]
    managed: bool,
}

/// 模板是否有仓库管理：读 deck-template.json 的 managed；不存在视为未管理。
fn read_template_managed(directory: &Path) -> Option<bool> {
    let meta = fs::read_to_string(directory.join("deck-template.json")).ok()
        .and_then(|text| serde_json::from_str::<TemplateMeta>(&text).ok())?;
    Some(meta.managed)
}

/// 只读 ~/.ssh/config 中的 Host / HostName 映射，供仓库地址智能选择。
/// 明确不读取 IdentityFile、证书或任何密钥内容。
#[tauri::command]
fn read_ssh_aliases() -> Vec<serde_json::Value> {
    let home = std::env::var("HOME").unwrap_or_default();
    let path = Path::new(&home).join(".ssh").join("config");
    let text = match fs::read_to_string(&path) {
        Ok(value) => value,
        Err(_) => return Vec::new(),
    };
    let mut aliases: Vec<serde_json::Value> = Vec::new();
    let mut current: Option<String> = None;
    for raw in text.lines() {
        let line = raw.trim();
        if line.is_empty() || line.starts_with('#') { continue; }
        let mut parts = line.split_whitespace();
        let key = parts.next().unwrap_or("").to_ascii_lowercase();
        let value = parts.collect::<Vec<_>>().join(" ");
        if key == "host" {
            // 一个 Host 可能列出多个别名，只取非通配符的第一个作为展示名。
            if let Some(alias) = value.split_whitespace().find(|item| !item.contains('*') && !item.contains('?')) {
                current = Some(alias.to_string());
            } else {
                current = None;
            }
        } else if key == "hostname" {
            if let Some(alias) = current.take() {
                aliases.push(serde_json::json!({ "alias": alias, "hostname": value }));
            }
        }
    }
    aliases
}

fn read_template_tags(directory: &Path) -> Vec<String> {
    fs::read_to_string(directory.join("deck-template.json"))
        .ok()
        .and_then(|text| serde_json::from_str::<TemplateMeta>(&text).ok())
        .map(|meta| meta.tags)
        .unwrap_or_default()
}

fn scan_config_files(directory: &Path) -> Vec<ResourceFile> {
    let Ok(entries) = fs::read_dir(directory) else {
        return Vec::new();
    };
    let mut files: Vec<ResourceFile> = entries
        .flatten()
        .filter(|entry| entry.path().is_file())
        .filter(|entry| entry.file_name() != ".deck-metadata")
        .filter_map(|entry| {
            let size = entry.metadata().ok()?.len();
            Some(ResourceFile {
                name: entry.file_name().to_string_lossy().to_string(),
                size,
            })
        })
        .collect();
    files.sort_by(|left, right| left.name.cmp(&right.name));
    files
}

/// 把资源内的文件名解析为受控路径：
/// 只允许简单文件名，且必须位于项目 .deck/<layer>/<name>/ 之内。
fn resolve_config_path(
    root: &str,
    layer: &str,
    name: &str,
    file: &str,
) -> Result<PathBuf, String> {
    if !matches!(layer, "custom" | "images" | "templates") {
        return Err(format!("不允许的层级: {layer}"));
    }
    if !is_simple_name(name) || !is_simple_name(file) {
        return Err("资源名或文件名不合法（禁止路径分隔符与 ..）".to_string());
    }

    let base = PathBuf::from(root)
        .join(".deck")
        .join(layer)
        .join(name)
        .canonicalize()
        .map_err(|_| "配置目录不存在".to_string())?;
    let candidate = base.join(file);

    if candidate.canonicalize().ok().map(|path| path.starts_with(&base)) != Some(true) {
        return Err("文件不在允许的配置目录内".to_string());
    }

    Ok(candidate)
}

fn is_simple_name(value: &str) -> bool {
    !value.is_empty()
        && value != "."
        && value != ".."
        && !value.contains('/')
        && !value.contains('\\')
        && !value.contains('\0')
}

#[tauri::command]
fn read_config_file(root: String, layer: String, name: String, file: String) -> Result<String, String> {
    let path = resolve_config_path(&root, &layer, &name, &file)?;
    fs::read_to_string(path).map_err(|error| format!("读取文件失败: {error}"))
}

#[tauri::command]
fn write_config_file(
    root: String,
    layer: String,
    name: String,
    file: String,
    content: String,
) -> Result<(), String> {
    // templates 每次 start 会被远程覆盖，images 是构建快照，二者都不允许在 UI 编辑
    if layer != "custom" {
        return Err(format!("{layer} 是只读层，不能从桌面端编辑"));
    }

    let path = resolve_config_path(&root, &layer, &name, &file)?;
    fs::write(path, content).map_err(|error| format!("保存文件失败: {error}"))
}

fn run_git(root: &str, args: &[&str]) -> Result<String, String> {
    let output = Command::new("git")
        .args(args)
        .current_dir(root)
        .output()
        .map_err(|error| format!("无法执行 git: {error}"))?;

    let stdout = String::from_utf8_lossy(&output.stdout).trim().to_string();

    if output.status.success() {
        Ok(stdout)
    } else {
        let stderr = String::from_utf8_lossy(&output.stderr).trim().to_string();
        Err(if stderr.is_empty() { format!("git {} 失败", args.join(" ")) } else { stderr })
    }
}

#[tauri::command]
fn git_custom_status(root: String, name: String) -> Result<Vec<String>, String> {
    if !is_simple_name(&name) {
        return Err("配置名不合法".to_string());
    }

    let relative = format!(".deck/custom/{name}");
    let output = run_git(&root, &["status", "--porcelain", "--", &relative])?;
    Ok(output.lines().map(|line| line.to_string()).collect())
}

#[tauri::command]
fn git_custom_commit(root: String, name: String, message: String) -> Result<(), String> {
    if !is_simple_name(&name) {
        return Err("配置名不合法".to_string());
    }

    let message = message.trim().to_string();
    if message.is_empty() {
        return Err("提交说明不能为空".to_string());
    }

    let relative = format!(".deck/custom/{name}");
    run_git(&root, &["add", "--", &relative])?;
    run_git(&root, &["commit", "-m", &message, "--", &relative])?;
    Ok(())
}

#[tauri::command]
fn git_push(root: String) -> Result<String, String> {
    run_git(&root, &["push"])
}

/// 一次性执行 Deck CLI 命令并捕获 stdout/stderr，供桌面端解析 `--json` 输出。
/// 与 run_deck 不同：不走 Channel 流式输出，适合 repo list/templates/status/drift 等短查询。
#[tauri::command]
fn run_deck_json(cli_path: String, args: Vec<String>, cwd: String) -> Result<String, String> {
    let mut command = Command::new(&cli_path);
    command
        .args(&args)
        .current_dir(&cwd)
        .stdin(Stdio::null())
        .stdout(Stdio::piped())
        .stderr(Stdio::piped());
    #[cfg(windows)]
    {
        use std::os::windows::process::CommandExt;
        command.creation_flags(0x08000000);
    }
    let output = command
        .output()
        .map_err(|error| format!("启动 Deck 命令失败: {error}"))?;

    let stdout = String::from_utf8_lossy(&output.stdout).trim().to_string();
    if !output.status.success() {
        let stderr = String::from_utf8_lossy(&output.stderr).trim().to_string();
        return Err(if stderr.is_empty() { format!("deck {} 退出码 {}", args.join(" "), output.status) } else { stderr });
    }

    Ok(extract_json_output(&stdout))
}

/// CLI 在 JSON 前会输出日志行（如 `info: Deck.Console[0]`），其中可能含 `[`。
/// 因此按行扫描，只接受"行首即为 { 或 [" 的位置作为 JSON 起点。
fn extract_json_output(stdout: &str) -> String {
    let mut offset = 0usize;
    for line in stdout.split_inclusive('\n') {
        let trimmed = line.trim_start();
        if trimmed.starts_with('{') || trimmed.starts_with('[') {
            let leading = line.len() - trimmed.len();
            return stdout[offset + leading..].to_string();
        }
        offset += line.len();
    }
    stdout.to_string()
}

#[tauri::command]
async fn run_deck(
    state: tauri::State<'_, AppState>,
    channel: tauri::ipc::Channel<OperationMessage>,
    cli_path: String,
    args: Vec<String>,
    cwd: String,
    engine: Option<String>,
) -> Result<String, String> {
    let operation_id = Uuid::new_v4().to_string();
    let mut command = Command::new(cli_path);
    command
        .args(args)
        .current_dir(cwd)
        .stdin(Stdio::null())
        .stdout(Stdio::piped())
        .stderr(Stdio::piped());
    #[cfg(windows)]
    {
        use std::os::windows::process::CommandExt;
        command.creation_flags(0x08000000);
    }
    #[cfg(unix)]
    {
        use std::os::unix::process::CommandExt;
        command.process_group(0);
    }
    if let Some(engine) = engine {
        if engine == "kiri" {
            command.env("DOCKER_CONTEXT", "kiri");
        } else {
            command.env_remove("DOCKER_CONTEXT");
        }
    }

    let mut child = command
        .spawn()
        .map_err(|error| format!("启动 Deck 命令失败: {error}"))?;
    let pid = child.id();
    state.operations.lock().insert(operation_id.clone(), pid);
    let stdout = child.stdout.take().ok_or("无法读取命令输出")?;
    let stderr = child.stderr.take().ok_or("无法读取错误输出")?;

    let stdout_channel = channel.clone();
    let stdout_id = operation_id.clone();
    thread::spawn(move || {
        stream_lines(stdout_channel, stdout_id, stdout, OperationStream::Stdout);
    });
    let stderr_channel = channel.clone();
    let stderr_id = operation_id.clone();
    thread::spawn(move || {
        stream_lines(stderr_channel, stderr_id, stderr, OperationStream::Stderr);
    });

    let exit_channel = channel;
    let exit_id = operation_id.clone();
    let exit_state = state.inner().clone();
    thread::spawn(move || {
        let code = child.wait().map(|status| status.code().unwrap_or(-1)).unwrap_or(-1);
        exit_state.operations.lock().remove(&exit_id);
        let _ = exit_channel.send(OperationMessage::Exit {
            operation_id: exit_id,
            code,
        });
    });

    Ok(operation_id)
}

#[derive(Clone, Copy)]
enum OperationStream {
    Stdout,
    Stderr,
}

fn stream_lines<R: Read>(
    channel: tauri::ipc::Channel<OperationMessage>,
    operation_id: String,
    reader: R,
    stream: OperationStream,
) {
    let mut reader = BufReader::new(reader);
    let mut buffer = Vec::new();
    loop {
        buffer.clear();
        match reader.read_until(b'\n', &mut buffer) {
            Ok(0) => break,
            Ok(_) => {}
            Err(_) => break,
        }
        while buffer.ends_with(b"\n") || buffer.ends_with(b"\r") {
            buffer.pop();
        }
        let line = String::from_utf8_lossy(&buffer).into_owned();
        let message = match stream {
            OperationStream::Stdout => OperationMessage::Stdout {
                operation_id: operation_id.clone(),
                line,
            },
            OperationStream::Stderr => OperationMessage::Stderr {
                operation_id: operation_id.clone(),
                line,
            },
        };
        if channel.send(message).is_err() {
            break;
        }
    }
}

#[tauri::command]
fn cancel_operation(state: tauri::State<'_, AppState>, operation_id: String) -> Result<(), String> {
    let pid = state
        .operations
        .lock()
        .remove(&operation_id)
        .ok_or("操作不存在或已结束")?;
    #[cfg(windows)]
    {
        use std::os::windows::process::CommandExt;
        Command::new("taskkill")
            .args(["/T", "/F", "/PID", &pid.to_string()])
            .creation_flags(0x08000000)
            .status()
            .map_err(|error| error.to_string())?;
    }
    #[cfg(not(windows))]
    {
        Command::new("kill")
            .arg(format!("-{pid}"))
            .status()
            .map_err(|error| error.to_string())?;
    }
    Ok(())
}

/// 检查更新：Rust 侧发 HTTPS 请求，避免 WebView fetch 受 CSP / 代理影响。
/// App Store 构建由 channel=appstore 接管，不查 GitHub。
#[tauri::command]
fn check_update(current: String, channel: String) -> Result<serde_json::Value, String> {
    // CLI 返回形如 "deck 1.1.0"，先剥离非数字前缀再比较。
    let current = current.trim().trim_start_matches(|c: char| !c.is_ascii_digit()).to_string();
    if channel == "appstore" {
        return Ok(serde_json::json!({
            "channel": "appstore", "current": current, "latest": "", "tag": "",
            "notes": "", "publishedAt": "", "downloadPage": "", "hasUpdate": false
        }));
    }

    let client = reqwest::blocking::Client::builder()
        .timeout(std::time::Duration::from_secs(8))
        .user_agent("deck-desktop")
        .build()
        .map_err(|e| format!("HTTP 客户端初始化失败: {e}"))?;
    let response = client
        .get("https://api.github.com/repos/chatterzhao/deck/releases/latest")
        .header("Accept", "application/vnd.github+json")
        .send()
        .map_err(|e| format!("请求失败: {e}"))?;
    if !response.status().is_success() {
        return Err(format!("GitHub API 返回 {}", response.status()));
    }
    let body: serde_json::Value = response.json().map_err(|e| format!("解析失败: {e}"))?;
    let tag = body.get("tag_name").and_then(|v| v.as_str()).unwrap_or("").to_string();
    let latest = tag.trim_start_matches('v').to_string();
    let page = body.get("html_url").and_then(|v| v.as_str())
        .unwrap_or("https://github.com/chatterzhao/deck/releases/latest").to_string();
    Ok(serde_json::json!({
        "channel": "github",
        "current": current,
        "latest": latest,
        "tag": tag,
        "notes": body.get("body").and_then(|v| v.as_str()).unwrap_or(""),
        "publishedAt": body.get("published_at").and_then(|v| v.as_str()).unwrap_or(""),
        "downloadPage": page,
        "hasUpdate": !latest.is_empty() && compare_versions(&latest, &current) > 0
    }))
}

fn compare_versions(a: &str, b: &str) -> i32 {
    let parse = |v: &str| -> Vec<i32> {
        v.trim_start_matches(|c: char| !c.is_ascii_digit())
            .split(['.', '-'])
            .map(|part| part.parse::<i32>().unwrap_or(0))
            .collect()
    };
    let (pa, pb) = (parse(a), parse(b));
    for i in 0..pa.len().max(pb.len()) {
        let diff = pa.get(i).copied().unwrap_or(0) - pb.get(i).copied().unwrap_or(0);
        if diff != 0 { return diff; }
    }
    0
}

#[tauri::command]
async fn terminal_open(
    state: tauri::State<'_, AppState>,
    cwd: String,
    shell: Option<String>,
    cols: u16,
    rows: u16,
    data_channel: tauri::ipc::Channel<String>,
    exit_channel: tauri::ipc::Channel<()>,
) -> Result<String, String> {
    let id = Uuid::new_v4().to_string();
    let system = native_pty_system();
    let pair = system
        .openpty(PtySize {
            rows,
            cols,
            pixel_width: 0,
            pixel_height: 0,
        })
        .map_err(|error| format!("无法创建 PTY: {error}"))?;
    let shell = shell.unwrap_or_else(default_shell);
    let mut command = CommandBuilder::new(shell);
    command.cwd(cwd);
    let child = pair
        .slave
        .spawn_command(command)
        .map_err(|error| format!("无法启动终端: {error}"))?;
    let reader = pair.master.try_clone_reader().map_err(|error| error.to_string())?;
    let writer = pair.master.take_writer().map_err(|error| error.to_string())?;
    let master = pair.master;

    thread::spawn(move || stream_terminal(data_channel, exit_channel, reader));
    state.terminals.lock().insert(
        id.clone(),
        PtySession {
            master,
            writer: Mutex::new(writer),
            child: Mutex::new(child),
        },
    );
    Ok(id)
}

fn default_shell() -> String {
    if cfg!(windows) {
        "powershell.exe".to_string()
    } else {
        std::env::var("SHELL").unwrap_or_else(|_| "/bin/bash".to_string())
    }
}

fn stream_terminal<R: Read>(
    data_channel: tauri::ipc::Channel<String>,
    exit_channel: tauri::ipc::Channel<()>,
    mut reader: R,
) {
    let mut buffer = [0_u8; 8192];
    loop {
        let read = match reader.read(&mut buffer) {
            Ok(0) => break,
            Ok(read) => read,
            Err(_) => break,
        };
        let data = BASE64.encode(&buffer[..read]);
        if data_channel.send(data).is_err() {
            break;
        }
    }
    let _ = exit_channel.send(());
}

#[tauri::command]
async fn terminal_write(state: tauri::State<'_, AppState>, id: String, data: String) -> Result<(), String> {
    let bytes = BASE64.decode(data).map_err(|error| error.to_string())?;
    let terminals = state.terminals.lock();
    let session = terminals.get(&id).ok_or("终端会话不存在")?;
    session
        .writer
        .lock()
        .write_all(&bytes)
        .map_err(|error| error.to_string())?;
    Ok(())
}

#[tauri::command]
async fn terminal_resize(
    state: tauri::State<'_, AppState>,
    id: String,
    cols: u16,
    rows: u16,
) -> Result<(), String> {
    let terminals = state.terminals.lock();
    let session = terminals.get(&id).ok_or("终端会话不存在")?;
    session
        .master
        .resize(PtySize {
            rows,
            cols,
            pixel_width: 0,
            pixel_height: 0,
        })
        .map_err(|error| error.to_string())
}

#[tauri::command]
async fn terminal_close(state: tauri::State<'_, AppState>, id: String) -> Result<(), String> {
    let session = state.terminals.lock().remove(&id).ok_or("终端会话不存在")?;
    session.child.lock().kill().map_err(|error| error.to_string())?;
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn discover_config_groups_detects_variants_and_subdirs() {
        let root = std::env::temp_dir().join(format!("deck-discover-test-{}", Uuid::new_v4()));
        fs::create_dir_all(root.join("docker")).unwrap();
        fs::write(root.join("docker-compose.yml"), "services: {}").unwrap();
        fs::write(root.join("docker/compose.yaml"), "services: {}").unwrap();
        fs::write(root.join("docker/Dockerfile.dev"), "FROM alpine").unwrap();
        fs::write(root.join("docker/.env"), "PROJECT_NAME=demo").unwrap();

        let shallow = discover_config_groups(&root, false);
        assert_eq!(shallow.len(), 1);
        assert_eq!(shallow[0].completeness, "partial");
        assert!(shallow[0].files.contains(&"docker-compose.yml".to_string()));

        let deep = discover_config_groups(&root, true);
        assert_eq!(deep.len(), 2);
        let docker = deep.iter().find(|g| g.directory.ends_with("docker")).unwrap();
        assert_eq!(docker.completeness, "complete");
        assert_eq!(docker.suggested_name, "docker");

        fs::remove_dir_all(root).unwrap();
    }

    #[test]
    fn safe_resource_name_sanitizes_and_falls_back() {
        assert_eq!(safe_resource_name(Some("my-app")), "my-app");
        assert_eq!(safe_resource_name(Some("My App!")), "My-App");
        assert_eq!(safe_resource_name(Some("!!!")), "imported");
        assert_eq!(safe_resource_name(None), "imported");
    }

    #[test]
    fn operation_message_serializes_channel_contract() {
        let message = OperationMessage::Stdout {
            operation_id: "operation-1".to_string(),
            line: "ready".to_string(),
        };
        let value = serde_json::to_value(message).unwrap();
        assert_eq!(value["kind"], "stdout");
        assert_eq!(value["operationId"], "operation-1");
        assert_eq!(value["line"], "ready");
    }

    #[test]
    fn scan_resources_reads_completeness_and_container_name() {
        let root = std::env::temp_dir().join(format!("deck-desktop-test-{}", Uuid::new_v4()));
        let resource = root.join("images").join("demo-dev");
        fs::create_dir_all(&resource).unwrap();
        fs::write(resource.join("Dockerfile"), "FROM alpine").unwrap();
        fs::write(resource.join("compose.yaml"), "services: {}").unwrap();
        fs::write(resource.join(".env"), "PROJECT_NAME=demo").unwrap();
        fs::write(
            resource.join(".deck-metadata"),
            r#"{"containerName":"demo","sourceConfig":"demo-custom","buildStatus":3,"createdAt":"2026-11-30T10:00:00Z"}"#,
        )
        .unwrap();

        let resources = scan_resources(&root.join("images"), "image");

        assert_eq!(resources.len(), 1);
        assert!(resources[0].complete);
        assert_eq!(resources[0].container_name.as_deref(), Some("demo"));
        assert_eq!(resources[0].source_config.as_deref(), Some("demo-custom"));
        assert_eq!(resources[0].build_status.as_deref(), Some("Running"));
        assert_eq!(resources[0].files.len(), 3);
        fs::remove_dir_all(root).unwrap();
    }

    #[test]
    fn scan_resources_reads_legacy_key_value_metadata() {
        let root = std::env::temp_dir().join(format!("deck-desktop-test-{}", Uuid::new_v4()));
        let resource = root.join("images").join("demo-dev");
        fs::create_dir_all(&resource).unwrap();
        fs::write(
            resource.join(".deck-metadata"),
            "IMAGE_NAME=demo-dev\nSOURCE_CONFIG=demo-custom\nENGINE=kiri\nCONTAINER_NAME=demo-container\nBUILD_STATUS=Running\nCREATED_AT=2026-12-02T01:00:00Z\n",
        )
        .unwrap();

        let resources = scan_resources(&root.join("images"), "image");

        assert_eq!(resources.len(), 1);
        assert_eq!(resources[0].container_name.as_deref(), Some("demo-container"));
        assert_eq!(resources[0].source_config.as_deref(), Some("demo-custom"));
        assert_eq!(resources[0].build_status.as_deref(), Some("Running"));
        assert_eq!(resources[0].engine.as_deref(), Some("kiri"));
        assert_eq!(resources[0].created_at.as_deref(), Some("2026-12-02T01:00:00Z"));
        fs::remove_dir_all(root).unwrap();
    }

    #[test]
    fn scan_resources_reads_canonical_metadata_with_format_marker() {
        let root = std::env::temp_dir().join(format!("deck-desktop-test-{}", Uuid::new_v4()));
        let resource = root.join("images").join("demo-build");
        fs::create_dir_all(&resource).unwrap();
        fs::write(
            resource.join(".deck-metadata"),
            r#"{"format":"deck-image-metadata","schemaVersion":1,"imageName":"demo-build","sourceConfig":"demo-custom","engine":"docker","buildStatus":2,"projectRoot":"/tmp/project"}"#,
        )
        .unwrap();

        let resources = scan_resources(&root.join("images"), "image");

        assert_eq!(resources.len(), 1);
        assert_eq!(resources[0].source_config.as_deref(), Some("demo-custom"));
        assert_eq!(resources[0].build_status.as_deref(), Some("Built"));
        assert_eq!(resources[0].engine.as_deref(), Some("docker"));
        fs::remove_dir_all(root).unwrap();
    }

    #[test]
    fn scan_resources_rejects_unknown_schema_version() {
        let root = std::env::temp_dir().join(format!("deck-desktop-test-{}", Uuid::new_v4()));
        let resource = root.join("images").join("future-build");
        fs::create_dir_all(&resource).unwrap();
        fs::write(
            resource.join(".deck-metadata"),
            r#"{"format":"deck-image-metadata","schemaVersion":2,"sourceConfig":"future-custom","buildStatus":3}"#,
        )
        .unwrap();

        let resources = scan_resources(&root.join("images"), "image");

        assert_eq!(resources.len(), 1);
        assert_eq!(resources[0].source_config, None);
        assert_eq!(resources[0].build_status, None);
        fs::remove_dir_all(root).unwrap();
    }

    #[test]
    fn scan_resources_rejects_unknown_metadata_format() {
        let root = std::env::temp_dir().join(format!("deck-desktop-test-{}", Uuid::new_v4()));
        let resource = root.join("images").join("unknown-format");
        fs::create_dir_all(&resource).unwrap();
        fs::write(
            resource.join(".deck-metadata"),
            r#"{"format":"something-else","schemaVersion":1,"sourceConfig":"unknown-custom","buildStatus":3}"#,
        )
        .unwrap();

        let resources = scan_resources(&root.join("images"), "image");

        assert_eq!(resources.len(), 1);
        assert_eq!(resources[0].source_config, None);
        assert_eq!(resources[0].build_status, None);
        fs::remove_dir_all(root).unwrap();
    }

    #[test]
    fn inspect_project_root_detects_vcs_and_deck_state() {
        let root = std::env::temp_dir().join(format!("deck-root-test-{}", Uuid::new_v4()));
        let nested = root.join("src").join("app");
        fs::create_dir_all(&nested).unwrap();
        fs::create_dir(root.join(".git")).unwrap();

        let root_text = root.to_string_lossy().to_string();
        assert!(inspect_project_root(root_text).unwrap().has_vcs);

        let nested_text = nested.to_string_lossy().to_string();
        let before = inspect_project_root(nested_text.clone()).unwrap();
        assert!(!before.has_vcs);
        assert_eq!(before.vcs_root.as_deref(), Some(root.to_string_lossy().as_ref()));
        assert!(!before.has_deck);

        fs::create_dir(root.join(".deck")).unwrap();
        let after = inspect_project_root(root.to_string_lossy().to_string()).unwrap();
        assert!(after.has_deck);
        assert!(!inspect_project_root(nested_text).unwrap().has_deck);

        fs::remove_dir_all(root).unwrap();
    }

    #[test]
    fn template_tags_are_read_from_sidecar() {
        let root = std::env::temp_dir().join(format!("deck-tags-test-{}", Uuid::new_v4()));
        let template = root.join("templates").join("nodejs-deck");
        fs::create_dir_all(&template).unwrap();
        fs::write(
            template.join("deck-template.json"),
            r#"{"tags":["dev","template"]}"#,
        )
        .unwrap();

        assert_eq!(read_template_tags(&template), vec!["dev", "template"]);
        fs::remove_dir_all(root).unwrap();
    }

    #[test]
    fn git_status_lists_custom_config_changes() {
        let root = std::env::temp_dir().join(format!("deck-git-test-{}", Uuid::new_v4()));
        fs::create_dir_all(&root).unwrap();
        run_git(root.to_string_lossy().as_ref(), &["init", "-q"]).unwrap();

        let custom = root.join(".deck").join("custom").join("demo");
        fs::create_dir_all(&custom).unwrap();
        fs::write(custom.join(".env"), "PROJECT_NAME=demo").unwrap();

        let changes = git_custom_status(root.to_string_lossy().to_string(), "demo".into()).unwrap();
        assert!(changes.iter().any(|line| line.contains(".deck/custom/demo")));

        fs::remove_dir_all(root).unwrap();
    }

    #[test]
    fn config_path_rejects_traversal_and_disallowed_layers() {
        let root = std::env::temp_dir().join(format!("deck-desktop-test-{}", Uuid::new_v4()));
        let custom = root.join(".deck").join("custom").join("demo");
        fs::create_dir_all(&custom).unwrap();
        fs::write(custom.join(".env"), "PROJECT_NAME=demo").unwrap();
        let template = root.join(".deck").join("templates").join("demo");
        fs::create_dir_all(&template).unwrap();
        fs::write(template.join(".env"), "PROJECT_NAME=demo").unwrap();

        let root_text = root.to_string_lossy().to_string();
        assert!(resolve_config_path(&root_text, "custom", "demo", ".env").is_ok());
        assert!(resolve_config_path(&root_text, "custom", "demo", "../config.json").is_err());
        assert!(resolve_config_path(&root_text, "templates", "demo", ".env").is_ok());
        assert!(read_config_file(root_text.clone(), "images".into(), "demo".into(), ".env".into()).is_err());
        assert!(write_config_file(root_text.clone(), "images".into(), "demo".into(), ".env".into(), "x".into()).is_err());

        fs::remove_dir_all(root).unwrap();
    }

    #[test]
    fn parse_template_source_defaults_to_official_repository() {
        let root = std::env::temp_dir().join(format!("deck-source-test-{}", Uuid::new_v4()));
        fs::create_dir_all(root.join(".deck")).unwrap();

        let source = parse_template_source(&root);
        assert_eq!(source.repository, DEFAULT_REPOSITORY);
        assert_eq!(source.branch, "main");
        assert!(source.official);
        assert!(!source.configured);
        assert!(!source.custom);

        fs::remove_dir_all(root).unwrap();
    }

    #[test]
    fn parse_template_source_recognizes_custom_repository() {
        let root = std::env::temp_dir().join(format!("deck-source-test-{}", Uuid::new_v4()));
        fs::create_dir_all(root.join(".deck")).unwrap();
        fs::write(
            root.join(".deck").join("config.json"),
            r#"{"remoteTemplates":{"repository":"https://gitee.com/my-team/env-templates.git","branch":"prod","cacheTtl":"12h","autoUpdate":false},"registry":{"preferredMirror":"x"}}"#,
        )
        .unwrap();

        let source = parse_template_source(&root);
        assert_eq!(source.repository, "https://gitee.com/my-team/env-templates.git");
        assert_eq!(source.branch, "prod");
        assert_eq!(source.cache_ttl, "12h");
        assert!(!source.auto_update);
        assert!(source.custom);
        assert!(!source.official);
        assert!(source.configured);

        fs::remove_dir_all(root).unwrap();
    }

    #[test]
    fn save_template_source_preserves_other_config_fields() {
        let root = std::env::temp_dir().join(format!("deck-source-test-{}", Uuid::new_v4()));
        fs::create_dir_all(root.join(".deck")).unwrap();
        fs::write(
            root.join(".deck").join("config.json"),
            r#"{"remoteTemplates":{"repository":"old","branch":"main"},"registry":{"preferredMirror":"docker.m.daocloud.io"}}"#,
        )
        .unwrap();

        let root_text = root.to_string_lossy().to_string();
        let updated = save_template_source(
            root_text.clone(),
            "  https://gitee.com/my-team/env.git  ".into(),
            "release/1.0".into(),
        )
        .unwrap();
        assert_eq!(updated.repository, "https://gitee.com/my-team/env.git");
        assert_eq!(updated.branch, "release/1.0");
        assert!(updated.custom);

        let saved: serde_json::Value =
            serde_json::from_str(&fs::read_to_string(root.join(".deck").join("config.json")).unwrap()).unwrap();
        assert_eq!(saved["registry"]["preferredMirror"], "docker.m.daocloud.io");

        assert!(save_template_source(root_text, "not a url".into(), "main".into()).is_err());
        fs::remove_dir_all(root).unwrap();
    }

    #[test]
    fn repository_url_validation_accepts_git_transports_only() {
        assert!(is_valid_repository("https://gitee.com/a/b.git"));
        assert!(is_valid_repository("http://example.com/b.git"));
        assert!(is_valid_repository("git@gitee.com:a/b.git"));
        assert!(is_valid_repository("ssh://git@example.com/a/b.git"));
        assert!(!is_valid_repository("rm -rf /"));
        assert!(!is_valid_repository(""));
        assert!(!is_valid_repository("https://a/b\nmalicious"));
    }

    #[test]
    fn json_output_skips_cli_log_prefix() {
        let stdout = "2026-12-01 info: Deck.Console[0]\n      called\n{\n  \"success\": true\n}\n";
        let extracted = extract_json_output(stdout);
        assert!(extracted.starts_with('{'));
        assert!(serde_json::from_str::<serde_json::Value>(&extracted).is_ok());
    }

    #[test]
    fn json_output_handles_array_and_log_brackets() {
        let stdout = "info: X[12]\n[{\"id\":\"a\"}]\n";
        let extracted = extract_json_output(stdout);
        assert!(extracted.starts_with('['));
        assert!(serde_json::from_str::<serde_json::Value>(&extracted).is_ok());
    }

    #[test]
    fn find_deck_accepts_explicit_executable() {
        let path = std::env::temp_dir().join(format!("deck-test-{}.exe", Uuid::new_v4()));
        fs::write(&path, []).unwrap();
        let found = find_deck(Some(path.to_string_lossy().as_ref())).unwrap();
        assert_eq!(found, path);
        fs::remove_file(path).unwrap();
    }

    #[test]
    fn desktop_settings_persist_language_theme_and_update_preference() {
        let input = r#"{"cliPath":"/bin/deck","engine":"podman","projects":["/p"],"activeProject":"/p","lang":"zh-CN","theme":"light","autoDownload":true}"#;
        let settings: DesktopSettings = serde_json::from_str(input).unwrap();
        assert_eq!(settings.lang.as_deref(), Some("zh-CN"));
        assert_eq!(settings.theme.as_deref(), Some("light"));
        assert_eq!(settings.auto_download, Some(true));

        let saved = serde_json::to_string(&settings).unwrap();
        let value: serde_json::Value = serde_json::from_str(&saved).unwrap();
        assert_eq!(value["lang"], "zh-CN");
        assert_eq!(value["theme"], "light");
        assert_eq!(value["autoDownload"], true);
    }

    #[test]
    fn desktop_settings_accept_legacy_file_without_preferences() {
        let legacy = r#"{"cliPath":"/bin/deck","engine":"podman","projects":["/p"],"activeProject":"/p"}"#;
        let settings: DesktopSettings = serde_json::from_str(legacy).unwrap();
        assert!(settings.lang.is_none());
        assert!(settings.theme.is_none());
        assert!(settings.auto_download.is_none());
    }
}
