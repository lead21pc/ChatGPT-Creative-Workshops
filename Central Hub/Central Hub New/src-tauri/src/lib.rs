mod network;

use network::{Endpoint, NativeRequest, StreamEvent};
use serde::{Deserialize, Serialize};
use std::{collections::HashMap, path::{Component, Path, PathBuf}, sync::Mutex};
use tauri::{ipc::Channel, State};
use tokio_util::sync::CancellationToken;

#[derive(Clone, Deserialize)]
struct Config { endpoint: Endpoint }

struct NativeState {
    config: Config,
    source_root: PathBuf,
    requests: Mutex<HashMap<String, CancellationToken>>,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
struct PublicConfig {
    endpoint_id: String,
    configuration_id: String,
    api_key_ref: String,
    model: String,
    key_available: bool,
    streaming: bool,
    tool_calls: bool,
    structured_output: bool,
    continuation: bool,
}

fn project_root() -> PathBuf { Path::new(env!("CARGO_MANIFEST_DIR")).parent().unwrap().to_path_buf() }

fn load_config() -> Result<Config, String> {
    let local = project_root().join("config.local.json");
    let content = if local.exists() {
        std::fs::read_to_string(local).map_err(|_| "Không đọc được config.local.json")?
    } else { include_str!("../../config.example.json").to_owned() };
    let config: Config = serde_json::from_str(&content).map_err(|_| "Cấu hình endpoint không hợp lệ")?;
    config.endpoint.validate_base().map_err(|e| e.message)?;
    Ok(config)
}

#[tauri::command]
fn public_config(state: State<'_, NativeState>) -> PublicConfig {
    let e = &state.config.endpoint;
    PublicConfig {
        endpoint_id: e.id.clone(), configuration_id: e.configuration_id.clone(),
        api_key_ref: e.api_key_ref.clone(), model: e.model.clone(),
        key_available: std::env::var(&e.secret_env).is_ok_and(|s| !s.trim().is_empty()),
        streaming: e.streaming, tool_calls: e.tool_calls,
        structured_output: e.structured_output, continuation: e.continuation,
    }
}

fn allowed_source(root: &Path, relative: &str) -> Result<PathBuf, String> {
    let path = Path::new(relative);
    if path.is_absolute() || path.components().any(|c| !matches!(c, Component::Normal(_))) {
        return Err("SOURCE_PATH_DENIED".into());
    }
    if path.components().any(|c| matches!(c, Component::Normal(s) if ["Source_archive", "candidates", "Central Hub New"].iter().any(|n| s.to_string_lossy().eq_ignore_ascii_case(n)))) {
        return Err("SOURCE_PATH_DENIED".into());
    }
    if !matches!(path.extension().and_then(|x| x.to_str()), Some("md" | "yaml")) {
        return Err("SOURCE_PATH_DENIED".into());
    }
    let canonical_root = root.canonicalize().map_err(|_| "SOURCE_ROOT_UNAVAILABLE")?;
    let resolved = root.join(path).canonicalize().map_err(|_| "SOURCE_UNAVAILABLE")?;
    if !resolved.starts_with(canonical_root) || !resolved.is_file() {
        return Err("SOURCE_PATH_DENIED".into());
    }
    Ok(resolved)
}

#[tauri::command]
async fn read_source(relative_path: String, state: State<'_, NativeState>) -> Result<String, String> {
    let path = allowed_source(&state.source_root, &relative_path)?;
    std::fs::read_to_string(path).map_err(|_| "SOURCE_UNREADABLE".into())
}

#[tauri::command]
fn register_request(request_id: String, state: State<'_, NativeState>) -> Result<(), String> {
    if request_id.is_empty() || request_id.len() > 128 { return Err("INVALID_REQUEST_ID".into()); }
    let mut requests = state.requests.lock().map_err(|_| "REQUEST_STATE_UNAVAILABLE")?;
    if requests.contains_key(&request_id) { return Err("DUPLICATE_REQUEST_ID".into()); }
    requests.insert(request_id, CancellationToken::new());
    Ok(())
}

#[tauri::command]
fn cancel_request(request_id: String, state: State<'_, NativeState>) -> Result<(), String> {
    if let Some(token) = state.requests.lock().map_err(|_| "REQUEST_STATE_UNAVAILABLE")?.remove(&request_id) { token.cancel(); }
    Ok(())
}

#[tauri::command]
async fn stream_request(request: NativeRequest, on_event: Channel<StreamEvent>, state: State<'_, NativeState>) -> Result<(), String> {
    let token = state.requests.lock().map_err(|_| "REQUEST_STATE_UNAVAILABLE")?
        .get(&request.request_id).cloned().ok_or("REQUEST_NOT_REGISTERED")?;
    let result = match state.config.endpoint.validate_request(&request) {
        Err(e) => Err(e),
        Ok(_) => match std::env::var(&state.config.endpoint.secret_env) {
            Ok(secret) if !secret.trim().is_empty() => network::stream(&state.config.endpoint, &request, &secret, token, |e| {
                on_event.send(e).map_err(|_| network::NetworkError::new("CANCELLED", "Cửa sổ nhận kết quả đã đóng"))
            }).await,
            _ => Err(network::NetworkError::new("AUTH_FAILED", "Chưa có khóa API trong môi trường native")),
        }
    };
    if let Err(error) = result { let _ = on_event.send(StreamEvent::Error { code: error.code, message: error.message }); }
    let _ = on_event.send(StreamEvent::End);
    state.requests.lock().map_err(|_| "REQUEST_STATE_UNAVAILABLE")?.remove(&request.request_id);
    Ok(())
}

pub fn run() {
    let config = match load_config() {
        Ok(config) => config,
        Err(message) => { eprintln!("{message}"); return; }
    };
    let mut context = tauri::generate_context!();
    context.config_mut().app.app_directories_override = Some(
        tauri::utils::config::AppDirectoriesOverride::Root(project_root().join(".local/app-data"))
    );
    tauri::Builder::default()
        .manage(NativeState { config, source_root: project_root().parent().unwrap().to_path_buf(), requests: Mutex::new(HashMap::new()) })
        .invoke_handler(tauri::generate_handler![public_config, read_source, register_request, cancel_request, stream_request])
        .run(context)
        .expect("Không khởi động được Central Hub");
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn actual_sources_are_read_only_and_bounded() {
        let root = project_root().parent().unwrap().to_path_buf();
        assert!(allowed_source(&root, "README.md").is_ok());
        for path in ["../SYSTEM_CONTEXT.md", "Source_archive/anything.md", "Central Hub New/README.md", "C:/Windows/win.ini", "candidates/example.md"] {
            assert!(allowed_source(&root, path).is_err(), "{path}");
        }
    }
}
