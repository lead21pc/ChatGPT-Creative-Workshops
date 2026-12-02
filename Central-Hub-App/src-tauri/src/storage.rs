use keyring::Entry;
use serde::{Deserialize, Serialize};
use serde_json::Value;
use sha2::{Digest, Sha256};
use std::fs;
use std::path::{Path, PathBuf};
use std::time::{SystemTime, UNIX_EPOCH};
use tauri::{AppHandle, Manager};
use zeroize::Zeroizing;

const KEYRING_SERVICE: &str = "com.centralhub.app";

fn app_data_path(app: &AppHandle) -> Result<PathBuf, String> {
    let dir = app
        .path()
        .app_data_dir()
        .map_err(|e| format!("Không xác định được thư mục dữ liệu ứng dụng: {e}"))?;
    fs::create_dir_all(&dir)
        .map_err(|e| format!("Không thể tạo thư mục dữ liệu ứng dụng: {e}"))?;
    Ok(dir)
}

fn atomic_write(path: &Path, content: &str) -> Result<(), String> {
    if let Some(parent) = path.parent() {
        fs::create_dir_all(parent)
            .map_err(|e| format!("Không thể tạo thư mục lưu trữ: {e}"))?;
    }
    let tmp = path.with_extension("json.tmp");
    fs::write(&tmp, content.as_bytes())
        .map_err(|e| format!("Lỗi ghi tệp tạm: {e}"))?;
    fs::rename(&tmp, path).map_err(|e| {
        let _ = fs::remove_file(&tmp);
        format!("Lỗi lưu tệp nguyên tử: {e}")
    })?;
    Ok(())
}

pub fn validate_no_plaintext_keys(json_text: &str) -> Result<(), String> {
    let val: Value = serde_json::from_str(json_text)
        .map_err(|e| format!("JSON cấu hình không hợp lệ: {e}"))?;
    fn walk(v: &Value) -> Result<(), String> {
        match v {
            Value::Object(map) => {
                for (k, child) in map {
                    let lower = k.to_ascii_lowercase();
                    if lower == "apikey"
                        || lower == "api_key"
                        || lower == "openai_api_key"
                        || lower == "brave_api_key"
                    {
                        return Err(
                            "Từ chối lưu API key trần trong settings.json; hãy lưu qua Windows Credential Manager."
                                .to_string(),
                        );
                    }
                    walk(child)?;
                }
            }
            Value::Array(arr) => {
                for item in arr {
                    walk(item)?;
                }
            }
            _ => {}
        }
        Ok(())
    }
    walk(&val)
}

fn validate_secret_ref(secret_ref: &str) -> Result<&str, String> {
    let trimmed = secret_ref.trim();
    if trimmed.is_empty() || trimmed.len() > 128 {
        return Err("Tên tham chiếu bí mật không hợp lệ.".to_string());
    }
    if !trimmed
        .chars()
        .all(|c| c.is_ascii_alphanumeric() || matches!(c, ':' | '-' | '_' | '.'))
    {
        return Err("Tên tham chiếu bí mật chứa ký tự không được phép.".to_string());
    }
    Ok(trimmed)
}

pub fn resolve_secret_internal(secret_ref: &str) -> Result<Option<Zeroizing<String>>, String> {
    let trimmed = secret_ref.trim();
    if trimmed.is_empty() {
        return Ok(None);
    }
    let clean_ref = validate_secret_ref(trimmed)?;
    let entry = Entry::new(KEYRING_SERVICE, clean_ref)
        .map_err(|_| "Lỗi khởi tạo Windows Credential Manager.".to_string())?;
    match entry.get_password() {
        Ok(val) => {
            let z = Zeroizing::new(val);
            if z.trim().is_empty() {
                Ok(None)
            } else {
                Ok(Some(z))
            }
        }
        Err(keyring::Error::NoEntry) => Ok(None),
        Err(_) => Err("Lỗi đọc khóa từ Windows Credential Manager.".to_string()),
    }
}

#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
struct StoredProfileBinding {
    id: String,
    kind: String,
    base_url: String,
    secret_ref: String,
}

#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
struct StoredSettingsBinding {
    #[serde(default)]
    profiles: Vec<StoredProfileBinding>,
}

