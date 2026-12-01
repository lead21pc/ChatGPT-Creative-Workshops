use crate::storage::resolve_secret_internal;
use futures_util::StreamExt;
use reqwest::header::{
    HeaderMap, HeaderName, HeaderValue, ACCEPT, AUTHORIZATION, CONTENT_TYPE, USER_AGENT,
};
use serde::{Deserialize, Serialize};
use std::collections::HashMap;
use std::net::IpAddr;
use std::time::Duration;
use tauri::{AppHandle, Emitter};

const MAX_SAFE_FETCH_BYTES: usize = 2 * 1024 * 1024; // 2 MB cap
const MAX_SAFE_REDIRECTS: usize = 5;

#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct HttpRequestPayload {
    pub url: String,
    pub method: String,
    pub secret_ref: Option<String>,
    pub headers: Option<HashMap<String, String>>,
    pub body: Option<String>,
    pub timeout_secs: Option<u64>,
}

#[derive(Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct HttpJsonResponse {
    pub status: u16,
    pub body: String,
}

#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
struct StreamLineEvent {
    stream_id: String,
    line: String,
}

fn validate_endpoint_url(url: &str) -> Result<reqwest::Url, String> {
    let parsed = reqwest::Url::parse(url)
        .map_err(|e| format!("URL endpoint không hợp lệ: {e}"))?;
    match parsed.scheme() {
        "http" | "https" => Ok(parsed),
        _ => Err("Chỉ hỗ trợ giao thức http hoặc https.".to_string()),
    }
}

fn build_headers(payload: &HttpRequestPayload) -> Result<HeaderMap, String> {
    let mut header_map = HeaderMap::new();
    header_map.insert(CONTENT_TYPE, HeaderValue::from_static("application/json"));

    if let Some(extra) = &payload.headers {
        for (k, v) in extra {
            let name = HeaderName::from_bytes(k.as_bytes())
                .map_err(|e| format!("Header '{k}' không hợp lệ: {e}"))?;
            let val = HeaderValue::from_str(v)
                .map_err(|e| format!("Giá trị header '{k}' không hợp lệ: {e}"))?;
            header_map.insert(name, val);
        }
    }

    if let Some(secret_ref) = &payload.secret_ref {
        if let Some(secret) = resolve_secret_internal(secret_ref)? {
            let auth_val = HeaderValue::from_str(&format!("Bearer {secret}"))
                .map_err(|_| "API key chứa ký tự không hợp lệ cho HTTP header.".to_string())?;
            header_map.insert(AUTHORIZATION, auth_val);
        }
    }

    Ok(header_map)
}

#[tauri::command]
pub async fn http_json_request(payload: HttpRequestPayload) -> Result<HttpJsonResponse, String> {
    let url = validate_endpoint_url(&payload.url)?;
    let headers = build_headers(&payload)?;
    let timeout = Duration::from_secs(payload.timeout_secs.unwrap_or(90).clamp(5, 300));

    let client = reqwest::Client::builder()
        .timeout(timeout)
        .build()
        .map_err(|e| format!("Lỗi khởi tạo HTTP client: {e}"))?;

    let method = reqwest::Method::from_bytes(payload.method.to_ascii_uppercase().as_bytes())
        .map_err(|_| "Phương thức HTTP không hợp lệ.".to_string())?;

    let mut req = client.request(method, url).headers(headers);
    if let Some(body) = payload.body {
        req = req.body(body);
    }

    let resp = req
        .send()
        .await
        .map_err(|e| format!("Lỗi kết nối tới endpoint: {e}"))?;
    let status = resp.status().as_u16();
    let body = resp
        .text()
        .await
        .map_err(|e| format!("Lỗi đọc phản hồi từ endpoint: {e}"))?;

    Ok(HttpJsonResponse { status, body })
}

#[tauri::command]
pub async fn http_stream_request(
    app: AppHandle,
    stream_id: String,
    payload: HttpRequestPayload,
) -> Result<HttpJsonResponse, String> {
    let url = validate_endpoint_url(&payload.url)?;
    let headers = build_headers(&payload)?;
    let timeout = Duration::from_secs(payload.timeout_secs.unwrap_or(180).clamp(10, 600));

    let client = reqwest::Client::builder()
        .connect_timeout(Duration::from_secs(20))
        .timeout(timeout)
        .build()
        .map_err(|e| format!("Lỗi khởi tạo HTTP stream client: {e}"))?;

    let method = reqwest::Method::from_bytes(payload.method.to_ascii_uppercase().as_bytes())
        .map_err(|_| "Phương thức HTTP không hợp lệ.".to_string())?;

    let mut req = client.request(method, url).headers(headers);
    if let Some(body) = payload.body {
        req = req.body(body);
    }

    let resp = req
        .send()
        .await
        .map_err(|e| format!("Lỗi kết nối stream tới endpoint: {e}"))?;
    let status = resp.status().as_u16();

    if status >= 400 {
        let err_body = resp.text().await.unwrap_or_default();
        return Ok(HttpJsonResponse {
            status,
            body: err_body,
        });
    }

    let mut stream = resp.bytes_stream();
    let mut buffer = String::new();

    while let Some(chunk_res) = stream.next().await {
        let chunk = chunk_res.map_err(|e| format!("Lỗi khi nhận dữ liệu stream: {e}"))?;
        let text = String::from_utf8_lossy(&chunk);
        buffer.push_str(&text);

        while let Some(idx) = buffer.find('\n') {
            let line = buffer[..idx].trim_end_matches('\r').to_string();
            buffer.drain(..=idx);
            let _ = app.emit(
                "http-stream-line",
                StreamLineEvent {
                    stream_id: stream_id.clone(),
                    line,
                },
            );
        }
    }

    if !buffer.trim().is_empty() {
        let _ = app.emit(
            "http-stream-line",
            StreamLineEvent {
                stream_id,
                line: buffer.trim_end_matches('\r').to_string(),
            },
        );
    }

    Ok(HttpJsonResponse {
        status,
        body: String::new(),
    })
}

