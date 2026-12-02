use std::fs;
use std::path::{Component, Path, PathBuf};

fn is_forbidden_hub_segment(segment: &str) -> bool {
    let lower = segment.to_ascii_lowercase();
    matches!(lower.as_str(), "source_archive" | "candidates" | ".git")
}

fn is_allowed_hub_extension(path: &Path) -> bool {
    match path.extension().and_then(|e| e.to_str()) {
        Some(ext) => matches!(ext.to_ascii_lowercase().as_str(), "md" | "yaml" | "yml"),
        None => false,
    }
}

fn validate_relative_path(rel_path: &str) -> Result<PathBuf, String> {
    if rel_path.trim().is_empty() || rel_path.contains('\0') {
        return Err("Đường dẫn tệp không hợp lệ.".to_string());
    }
    let normalized = rel_path.replace('\\', "/");
    let path = Path::new(&normalized);
    if path.is_absolute() {
        return Err("Không cho phép đường dẫn tuyệt đối khi đọc tệp Central Hub.".to_string());
    }
    let mut clean = PathBuf::new();
    for comp in path.components() {
        match comp {
            Component::Normal(part) => {
                let s = part.to_string_lossy();
                if is_forbidden_hub_segment(&s) {
                    return Err(format!(
                        "Từ chối đọc nguồn trong thư mục bị cấm '{s}'."
                    ));
                }
                clean.push(part);
            }
            Component::CurDir => {}
            Component::ParentDir | Component::RootDir | Component::Prefix(_) => {
                return Err("Phát hiện đường dẫn vượt ra ngoài thư mục Central Hub.".to_string());
            }
        }
    }
    if clean.as_os_str().is_empty() {
        return Err("Đường dẫn tương đối rỗng.".to_string());
    }
    if !is_allowed_hub_extension(&clean) {
        return Err("Chỉ cho phép đọc tệp quy tắc .md, .yaml hoặc .yml trong Central Hub.".to_string());
    }
    Ok(clean)
}

pub fn read_hub_file_inner(hub_dir: &str, rel_path: &str) -> Result<String, String> {
    if hub_dir.trim().is_empty() || hub_dir.contains('\0') {
        return Err("Chưa cấu hình đường dẫn thư mục Central Hub.".to_string());
    }
    let root = fs::canonicalize(hub_dir)
        .map_err(|e| format!("Không thể mở thư mục Central Hub: {e}"))?;
    if !root.is_dir() {
        return Err("Đường dẫn Central Hub không phải là thư mục.".to_string());
    }

    let safe_rel = validate_relative_path(rel_path)?;
    let joined = root.join(&safe_rel);
    let canonical_target = fs::canonicalize(&joined)
        .map_err(|e| format!("Không tìm thấy tệp '{rel_path}': {e}"))?;

    if !canonical_target.starts_with(&root) {
        return Err("Tệp nằm ngoài thư mục Central Hub được phép.".to_string());
    }
    if !canonical_target.is_file() {
        return Err(format!("'{rel_path}' không phải là tệp thông thường."));
    }
    if !is_allowed_hub_extension(&canonical_target) {
        return Err("Chỉ cho phép đọc tệp quy tắc .md, .yaml hoặc .yml trong Central Hub.".to_string());
    }

    let bytes = fs::read(&canonical_target)
        .map_err(|e| format!("Lỗi đọc tệp '{rel_path}': {e}"))?;
    let content = String::from_utf8(bytes)
        .map_err(|_| format!("Tệp '{rel_path}' không phải UTF-8 hợp lệ."))?;
    if content.trim().is_empty() || content.contains('\0') {
        return Err(format!("Tệp '{rel_path}' rỗng hoặc chứa ký tự NUL."));
    }
    Ok(content)
}

#[tauri::command]
pub fn read_hub_file(hub_dir: String, rel_path: String) -> Result<String, String> {
    read_hub_file_inner(&hub_dir, &rel_path)
}

#[tauri::command]
pub fn detect_monorepo_hub_dir() -> Option<String> {
    let mut bases: Vec<PathBuf> = Vec::new();
    if let Ok(cwd) = std::env::current_dir() {
        bases.push(cwd);
    }
    if let Ok(exe) = std::env::current_exe() {
        if let Some(parent) = exe.parent() {
            bases.push(parent.to_path_buf());
        }
    }

    let candidates = [
        "Central Hub",
        "../Central Hub",
        "../../Central Hub",
        "../../../Central Hub",
    ];
    for base in bases {
        for cand in candidates {
            let p = base.join(cand);
            if p.join("HUB_PACKAGE_CATALOG_v2.2.yaml").is_file() {
                if let Ok(canon) = fs::canonicalize(&p) {
                    let s = canon.to_string_lossy().to_string();
                    return Some(s.strip_prefix(r"\\?\").unwrap_or(&s).to_string());
                }
            }
        }
    }
    None
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::time::{SystemTime, UNIX_EPOCH};

    fn make_temp_dir(label: &str) -> PathBuf {
        let nanos = SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .unwrap()
            .as_nanos();
        let dir = std::env::temp_dir().join(format!("central_hub_test_{label}_{nanos}"));
        fs::create_dir_all(&dir).unwrap();
        dir
    }

    #[test]
    fn reads_valid_nested_file() {
        let dir = make_temp_dir("valid");
        let sub = dir.join("library_modules").join("Technical");
        fs::create_dir_all(&sub).unwrap();
        fs::write(sub.join("test.md"), "Hello Hub").unwrap();

        let content =
            read_hub_file_inner(dir.to_str().unwrap(), "library_modules/Technical/test.md")
                .unwrap();
        assert_eq!(content, "Hello Hub");
        let _ = fs::remove_dir_all(&dir);
    }

    #[test]
    fn blocks_parent_traversal_and_absolute_paths() {
        let dir = make_temp_dir("escape");
        let err1 = read_hub_file_inner(dir.to_str().unwrap(), "../outside.md").unwrap_err();
        assert!(err1.contains("vượt ra ngoài"));

        let err2 = read_hub_file_inner(dir.to_str().unwrap(), "C:/Windows/win.md").unwrap_err();
        assert!(err2.contains("tuyệt đối"));
        let _ = fs::remove_dir_all(&dir);
    }

    #[test]
    fn blocks_archive_candidates_and_non_control_extensions() {
        let dir = make_temp_dir("forbidden");
        let arch = dir.join("Source_archive");
        let cands = dir.join("candidates");
        fs::create_dir_all(&arch).unwrap();
        fs::create_dir_all(&cands).unwrap();
        fs::write(arch.join("old.md"), "archived").unwrap();
        fs::write(cands.join("draft.md"), "draft").unwrap();
        fs::write(dir.join("secrets.json"), "{}").unwrap();

        let e_arch = read_hub_file_inner(dir.to_str().unwrap(), "Source_archive/old.md").unwrap_err();
        assert!(e_arch.contains("bị cấm"));

        let e_cand = read_hub_file_inner(dir.to_str().unwrap(), "candidates/draft.md").unwrap_err();
        assert!(e_cand.contains("bị cấm"));

        let e_ext = read_hub_file_inner(dir.to_str().unwrap(), "secrets.json").unwrap_err();
        assert!(e_ext.contains(".md, .yaml"));

        let _ = fs::remove_dir_all(&dir);
    }
}