fn urls_share_bound_prefix(base: &reqwest::Url, target: &reqwest::Url) -> bool {
    if !base.scheme().eq_ignore_ascii_case(target.scheme()) {
        return false;
    }
    let base_host = match base.host_str() {
        Some(h) => h.to_ascii_lowercase(),
        None => return false,
    };
    let target_host = match target.host_str() {
        Some(h) => h.to_ascii_lowercase(),
        None => return false,
    };
    if base_host != target_host {
        return false;
    }
    if base.port_or_known_default() != target.port_or_known_default() {
        return false;
    }
    let base_path = base.path().trim_end_matches('/');
    let target_path = target.path().trim_end_matches('/');
    if base_path.is_empty() {
        return true;
    }
    target_path == base_path || target_path.starts_with(&format!("{base_path}/"))
}

pub fn verify_profile_endpoint_binding_from_json(
    settings_json: &str,
    profile_id: Option<&str>,
    secret_ref: &str,
    target_url: &reqwest::Url,
) -> Result<(), String> {
    let clean_ref = validate_secret_ref(secret_ref)?;
    let parsed: StoredSettingsBinding = serde_json::from_str(settings_json)
        .map_err(|_| "Không đọc được ràng buộc profile từ settings.json.".to_string())?;

    let matched = parsed.profiles.iter().find(|p| {
        p.kind == "openai-compatible"
            && p.secret_ref.trim() == clean_ref
            && match profile_id {
                Some(pid) if !pid.trim().is_empty() => p.id.trim() == pid.trim(),
                _ => true,
            }
    });

    let profile = matched.ok_or_else(|| {
        "Từ chối gửi credential: không tìm thấy profile đã lưu khớp cặp (profileId, secretRef)."
            .to_string()
    })?;

    let base_url = reqwest::Url::parse(profile.base_url.trim())
        .map_err(|_| "Endpoint gốc của profile đã lưu không hợp lệ.".to_string())?;

    if !urls_share_bound_prefix(&base_url, target_url) {
        return Err(
            "Từ chối gửi credential: URL đích nằm ngoài origin/prefix endpoint đã binding cho profile."
                .to_string(),
        );
    }

    Ok(())
}

pub fn verify_profile_endpoint_binding(
    app: &AppHandle,
    profile_id: Option<&str>,
    secret_ref: &str,
    target_url: &reqwest::Url,
) -> Result<(), String> {
    let path = app_data_path(app)?.join("settings.json");
    if !path.is_file() {
        return Err(
            "Từ chối gửi credential: chưa có settings.json để xác minh ràng buộc endpoint."
                .to_string(),
        );
    }
    let content = fs::read_to_string(&path)
        .map_err(|_| "Không đọc được settings.json để xác minh ràng buộc endpoint.".to_string())?;
    verify_profile_endpoint_binding_from_json(&content, profile_id, secret_ref, target_url)
}

#[tauri::command]
pub fn get_app_data_dir(app: AppHandle) -> Result<String, String> {
    let dir = app_data_path(&app)?;
    Ok(dir.to_string_lossy().to_string())
}

#[tauri::command]
pub fn load_settings(app: AppHandle) -> Result<Option<String>, String> {
    let path = app_data_path(&app)?.join("settings.json");
    if !path.is_file() {
        return Ok(None);
    }
    let content =
        fs::read_to_string(&path).map_err(|e| format!("Lỗi đọc settings.json: {e}"))?;
    Ok(Some(content))
}

#[tauri::command]
pub fn save_settings(app: AppHandle, settings_json: String) -> Result<(), String> {
    validate_no_plaintext_keys(&settings_json)?;
    let path = app_data_path(&app)?.join("settings.json");
    atomic_write(&path, &settings_json)
}

#[tauri::command]
pub fn load_sessions(app: AppHandle) -> Result<Option<String>, String> {
    let path = app_data_path(&app)?.join("sessions.json");
    if !path.is_file() {
        return Ok(None);
    }
    let content =
        fs::read_to_string(&path).map_err(|e| format!("Lỗi đọc sessions.json: {e}"))?;
    Ok(Some(content))
}