pub fn is_blocked_ip(ip: IpAddr) -> bool {
    match ip {
        IpAddr::V4(v4) => {
            let oct = v4.octets();
            v4.is_loopback()
                || v4.is_private()
                || v4.is_link_local()
                || v4.is_broadcast()
                || v4.is_documentation()
                || v4.is_unspecified()
                || v4.is_multicast()
                // CGNAT 100.64.0.0/10
                || (oct[0] == 100 && (oct[1] & 0b1100_0000) == 64)
                // 0.0.0.0/8
                || oct[0] == 0
        }
        IpAddr::V6(v6) => {
            let seg = v6.segments();
            v6.is_loopback()
                || v6.is_unspecified()
                || v6.is_multicast()
                // Unique local fc00::/7
                || (seg[0] & 0xfe00) == 0xfc00
                // Link-local fe80::/10
                || (seg[0] & 0xffc0) == 0xfe80
                // IPv4-mapped ::ffff:0:0/96 -> check mapped IPv4
                || v6.to_ipv4_mapped().map(|v4| is_blocked_ip(IpAddr::V4(v4))).unwrap_or(false)
        }
    }
}

async fn validate_public_url(url: &reqwest::Url) -> Result<(), String> {
    match url.scheme() {
        "http" | "https" => {}
        _ => return Err("Chỉ cho phép URL http/https.".to_string()),
    }
    let host = url
        .host_str()
        .ok_or_else(|| "URL thiếu tên miền.".to_string())?;
    let lower = host.to_ascii_lowercase();
    if lower == "localhost" || lower.ends_with(".localhost") || lower.ends_with(".local") {
        return Err("Chặn truy cập địa chỉ nội bộ (SSRF guard).".to_string());
    }
    if let Ok(ip) = host.parse::<IpAddr>() {
        if is_blocked_ip(ip) {
            return Err("Chặn truy cập địa chỉ IP nội bộ/private (SSRF guard).".to_string());
        }
        return Ok(());
    }

    let port = url.port_or_known_default().unwrap_or(443);
    let addrs = tokio::net::lookup_host((host, port))
        .await
        .map_err(|e| format!("Không phân giải được DNS cho '{host}': {e}"))?;
    let mut resolved_any = false;
    for addr in addrs {
        resolved_any = true;
        if is_blocked_ip(addr.ip()) {
            return Err(format!(
                "Chặn '{host}' vì phân giải sang IP nội bộ/private (SSRF guard)."
            ));
        }
    }
    if !resolved_any {
        return Err(format!("Không tìm thấy bản ghi DNS cho '{host}'."));
    }
    Ok(())
}

#[derive(Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct SafeFetchResult {
    pub final_url: String,
    pub status: u16,
    pub content_type: String,
    pub body: String,
    pub truncated: bool,
}

