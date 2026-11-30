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
use tauri::{Emitter, Manager};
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
struct ResourceInfo {
    name: String,
    path: String,
    kind: String,
    complete: bool,
    container_name: Option<String>,
}

#[derive(Debug, Serialize)]
#[serde(rename_all = "camelCase")]
struct ProjectSnapshot {
    root: String,
    config: Option<serde_json::Value>,
    templates: Vec<ResourceInfo>,
    custom: Vec<ResourceInfo>,
    images: Vec<ResourceInfo>,
}

#[derive(Debug, Serialize, Clone)]
#[serde(rename_all = "camelCase")]
struct OperationOutput {
    operation_id: String,
    line: String,
}

#[derive(Debug, Serialize, Clone)]
#[serde(rename_all = "camelCase")]
struct OperationExit {
    operation_id: String,
    code: i32,
}

#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
struct ImageMetadata {
    container_name: Option<String>,
}

pub fn run() {
    tauri::Builder::default()
        .plugin(tauri_plugin_dialog::init())
        .manage(AppState::default())
        .invoke_handler(tauri::generate_handler![
            deck_info,
            scan_project,
            run_deck,
            cancel_operation,
            terminal_open,
            terminal_write,
            terminal_resize,
            terminal_close
        ])
        .on_window_event(|window, event| {
            if matches!(event, tauri::WindowEvent::Destroyed) {
                let state = window.state::<AppState>();
                let mut terminals = state.terminals.lock();
                for (_, session) in terminals.drain() {
                    session.child.lock().kill().ok();
                }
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
        return Err(format!("Deck CLI 路径不存在: {}", candidate.display()));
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

    Err("未找到 Deck CLI。请将 deck 放入应用目录、PATH，或在设置中指定 DECK_CLI_PATH。".to_string())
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

    Ok(ProjectSnapshot {
        root,
        templates: scan_resources(&deck_dir.join("templates"), "template"),
        custom: scan_resources(&deck_dir.join("custom"), "custom"),
        images: scan_resources(&deck_dir.join("images"), "image"),
        config,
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
        let container_name = fs::read_to_string(path.join(".deck-metadata"))
            .ok()
            .and_then(|text| serde_json::from_str::<ImageMetadata>(&text).ok())
            .and_then(|metadata| metadata.container_name);
        resources.push(ResourceInfo {
            name: entry.file_name().to_string_lossy().to_string(),
            path: path.to_string_lossy().to_string(),
            kind: kind.to_string(),
            complete,
            container_name,
        });
    }
    resources.sort_by(|left, right| left.name.cmp(&right.name));
    resources
}

#[tauri::command]
fn run_deck(
    app: tauri::AppHandle,
    state: tauri::State<AppState>,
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

    let stdout_app = app.clone();
    let stdout_id = operation_id.clone();
    thread::spawn(move || stream_lines(stdout_app, stdout_id, BufReader::new(stdout), "deck://stdout"));
    let stderr_app = app.clone();
    let stderr_id = operation_id.clone();
    thread::spawn(move || stream_lines(stderr_app, stderr_id, BufReader::new(stderr), "deck://stderr"));

    let exit_app = app.clone();
    let exit_id = operation_id.clone();
    let exit_state = state.inner().clone();
    thread::spawn(move || {
        let code = child.wait().map(|status| status.code().unwrap_or(-1)).unwrap_or(-1);
        exit_state.operations.lock().remove(&exit_id);
        exit_app.emit("deck://exit", OperationExit { operation_id: exit_id, code }).ok();
    });

    Ok(operation_id)
}

fn stream_lines<R: BufRead>(app: tauri::AppHandle, operation_id: String, reader: R, event: &str) {
    for line in reader.lines().map_while(Result::ok) {
        let payload = OperationOutput {
            operation_id: operation_id.clone(),
            line,
        };
        if app.emit(event, payload).is_err() {
            break;
        }
    }
}

#[tauri::command]
fn cancel_operation(state: tauri::State<AppState>, operation_id: String) -> Result<(), String> {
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

#[tauri::command]
fn terminal_open(
    app: tauri::AppHandle,
    state: tauri::State<AppState>,
    cwd: String,
    shell: Option<String>,
    cols: u16,
    rows: u16,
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

    let output_app = app.clone();
    let output_id = id.clone();
    thread::spawn(move || stream_terminal(output_app, output_id, reader));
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

fn stream_terminal<R: Read>(app: tauri::AppHandle, id: String, mut reader: R) {
    let mut buffer = [0_u8; 8192];
    loop {
        let read = match reader.read(&mut buffer) {
            Ok(0) => break,
            Ok(read) => read,
            Err(_) => break,
        };
        let data = BASE64.encode(&buffer[..read]);
        if app.emit(format!("terminal://data/{id}").as_str(), data).is_err() {
            break;
        }
    }
    app.emit(format!("terminal://exit/{id}").as_str(), ()).ok();
}

#[tauri::command]
fn terminal_write(state: tauri::State<AppState>, id: String, data: String) -> Result<(), String> {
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
fn terminal_resize(
    state: tauri::State<AppState>,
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
fn terminal_close(state: tauri::State<AppState>, id: String) -> Result<(), String> {
    let session = state.terminals.lock().remove(&id).ok_or("终端会话不存在")?;
    session.child.lock().kill().map_err(|error| error.to_string())?;
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn scan_resources_reads_completeness_and_container_name() {
        let root = std::env::temp_dir().join(format!("deck-desktop-test-{}", Uuid::new_v4()));
        let resource = root.join("images").join("demo-dev");
        fs::create_dir_all(&resource).unwrap();
        fs::write(resource.join("Dockerfile"), "FROM alpine").unwrap();
        fs::write(resource.join("compose.yaml"), "services: {}").unwrap();
        fs::write(resource.join(".env"), "PROJECT_NAME=demo").unwrap();
        fs::write(resource.join(".deck-metadata"), r#"{"containerName":"demo"}"#).unwrap();

        let resources = scan_resources(&root.join("images"), "image");

        assert_eq!(resources.len(), 1);
        assert!(resources[0].complete);
        assert_eq!(resources[0].container_name.as_deref(), Some("demo"));
        fs::remove_dir_all(root).unwrap();
    }

    #[test]
    fn find_deck_accepts_explicit_executable() {
        let path = std::env::temp_dir().join(format!("deck-test-{}.exe", Uuid::new_v4()));
        fs::write(&path, []).unwrap();
        let found = find_deck(Some(path.to_string_lossy().as_ref())).unwrap();
        assert_eq!(found, path);
        fs::remove_file(path).unwrap();
    }
}