#[tauri::command]
pub fn save_sessions(app: AppHandle, sessions_json: String) -> Result<(), String> {
    let _: Value = serde_json::from_str(&sessions_json)
        .map_err(|e| format!("JSON lịch sử không hợp lệ: {e}"))?;
    let path = app_data_path(&app)?.join("sessions.json");
    atomic_write(&path, &sessions_json)
}

#[tauri::command]
pub fn set_secret(secret_ref: String, secret_value: String) -> Result<(), String> {
    let clean_ref = validate_secret_ref(&secret_ref)?;
    let entry = Entry::new(KEYRING_SERVICE, clean_ref)
        .map_err(|_| "Lỗi khởi tạo Windows Credential Manager.".to_string())?;
    let z_val = Zeroizing::new(secret_value);
    if z_val.trim().is_empty() {
        return match entry.delete_credential() {
            Ok(()) | Err(keyring::Error::NoEntry) => Ok(()),
            Err(_) => Err("Lỗi xóa khóa khỏi Windows Credential Manager.".to_string()),
        };
    }
    entry
        .set_password(z_val.trim())
        .map_err(|_| "Lỗi lưu khóa vào Windows Credential Manager.".to_string())
}

#[tauri::command]
pub fn has_secret(secret_ref: String) -> Result<bool, String> {
    Ok(resolve_secret_internal(&secret_ref)?.is_some())
}

#[tauri::command]
pub fn delete_secret(secret_ref: String) -> Result<(), String> {
    let clean_ref = validate_secret_ref(&secret_ref)?;
    let entry = Entry::new(KEYRING_SERVICE, clean_ref)
        .map_err(|_| "Lỗi khởi tạo Windows Credential Manager.".to_string())?;
    match entry.delete_credential() {
        Ok(()) | Err(keyring::Error::NoEntry) => Ok(()),
        Err(_) => Err("Lỗi xóa khóa khỏi Windows Credential Manager.".to_string()),
    }
}

#[derive(Debug, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
struct CacheEnvelope {
    created_at_secs: u64,
    data: String,
}

#[derive(Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct AisCacheReadResult {
    pub status: String,
    pub data: Option<String>,
    pub created_at_secs: Option<u64>,
}

fn now_epoch_secs() -> u64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_secs())
        .unwrap_or(0)
}

fn cache_file_path(cache_dir: &Path, namespace: &str, key: &str) -> Result<PathBuf, String> {
    let ns = namespace.trim();
    if ns.is_empty() || !ns.chars().all(|c| c.is_ascii_alphanumeric() || c == '_' || c == '-') {
        return Err("Namespace cache không hợp lệ.".to_string());
    }
    let mut hasher = Sha256::new();
    hasher.update(key.as_bytes());
    let digest = format!("{:x}", hasher.finalize());
    Ok(cache_dir.join(ns).join(format!("{digest}.json")))
}

pub fn read_ais_cache_inner(
    cache_dir: &Path,
    namespace: &str,
    key: &str,
    ttl_secs: u64,
) -> Result<AisCacheReadResult, String> {
    let path = cache_file_path(cache_dir, namespace, key)?;
    if !path.is_file() {
        return Ok(AisCacheReadResult {
            status: "miss".to_string(),
            data: None,
            created_at_secs: None,
        });
    }
    let raw = match fs::read_to_string(&path) {
        Ok(s) => s,
        Err(_) => {
            return Ok(AisCacheReadResult {
                status: "corrupt".to_string(),
                data: None,
                created_at_secs: None,
            })
        }
    };
    let env: CacheEnvelope = match serde_json::from_str(&raw) {
        Ok(v) => v,
        Err(_) => {
            return Ok(AisCacheReadResult {
                status: "corrupt".to_string(),
                data: None,
                created_at_secs: None,
            })
        }
    };
    let age = now_epoch_secs().saturating_sub(env.created_at_secs);
    if age > ttl_secs {
        return Ok(AisCacheReadResult {
            status: "expired".to_string(),
            data: None,
            created_at_secs: Some(env.created_at_secs),
        });
    }
    Ok(AisCacheReadResult {
        status: "hit".to_string(),
        data: Some(env.data),
        created_at_secs: Some(env.created_at_secs),
    })
}