#[tauri::command]
pub async fn safe_fetch_web_page(
    url: String,
    timeout_secs: Option<u64>,
) -> Result<SafeFetchResult, String> {
    let mut current = reqwest::Url::parse(url.trim())
        .map_err(|e| format!("URL không hợp lệ: {e}"))?;
    let timeout = Duration::from_secs(timeout_secs.unwrap_or(12).clamp(3, 30));

    let client = reqwest::Client::builder()
        .redirect(reqwest::redirect::Policy::none())
        .connect_timeout(Duration::from_secs(8))
        .timeout(timeout)
        .build()
        .map_err(|e| format!("Lỗi khởi tạo trình tải trang: {e}"))?;

    for _hop in 0..=MAX_SAFE_REDIRECTS {
        validate_public_url(&current).await?;

        let resp = client
            .get(current.clone())
            .header(
                USER_AGENT,
                HeaderValue::from_static("CentralHubAIS/2.0 (Personal Research Client)"),
            )
            .header(
                ACCEPT,
                HeaderValue::from_static("text/html,application/xhtml+xml,text/plain;q=0.9,*/*;q=0.1"),
            )
            .send()
            .await
            .map_err(|e| format!("Lỗi tải trang '{}': {e}", current))?;

        let status = resp.status();
        if status.is_redirection() {
            let loc = resp
                .headers()
                .get(reqwest::header::LOCATION)
                .and_then(|v| v.to_str().ok())
                .ok_or_else(|| "Trang chuyển hướng thiếu header Location.".to_string())?;
            current = current
                .join(loc)
                .map_err(|e| format!("URL chuyển hướng không hợp lệ: {e}"))?;
            continue;
        }

        let status_code = status.as_u16();
        let content_type = resp
            .headers()
            .get(CONTENT_TYPE)
            .and_then(|v| v.to_str().ok())
            .unwrap_or("")
            .to_string();

        if status_code >= 400 {
            return Err(format!("HTTP {status_code} khi tải '{}'", current));
        }

        let ct_lower = content_type.to_ascii_lowercase();
        let allowed_ct = ct_lower.is_empty()
            || ct_lower.contains("text/html")
            || ct_lower.contains("application/xhtml+xml")
            || ct_lower.contains("text/plain");
        if !allowed_ct {
            return Err(format!("Định dạng nội dung không hỗ trợ: {content_type}"));
        }

        let mut buf: Vec<u8> = Vec::new();
        let mut truncated = false;
        let mut stream = resp.bytes_stream();
        while let Some(chunk_res) = stream.next().await {
            let chunk = chunk_res.map_err(|e| format!("Lỗi đọc luồng trang web: {e}"))?;
            if buf.len() + chunk.len() > MAX_SAFE_FETCH_BYTES {
                let remaining = MAX_SAFE_FETCH_BYTES.saturating_sub(buf.len());
                buf.extend_from_slice(&chunk[..remaining]);
                truncated = true;
                break;
            }
            buf.extend_from_slice(&chunk);
        }

        let body = String::from_utf8_lossy(&buf).to_string();
        return Ok(SafeFetchResult {
            final_url: current.to_string(),
            status: status_code,
            content_type,
            body,
            truncated,
        });
    }

    Err(format!("Vượt quá giới hạn {MAX_SAFE_REDIRECTS} lần chuyển hướng."))
}

#[tauri::command]
pub async fn brave_web_search(
    query: String,
    count: Option<u8>,
    secret_ref: Option<String>,
) -> Result<HttpJsonResponse, String> {
    let q = query.trim();
    if q.is_empty() {
        return Err("Truy vấn Brave Search rỗng.".to_string());
    }
    let key_ref = secret_ref.unwrap_or_else(|| "ais:brave".to_string());
    let api_key = resolve_secret_internal(&key_ref)?
        .ok_or_else(|| "Chưa cấu hình Brave Search API key trong Windows Credential Manager.".to_string())?;

    let n = count.unwrap_or(8).clamp(1, 20);
    let mut url = reqwest::Url::parse("https://api.search.brave.com/res/v1/web/search")
        .map_err(|e| format!("URL Brave không hợp lệ: {e}"))?;
    url.query_pairs_mut()
        .append_pair("q", q)
        .append_pair("count", &n.to_string());

    let client = reqwest::Client::builder()
        .timeout(Duration::from_secs(20))
        .build()
        .map_err(|e| format!("Lỗi khởi tạo Brave client: {e}"))?;

    let token_hdr = HeaderValue::from_str(&api_key)
        .map_err(|_| "Brave API key chứa ký tự không hợp lệ.".to_string())?;

    let resp = client
        .get(url)
        .header("X-Subscription-Token", token_hdr)
        .header(ACCEPT, HeaderValue::from_static("application/json"))
        .send()
        .await
        .map_err(|e| format!("Lỗi kết nối Brave Search API: {e}"))?;

    let status = resp.status().as_u16();
    let body = resp
        .text()
        .await
        .map_err(|e| format!("Lỗi đọc phản hồi Brave Search API: {e}"))?;

    Ok(HttpJsonResponse { status, body })
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::net::{Ipv4Addr, Ipv6Addr};

    #[test]
    fn ssrf_guard_blocks_private_loopback_and_link_local_ips() {
        assert!(is_blocked_ip(IpAddr::V4(Ipv4Addr::new(127, 0, 0, 1))));
        assert!(is_blocked_ip(IpAddr::V4(Ipv4Addr::new(10, 0, 0, 5))));
        assert!(is_blocked_ip(IpAddr::V4(Ipv4Addr::new(172, 16, 0, 1))));
        assert!(is_blocked_ip(IpAddr::V4(Ipv4Addr::new(192, 168, 1, 1))));
        assert!(is_blocked_ip(IpAddr::V4(Ipv4Addr::new(169, 254, 169, 254))));
        assert!(is_blocked_ip(IpAddr::V4(Ipv4Addr::new(100, 64, 0, 1))));
        assert!(is_blocked_ip(IpAddr::V6(Ipv6Addr::LOCALHOST)));
        assert!(is_blocked_ip(IpAddr::V6("fe80::1".parse().unwrap())));
        assert!(is_blocked_ip(IpAddr::V6("fc00::1".parse().unwrap())));

        assert!(!is_blocked_ip(IpAddr::V4(Ipv4Addr::new(1, 1, 1, 1))));
        assert!(!is_blocked_ip(IpAddr::V4(Ipv4Addr::new(93, 184, 216, 34))));
    }
}
