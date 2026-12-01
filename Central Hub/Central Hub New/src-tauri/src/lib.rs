mod network;
mod credentials;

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
    credentials: credentials::Credentials,
}

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
struct PublicConfig {
    endpoint_id: String,
    configuration_id: String,
    api_key_ref: String,
    model: String,
    key_available: bool,
    credential_source: credentials::CredentialSource,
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
    } else { std::fs::read_to_string(project_root().join("config.example.json")).map_err(|_| "Không đọc được config.example.json")? };
    let config: Config = serde_json::from_str(&content).map_err(|_| "Cấu hình endpoint không hợp lệ")?;
    config.endpoint.validate_base().map_err(|e| e.message)?;
    Ok(config)
}

#[tauri::command]
fn public_config(state: State<'_, NativeState>) -> PublicConfig {
    public_config_for(&state.config.endpoint, &state.credentials)
}

fn public_config_for(e: &Endpoint, credentials: &credentials::Credentials) -> PublicConfig {
    let status = credentials.status(e, |name| std::env::var(name).ok());
    PublicConfig {
        endpoint_id: e.id.clone(), configuration_id: e.configuration_id.clone(),
        api_key_ref: e.api_key_ref.clone(), model: e.model.clone(),
        key_available: status.available, credential_source: status.source,
        streaming: e.streaming, tool_calls: e.tool_calls,
        structured_output: e.structured_output, continuation: e.continuation,
    }
}

#[tauri::command]
fn set_session_api_key(api_key_ref: String, secret: String, state: State<'_, NativeState>) -> Result<credentials::CredentialStatus, String> {
    state.credentials.set(&state.config.endpoint, &api_key_ref, secret)?;
    Ok(state.credentials.status(&state.config.endpoint, |name| std::env::var(name).ok()))
}

#[tauri::command]
fn clear_session_api_key(api_key_ref: String, state: State<'_, NativeState>) -> Result<credentials::CredentialStatus, String> {
    state.credentials.clear(&state.config.endpoint, &api_key_ref)?;
    Ok(state.credentials.status(&state.config.endpoint, |name| std::env::var(name).ok()))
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
    let result = network::stream_authenticated(&state.config.endpoint, &request, &state.credentials,
        |name| std::env::var(name).ok(), token, |e| {
            on_event.send(e).map_err(|_| network::NetworkError::new("CANCELLED", "Cửa sổ nhận kết quả đã đóng"))
        }).await;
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
        .manage(NativeState { config, source_root: project_root().parent().unwrap().to_path_buf(), requests: Mutex::new(HashMap::new()), credentials: credentials::Credentials::default() })
        .invoke_handler(tauri::generate_handler![public_config, set_session_api_key, clear_session_api_key, read_source, register_request, cancel_request, stream_request])
        .run(context)
        .expect("Không khởi động được Central Hub");
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn public_config_never_returns_session_key_or_secret_env() {
        let e: Endpoint = serde_json::from_value(serde_json::json!({"id":"test","configurationId":"test","baseUrl":"https://api.openai.com/v1/",
            "allowedOrigins":["https://api.openai.com"],"apiKeyRef":"key","secretEnv":"INVALID-NAME","model":"test-model",
            "streaming":true,"toolCalls":true,"structuredOutput":false,"continuation":true})).unwrap();
        let credentials = credentials::Credentials::default();
        credentials.set(&e, "key", "dummy-public-config-must-not-contain".into()).unwrap();
        let public = serde_json::to_value(public_config_for(&e, &credentials)).unwrap();
        assert_eq!(public["keyAvailable"], true); assert_eq!(public["credentialSource"], "session");
        assert!(!public.to_string().contains("dummy-public")); assert!(public.get("secretEnv").is_none());
    }
    #[test]
    fn actual_sources_are_read_only_and_bounded() {
        let root = project_root().parent().unwrap().to_path_buf();
        assert!(allowed_source(&root, "README.md").is_ok());
        for path in ["../SYSTEM_CONTEXT.md", "Source_archive/anything.md", "Central Hub New/README.md", "C:/Windows/win.ini", "candidates/example.md"] {
            assert!(allowed_source(&root, path).is_err(), "{path}");
        }
    }
}