pub fn write_ais_cache_inner(
    cache_dir: &Path,
    namespace: &str,
    key: &str,
    data: &str,
) -> Result<(), String> {
    let path = cache_file_path(cache_dir, namespace, key)?;
    let env = CacheEnvelope {
        created_at_secs: now_epoch_secs(),
        data: data.to_string(),
    };
    let json_text =
        serde_json::to_string(&env).map_err(|e| format!("Lỗi tuần tự hóa cache AIS: {e}"))?;
    atomic_write(&path, &json_text)
}

#[tauri::command]
pub fn read_ais_cache(
    app: AppHandle,
    namespace: String,
    key: String,
    ttl_secs: u64,
) -> Result<AisCacheReadResult, String> {
    let dir = app_data_path(&app)?.join("ais_cache");
    read_ais_cache_inner(&dir, &namespace, &key, ttl_secs)
}

#[tauri::command]
pub fn write_ais_cache(
    app: AppHandle,
    namespace: String,
    key: String,
    data: String,
) -> Result<(), String> {
    let dir = app_data_path(&app)?.join("ais_cache");
    write_ais_cache_inner(&dir, &namespace, &key, &data)
}

#[tauri::command]
pub fn clear_ais_cache(app: AppHandle) -> Result<(), String> {
    let dir = app_data_path(&app)?.join("ais_cache");
    if dir.exists() {
        fs::remove_dir_all(&dir).map_err(|e| format!("Lỗi xóa cache AIS: {e}"))?;
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn rejects_plaintext_api_keys_in_settings() {
        let bad = r#"{"profiles":[{"id":"a","apiKey":"sk-test"}]}"#;
        assert!(validate_no_plaintext_keys(bad).is_err());

        let good = r#"{"profiles":[{"id":"a","secretRef":"profile:a"}]}"#;
        assert!(validate_no_plaintext_keys(good).is_ok());
    }

    #[test]
    fn enforces_endpoint_to_secret_ref_binding() {
        let settings = r#"{
            "profiles": [
                {
                    "id": "openai-default",
                    "kind": "openai-compatible",
                    "baseUrl": "https://api.openai.com/v1",
                    "secretRef": "profile:openai-default"
                }
            ]
        }"#;

        let ok_url = reqwest::Url::parse("https://api.openai.com/v1/chat/completions").unwrap();
        assert!(verify_profile_endpoint_binding_from_json(
            settings,
            Some("openai-default"),
            "profile:openai-default",
            &ok_url
        )
        .is_ok());

        let evil_host = reqwest::Url::parse("https://evil.example/v1/chat/completions").unwrap();
        assert!(verify_profile_endpoint_binding_from_json(
            settings,
            Some("openai-default"),
            "profile:openai-default",
            &evil_host
        )
        .is_err());

        let wrong_path = reqwest::Url::parse("https://api.openai.com/other/chat").unwrap();
        assert!(verify_profile_endpoint_binding_from_json(
            settings,
            Some("openai-default"),
            "profile:openai-default",
            &wrong_path
        )
        .is_err());

        let wrong_profile = reqwest::Url::parse("https://api.openai.com/v1/models").unwrap();
        assert!(verify_profile_endpoint_binding_from_json(
            settings,
            Some("other-profile"),
            "profile:openai-default",
            &wrong_profile
        )
        .is_err());
    }

    #[test]
    fn ais_cache_roundtrip_and_corrupt_recovery() {
        let dir = std::env::temp_dir().join(format!(
            "central_hub_cache_test_{}_{}",
            std::process::id(),
            now_epoch_secs()
        ));
        write_ais_cache_inner(&dir, "search", "q1", r#"{"ok":true}"#).unwrap();
        let hit = read_ais_cache_inner(&dir, "search", "q1", 3600).unwrap();
        assert_eq!(hit.status, "hit");
        assert_eq!(hit.data.as_deref(), Some(r#"{"ok":true}"#));

        let path = cache_file_path(&dir, "search", "q1").unwrap();
        fs::write(&path, "{broken json").unwrap();
        let corrupt = read_ais_cache_inner(&dir, "search", "q1", 3600).unwrap();
        assert_eq!(corrupt.status, "corrupt");
        assert!(corrupt.data.is_none());

        let _ = fs::remove_dir_all(&dir);
    }
}
