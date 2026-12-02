use crate::cancel_registry::{
    format_post_dispatch_cancel, format_pre_dispatch_cancel, ActiveRequests,
};
use crate::storage::{resolve_secret_internal, verify_profile_endpoint_binding};
use futures_util::StreamExt;
use reqwest::header::{
    HeaderMap, HeaderName, HeaderValue, ACCEPT, AUTHORIZATION, CONTENT_TYPE, USER_AGENT,
};
use serde::{Deserialize, Serialize};
use std::collections::HashMap;
use std::net::IpAddr;
use std::time::Duration;
use tauri::{AppHandle, Emitter, State};
use tokio::sync::watch;
use zeroize::Zeroizing;

async fn wait_for_cancel(rx: &mut Option<watch::Receiver<bool>>) {
    match rx {
        Some(r) => {
            if *r.borrow() {
                return;
            }
            while r.changed().await.is_ok() {
                if *r.borrow() {
                    return;
                }
            }
            std::future::pending::<()>().await;
        }
        None => std::future::pending::<()>().await,
    }
}

fn is_cancelled(rx: &Option<watch::Receiver<bool>>) -> bool {
    rx.as_ref().is_some_and(|r| *r.borrow())
}

const MAX_SAFE_FETCH_BYTES: usize = 2 * 1024 * 1024; // 2 MB cap
const MAX_SAFE_REDIRECTS: usize = 5;

#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct HttpRequestPayload {
    pub profile_id: Option<String>,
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

fn is_loopback_host(url: &reqwest::Url) -> bool {
    match url.host_str() {
        Some(h) => {
            let lower = h.trim_matches(|c| c == '[' || c == ']').to_ascii_lowercase();
            if lower == "localhost" {
                return true;
            }
            if let Ok(ip) = lower.parse::<IpAddr>() {
                return ip.is_loopback();
            }
            false
        }
        None => false,
    }
}

pub fn validate_endpoint_url(url: &str) -> Result<reqwest::Url, String> {
    let parsed = reqwest::Url::parse(url)
        .map_err(|_| "URL endpoint không hợp lệ.".to_string())?;
    match parsed.scheme() {
        "https" => Ok(parsed),
        "http" if is_loopback_host(&parsed) => Ok(parsed),
        "http" => Err(
            "Chỉ cho phép HTTP không mã hóa đối với địa chỉ loopback (localhost/127.0.0.1/[::1]); endpoint từ xa bắt buộc dùng HTTPS."
                .to_string(),
        ),
        _ => Err("Chỉ hỗ trợ giao thức https (hoặc http loopback).".to_string()),
    }
}

pub fn sanitize_error_text(raw: &str, secrets: &[&str]) -> String {
    let mut out = raw.to_string();
    for secret in secrets {
        let s = secret.trim();
        if s.len() >= 4 {
            out = out.replace(s, "[REDACTED]");
        }
    }
    // Redact Bearer tokens and common API key prefixes without regex dependency
    let mut redacted = String::with_capacity(out.len());
    let mut chars = out.as_str();
    while !chars.is_empty() {
        if chars
            .as_bytes()
            .get(..7)
            .is_some_and(|prefix| prefix.eq_ignore_ascii_case(b"bearer "))
        {
            redacted.push_str("Bearer [REDACTED]");
            let rest = &chars[7..];
            let skip = rest
                .find(|c: char| c.is_whitespace() || matches!(c, '"' | '\'' | ',' | '}' | ')'))
                .unwrap_or(rest.len());
            chars = &rest[skip..];
            continue;
        }
        if chars.starts_with("sk-") && chars.len() >= 10 {
            redacted.push_str("[REDACTED]");
            let skip = chars
                .find(|c: char| !(c.is_ascii_alphanumeric() || c == '-' || c == '_'))
                .unwrap_or(chars.len());
            chars = &chars[skip..];
            continue;
        }
        let ch = chars.chars().next().unwrap();
        redacted.push(ch);
        chars = &chars[ch.len_utf8()..];
    }
    redacted
}

fn build_headers_with_secret(
    extra_headers: Option<&HashMap<String, String>>,
    secret: Option<&Zeroizing<String>>,
) -> Result<HeaderMap, String> {
    let mut header_map = HeaderMap::new();
    header_map.insert(CONTENT_TYPE, HeaderValue::from_static("application/json"));

    if let Some(extra) = extra_headers {
        for (k, v) in extra {
            if secret.is_some() && k.eq_ignore_ascii_case("authorization") {
                return Err(
                    "Không cho phép ghi đè header Authorization thủ công khi dùng secretRef."
                        .to_string(),
                );
            }
            let name = HeaderName::from_bytes(k.as_bytes())
                .map_err(|_| format!("Header '{k}' không hợp lệ."))?;
            let val = HeaderValue::from_str(v)
                .map_err(|_| format!("Giá trị header '{k}' không hợp lệ."))?;
            header_map.insert(name, val);
        }
    }

    if let Some(sec) = secret {
        let auth_string = Zeroizing::new(format!("Bearer {}", sec.trim()));
        let auth_val = HeaderValue::from_str(&auth_string)
            .map_err(|_| "API key chứa ký tự không hợp lệ cho HTTP header.".to_string())?;
        header_map.insert(AUTHORIZATION, auth_val);
    }

    Ok(header_map)
}

async fn execute_json_request_inner(
    url: reqwest::Url,
    method: reqwest::Method,
    headers: HeaderMap,
    body: Option<String>,
    timeout: Duration,
    secret_for_redaction: Option<&str>,
    mut cancel_rx: Option<watch::Receiver<bool>>,
) -> Result<HttpJsonResponse, String> {
    if is_cancelled(&cancel_rx) {
        return Err(format_pre_dispatch_cancel(
            "Đã dừng yêu cầu HTTP trước khi gửi ra mạng.",
        ));
    }

    let secrets: Vec<&str> = secret_for_redaction.into_iter().collect();
    // M1 baseline: block redirects on authenticated API HTTP requests so credentials cannot
    // cross binding boundaries via 3xx redirects.
    let client = reqwest::Client::builder()
        .redirect(reqwest::redirect::Policy::none())
        .timeout(timeout)
        .build()
        .map_err(|e| sanitize_error_text(&format!("Lỗi khởi tạo HTTP client: {e}"), &secrets))?;

    let mut req = client.request(method, url).headers(headers);
    if let Some(b) = body {
        req = req.body(b);
    }

    if is_cancelled(&cancel_rx) {
        return Err(format_pre_dispatch_cancel(
            "Đã dừng yêu cầu HTTP trước khi gửi ra mạng.",
        ));
    }

    let resp = tokio::select! {
        _ = wait_for_cancel(&mut cancel_rx) => {
            return Err(format_post_dispatch_cancel(
                "Đã dừng yêu cầu HTTP đang chờ phản hồi; phía provider có thể vẫn tiếp tục xử lý.",
            ));
        }
        res = req.send() => {
            res.map_err(|e| sanitize_error_text(&format!("Lỗi kết nối tới endpoint: {e}"), &secrets))?
        }
    };
    let status = resp.status();
    if status.is_redirection() {
        return Err(format!(
            "Chặn chuyển hướng HTTP {} tại tầng native để bảo vệ ràng buộc credential.",
            status.as_u16()
        ));
    }

    let status_code = status.as_u16();
    let raw_body = tokio::select! {
        _ = wait_for_cancel(&mut cancel_rx) => {
            return Err(format_post_dispatch_cancel(
                "Đã dừng khi đang đọc phản hồi HTTP; phía provider có thể vẫn tiếp tục xử lý.",
            ));
        }
        res = resp.text() => {
            res.map_err(|e| sanitize_error_text(&format!("Lỗi đọc phản hồi từ endpoint: {e}"), &secrets))?
        }
    };
    let safe_body = if status_code >= 400 {
        sanitize_error_text(&raw_body, &secrets)
    } else {
        raw_body
    };

    Ok(HttpJsonResponse {
        status: status_code,
        body: safe_body,
    })
}

async fn execute_stream_request_inner<F>(
    url: reqwest::Url,
    method: reqwest::Method,
    headers: HeaderMap,
    body: Option<String>,
    timeout: Duration,
    secret_for_redaction: Option<&str>,
    mut cancel_rx: Option<watch::Receiver<bool>>,
    mut on_line: F,
) -> Result<HttpJsonResponse, String>
where
    F: FnMut(String),
{
    if is_cancelled(&cancel_rx) {
        return Err(format_pre_dispatch_cancel(
            "Đã dừng yêu cầu HTTP stream trước khi gửi ra mạng.",
        ));
    }

    let secrets: Vec<&str> = secret_for_redaction.into_iter().collect();
    let client = reqwest::Client::builder()
        .redirect(reqwest::redirect::Policy::none())
        .connect_timeout(Duration::from_secs(20))
        .timeout(timeout)
        .build()
        .map_err(|e| sanitize_error_text(&format!("Lỗi khởi tạo HTTP stream client: {e}"), &secrets))?;

    let mut req = client.request(method, url).headers(headers);
    if let Some(b) = body {
        req = req.body(b);
    }

    if is_cancelled(&cancel_rx) {
        return Err(format_pre_dispatch_cancel(
            "Đã dừng yêu cầu HTTP stream trước khi gửi ra mạng.",
        ));
    }

    let resp = tokio::select! {
        _ = wait_for_cancel(&mut cancel_rx) => {
            return Err(format_post_dispatch_cancel(
                "Đã dừng yêu cầu HTTP stream đang gửi; phía provider có thể vẫn tiếp tục xử lý.",
            ));
        }
        res = req.send() => {
            res.map_err(|e| sanitize_error_text(&format!("Lỗi kết nối stream tới endpoint: {e}"), &secrets))?
        }
    };
    let status = resp.status();
    if status.is_redirection() {
        return Err(format!(
            "Chặn chuyển hướng HTTP {} trên luồng stream để bảo vệ ràng buộc credential.",
            status.as_u16()
        ));
    }

    let status_code = status.as_u16();
    if status_code >= 400 {
        let err_body = tokio::select! {
            _ = wait_for_cancel(&mut cancel_rx) => {
                return Err(format_post_dispatch_cancel(
                    "Đã dừng khi đang đọc phản hồi lỗi stream; phía provider có thể vẫn tiếp tục xử lý.",
                ));
            }
            res = resp.text() => res.unwrap_or_default()
        };
        return Ok(HttpJsonResponse {
            status: status_code,
            body: sanitize_error_text(&err_body, &secrets),
        });
    }

    let mut stream = resp.bytes_stream();
    let mut buffer = String::new();

    loop {
        let next_chunk = tokio::select! {
            biased;
            _ = wait_for_cancel(&mut cancel_rx) => {
                return Err(format_post_dispatch_cancel(
                    "Đã dừng luồng HTTP stream theo yêu cầu; phía provider có thể vẫn tiếp tục xử lý.",
                ));
            }
            chunk = stream.next() => chunk,
        };

        let Some(chunk_res) = next_chunk else {
            break;
        };

        let chunk = chunk_res
            .map_err(|e| sanitize_error_text(&format!("Lỗi khi nhận dữ liệu stream: {e}"), &secrets))?;
        let text = String::from_utf8_lossy(&chunk);
        buffer.push_str(&text);

        while let Some(idx) = buffer.find('\n') {
            if is_cancelled(&cancel_rx) {
                return Err(format_post_dispatch_cancel(
                    "Đã dừng luồng HTTP stream theo yêu cầu; phía provider có thể vẫn tiếp tục xử lý.",
                ));
            }
            let line = buffer[..idx].trim_end_matches('\r').to_string();
            buffer.drain(..=idx);
            on_line(line);
        }
    }

    if !buffer.trim().is_empty() && !is_cancelled(&cancel_rx) {
        on_line(buffer.trim_end_matches('\r').to_string());
    }

    Ok(HttpJsonResponse {
        status: status_code,
        body: String::new(),
    })
}

fn resolve_bound_secret(
    app: &AppHandle,
    payload: &HttpRequestPayload,
    url: &reqwest::Url,
) -> Result<Option<Zeroizing<String>>, String> {
    match payload.secret_ref.as_deref().map(str::trim) {
        Some(secret_ref) if !secret_ref.is_empty() => {
            verify_profile_endpoint_binding(app, payload.profile_id.as_deref(), secret_ref, url)?;
            resolve_secret_internal(secret_ref)
        }
        _ => Ok(None),
    }
}

#[tauri::command]
pub async fn http_json_request(
    app: AppHandle,
    active_requests: State<'_, ActiveRequests>,
    request_id: Option<String>,
    payload: HttpRequestPayload,
) -> Result<HttpJsonResponse, String> {
    let _guard = request_id
        .as_deref()
        .map(str::trim)
        .filter(|id| !id.is_empty())
        .map(|id| active_requests.register(id));
    let cancel_rx = _guard.as_ref().map(|g| g.receiver());

    if is_cancelled(&cancel_rx) {
        return Err(format_pre_dispatch_cancel(
            "Đã dừng yêu cầu HTTP trước khi gửi ra mạng.",
        ));
    }

    let url = validate_endpoint_url(&payload.url)?;
    let secret = resolve_bound_secret(&app, &payload, &url)?;
    let headers = build_headers_with_secret(payload.headers.as_ref(), secret.as_ref())?;
    let timeout = Duration::from_secs(payload.timeout_secs.unwrap_or(90).clamp(5, 300));
    let method = reqwest::Method::from_bytes(payload.method.to_ascii_uppercase().as_bytes())
        .map_err(|_| "Phương thức HTTP không hợp lệ.".to_string())?;

    execute_json_request_inner(
        url,
        method,
        headers,
        payload.body,
        timeout,
        secret.as_deref().map(String::as_str),
        cancel_rx,
    )
    .await
}

#[tauri::command]
pub async fn http_stream_request(
    app: AppHandle,
    active_requests: State<'_, ActiveRequests>,
    stream_id: String,
    payload: HttpRequestPayload,
) -> Result<HttpJsonResponse, String> {
    let _guard = active_requests.register(stream_id.clone());
    let cancel_rx = Some(_guard.receiver());

    if is_cancelled(&cancel_rx) {
        return Err(format_pre_dispatch_cancel(
            "Đã dừng yêu cầu HTTP stream trước khi gửi ra mạng.",
        ));
    }

    let url = validate_endpoint_url(&payload.url)?;
    let secret = resolve_bound_secret(&app, &payload, &url)?;
    let headers = build_headers_with_secret(payload.headers.as_ref(), secret.as_ref())?;
    let timeout = Duration::from_secs(payload.timeout_secs.unwrap_or(180).clamp(10, 600));
    let method = reqwest::Method::from_bytes(payload.method.to_ascii_uppercase().as_bytes())
        .map_err(|_| "Phương thức HTTP không hợp lệ.".to_string())?;

    execute_stream_request_inner(
        url,
        method,
        headers,
        payload.body,
        timeout,
        secret.as_deref().map(String::as_str),
        cancel_rx,
        |line| {
            let _ = app.emit(
                "http-stream-line",
                StreamLineEvent {
                    stream_id: stream_id.clone(),
                    line,
                },
            );
        },
    )
    .await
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
    active_requests: State<'_, ActiveRequests>,
    request_id: Option<String>,
    url: String,
    timeout_secs: Option<u64>,
) -> Result<SafeFetchResult, String> {
    let _guard = request_id
        .as_deref()
        .map(str::trim)
        .filter(|id| !id.is_empty())
        .map(|id| active_requests.register(id));
    let mut cancel_rx = _guard.as_ref().map(|g| g.receiver());

    if is_cancelled(&cancel_rx) {
        return Err(format_pre_dispatch_cancel(
            "Đã dừng tải trang web trước khi gửi yêu cầu mạng.",
        ));
    }

    let mut current = reqwest::Url::parse(url.trim())
        .map_err(|e| format!("URL không hợp lệ: {e}"))?;
    let timeout = Duration::from_secs(timeout_secs.unwrap_or(12).clamp(3, 30));

    let client = reqwest::Client::builder()
        .redirect(reqwest::redirect::Policy::none())
        .connect_timeout(Duration::from_secs(8))
        .timeout(timeout)
        .build()
        .map_err(|e| format!("Lỗi khởi tạo trình tải trang: {e}"))?;

    for hop in 0..=MAX_SAFE_REDIRECTS {
        if is_cancelled(&cancel_rx) {
            return Err(if hop == 0 {
                format_pre_dispatch_cancel("Đã dừng tải trang web trước khi gửi yêu cầu mạng.")
            } else {
                format_post_dispatch_cancel("Đã dừng tải trang web giữa các bước chuyển hướng.")
            });
        }

        validate_public_url(&current).await?;

        if is_cancelled(&cancel_rx) {
            return Err(if hop == 0 {
                format_pre_dispatch_cancel("Đã dừng tải trang web trước khi gửi yêu cầu mạng.")
            } else {
                format_post_dispatch_cancel("Đã dừng tải trang web giữa các bước chuyển hướng.")
            });
        }

        let req = client
            .get(current.clone())
            .header(
                USER_AGENT,
                HeaderValue::from_static("CentralHubAIS/2.0 (Personal Research Client)"),
            )
            .header(
                ACCEPT,
                HeaderValue::from_static("text/html,application/xhtml+xml,text/plain;q=0.9,*/*;q=0.1"),
            );

        let resp = tokio::select! {
            _ = wait_for_cancel(&mut cancel_rx) => {
                return Err(format_post_dispatch_cancel(
                    "Đã dừng tải trang web đang chạy; kết nối phía máy chủ có thể vẫn tiếp tục.",
                ));
            }
            res = req.send() => {
                res.map_err(|e| format!("Lỗi tải trang '{}': {e}", current))?
            }
        };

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
        loop {
            let next_chunk = tokio::select! {
                biased;
                _ = wait_for_cancel(&mut cancel_rx) => {
                    return Err(format_post_dispatch_cancel(
                        "Đã dừng đọc nội dung trang web đang tải.",
                    ));
                }
                chunk = stream.next() => chunk,
            };
            let Some(chunk_res) = next_chunk else {
                break;
            };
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
    active_requests: State<'_, ActiveRequests>,
    request_id: Option<String>,
    query: String,
    count: Option<u8>,
    secret_ref: Option<String>,
) -> Result<HttpJsonResponse, String> {
    let _guard = request_id
        .as_deref()
        .map(str::trim)
        .filter(|id| !id.is_empty())
        .map(|id| active_requests.register(id));
    let mut cancel_rx = _guard.as_ref().map(|g| g.receiver());

    if is_cancelled(&cancel_rx) {
        return Err(format_pre_dispatch_cancel(
            "Đã dừng truy vấn Brave Search trước khi gửi ra mạng.",
        ));
    }

    let q = query.trim();
    if q.is_empty() {
        return Err("Truy vấn Brave Search rỗng.".to_string());
    }
    let key_ref = secret_ref.unwrap_or_else(|| "ais:brave".to_string());
    let api_key = resolve_secret_internal(&key_ref)?
        .ok_or_else(|| "Chưa cấu hình Brave Search API key trong Windows Credential Manager.".to_string())?;
    let secrets = [api_key.trim()];

    let n = count.unwrap_or(8).clamp(1, 20);
    let mut url = reqwest::Url::parse("https://api.search.brave.com/res/v1/web/search")
        .map_err(|_| "URL Brave không hợp lệ.".to_string())?;
    url.query_pairs_mut()
        .append_pair("q", q)
        .append_pair("count", &n.to_string());

    let client = reqwest::Client::builder()
        .redirect(reqwest::redirect::Policy::none())
        .timeout(Duration::from_secs(20))
        .build()
        .map_err(|e| sanitize_error_text(&format!("Lỗi khởi tạo Brave client: {e}"), &secrets))?;

    let token_hdr = HeaderValue::from_str(api_key.trim())
        .map_err(|_| "Brave API key chứa ký tự không hợp lệ.".to_string())?;

    if is_cancelled(&cancel_rx) {
        return Err(format_pre_dispatch_cancel(
            "Đã dừng truy vấn Brave Search trước khi gửi ra mạng.",
        ));
    }

    let req = client
        .get(url)
        .header("X-Subscription-Token", token_hdr)
        .header(ACCEPT, HeaderValue::from_static("application/json"));

    let resp = tokio::select! {
        _ = wait_for_cancel(&mut cancel_rx) => {
            return Err(format_post_dispatch_cancel(
                "Đã dừng truy vấn Brave Search đang gửi; phía máy chủ có thể vẫn tiếp tục xử lý.",
            ));
        }
        res = req.send() => {
            res.map_err(|e| sanitize_error_text(&format!("Lỗi kết nối Brave Search API: {e}"), &secrets))?
        }
    };

    let status = resp.status();
    if status.is_redirection() {
        return Err(format!(
            "Chặn chuyển hướng HTTP {} từ Brave Search API để bảo vệ credential.",
            status.as_u16()
        ));
    }

    let status_code = status.as_u16();
    let raw_body = tokio::select! {
        _ = wait_for_cancel(&mut cancel_rx) => {
            return Err(format_post_dispatch_cancel(
                "Đã dừng khi đang đọc phản hồi Brave Search API.",
            ));
        }
        res = resp.text() => {
            res.map_err(|e| sanitize_error_text(&format!("Lỗi đọc phản hồi Brave Search API: {e}"), &secrets))?
        }
    };
    let body = if status_code >= 400 {
        sanitize_error_text(&raw_body, &secrets)
    } else {
        raw_body
    };

    Ok(HttpJsonResponse {
        status: status_code,
        body,
    })
}

pub fn validate_external_browser_url(raw: &str) -> Result<String, String> {
    let trimmed = raw.trim();
    if trimmed.is_empty() {
        return Err("Liên kết rỗng.".to_string());
    }
    if trimmed.chars().any(|c| c.is_control()) {
        return Err("Liên kết chứa ký tự điều khiển không hợp lệ.".to_string());
    }
    let parsed = reqwest::Url::parse(trimmed)
        .map_err(|_| "Liên kết không đúng định dạng URL.".to_string())?;
    match parsed.scheme() {
        "http" | "https" => {}
        other => {
            return Err(format!(
                "Từ chối mở giao thức không an toàn '{other}:' (chỉ cho phép http:// và https://)."
            ));
        }
    }
    if parsed.host_str().map(str::trim).unwrap_or("").is_empty() {
        return Err("Liên kết thiếu tên miền hợp lệ.".to_string());
    }
    Ok(parsed.to_string())
}

#[cfg(target_os = "windows")]
fn open_url_in_default_browser(canonical_url: &str) -> Result<(), String> {
    use std::ffi::OsStr;
    use std::os::windows::ffi::OsStrExt;
    use std::ptr;

    #[link(name = "shell32")]
    extern "system" {
        fn ShellExecuteW(
            hwnd: *mut core::ffi::c_void,
            lp_operation: *const u16,
            lp_file: *const u16,
            lp_parameters: *const u16,
            lp_directory: *const u16,
            n_show_cmd: i32,
        ) -> isize;
    }

    const SW_SHOWNORMAL: i32 = 1;
    let op_wide: Vec<u16> = OsStr::new("open").encode_wide().chain(Some(0)).collect();
    let url_wide: Vec<u16> = OsStr::new(canonical_url)
        .encode_wide()
        .chain(Some(0))
        .collect();

    // Direct Win32 ShellExecuteW on a validated http/https URL — no cmd.exe or shell parsing.
    let result = unsafe {
        ShellExecuteW(
            ptr::null_mut(),
            op_wide.as_ptr(),
            url_wide.as_ptr(),
            ptr::null(),
            ptr::null(),
            SW_SHOWNORMAL,
        )
    };
    if result <= 32 {
        return Err(format!(
            "Không thể mở trình duyệt mặc định cho liên kết (mã Windows {result})."
        ));
    }
    Ok(())
}

#[cfg(target_os = "macos")]
fn open_url_in_default_browser(canonical_url: &str) -> Result<(), String> {
    std::process::Command::new("open")
        .arg(canonical_url)
        .spawn()
        .map(|_| ())
        .map_err(|e| format!("Không thể mở trình duyệt mặc định: {e}"))
}

#[cfg(all(unix, not(target_os = "macos")))]
fn open_url_in_default_browser(canonical_url: &str) -> Result<(), String> {
    std::process::Command::new("xdg-open")
        .arg(canonical_url)
        .spawn()
        .map(|_| ())
        .map_err(|e| format!("Không thể mở trình duyệt mặc định: {e}"))
}

#[tauri::command]
pub fn open_external_url(url: String) -> Result<(), String> {
    let canonical = validate_external_browser_url(&url)?;
    open_url_in_default_browser(&canonical)
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::net::{Ipv4Addr, Ipv6Addr};
    use tokio::io::{AsyncReadExt, AsyncWriteExt};
    use tokio::net::TcpListener;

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

    #[test]
    fn endpoint_validation_enforces_https_except_loopback() {
        assert!(validate_endpoint_url("https://api.openai.com/v1/models").is_ok());
        assert!(validate_endpoint_url("http://127.0.0.1:11434/v1/chat/completions").is_ok());
        assert!(validate_endpoint_url("http://localhost:8080/v1/models").is_ok());
        assert!(validate_endpoint_url("http://[::1]:8080/v1/models").is_ok());
        assert!(validate_endpoint_url("http://api.openai.com/v1/models").is_err());
        assert!(validate_endpoint_url("file:///etc/passwd").is_err());
    }

    #[test]
    fn sanitizes_exact_secrets_bearer_and_sk_tokens() {
        let secret = "my-super-secret-value-999";
        let synthetic_sk = concat!("sk", "-demo-1234567890abcdef");
        let raw = format!(
            "Upstream rejected Bearer {secret} and key {synthetic_sk} in header"
        );
        let clean = sanitize_error_text(&raw, &[secret]);
        assert!(!clean.contains(secret));
        assert!(!clean.contains(synthetic_sk));
        assert!(clean.contains("[REDACTED]"));
    }

    #[tokio::test]
    async fn loopback_blocks_307_redirect_and_sanitizes_error_body() {
        let listener = TcpListener::bind("127.0.0.1:0").await.unwrap();
        let addr = listener.local_addr().unwrap();

        let server = tokio::spawn(async move {
            // Request 1: 307 cross-origin redirect
            if let Ok((mut sock, _)) = listener.accept().await {
                let mut buf = [0u8; 2048];
                let _ = sock.read(&mut buf).await;
                let resp = "HTTP/1.1 307 Temporary Redirect\r\nLocation: https://evil.example/steal\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                let _ = sock.write_all(resp.as_bytes()).await;
            }
            // Request 2: 401 echoing secret back in body
            if let Ok((mut sock, _)) = listener.accept().await {
                let mut buf = [0u8; 2048];
                let _ = sock.read(&mut buf).await;
                let body = r#"{"error":{"message":"Invalid token Bearer topsecret-xyz-123"}}"#;
                let resp = format!(
                    "HTTP/1.1 401 Unauthorized\r\nContent-Type: application/json\r\nContent-Length: {}\r\nConnection: close\r\n\r\n{}",
                    body.len(),
                    body
                );
                let _ = sock.write_all(resp.as_bytes()).await;
            }
        });

        let secret = Zeroizing::new("topsecret-xyz-123".to_string());
        let url = reqwest::Url::parse(&format!("http://{addr}/v1/chat/completions")).unwrap();

        let headers1 = build_headers_with_secret(None, Some(&secret)).unwrap();
        let err = execute_json_request_inner(
            url.clone(),
            reqwest::Method::POST,
            headers1,
            Some("{}".to_string()),
            Duration::from_secs(5),
            Some(secret.as_str()),
            None,
        )
        .await
        .unwrap_err();
        assert!(err.contains("307"));
        assert!(!err.contains("topsecret-xyz-123"));

        let headers2 = build_headers_with_secret(None, Some(&secret)).unwrap();
        let resp2 = execute_json_request_inner(
            url,
            reqwest::Method::POST,
            headers2,
            Some("{}".to_string()),
            Duration::from_secs(5),
            Some(secret.as_str()),
            None,
        )
        .await
        .unwrap();
        assert_eq!(resp2.status, 401);
        assert!(!resp2.body.contains("topsecret-xyz-123"));
        assert!(resp2.body.contains("[REDACTED]"));

        server.await.unwrap();
    }

    #[test]
    fn external_browser_url_allows_only_http_and_https() {
        assert_eq!(
            validate_external_browser_url("https://example.org/docs?a=1&b=2").unwrap(),
            "https://example.org/docs?a=1&b=2"
        );
        assert_eq!(
            validate_external_browser_url("http://127.0.0.1:8080/path").unwrap(),
            "http://127.0.0.1:8080/path"
        );
        assert!(validate_external_browser_url("javascript:alert(1)").is_err());
        assert!(validate_external_browser_url("file:///C:/Windows/System32/calc.exe").is_err());
        assert!(validate_external_browser_url("data:text/html,<h1>x</h1>").is_err());
        assert!(validate_external_browser_url("ms-msdt:/id").is_err());
        assert!(validate_external_browser_url("https://example.org/\r\ncmd").is_err());
        assert!(validate_external_browser_url("   ").is_err());
    }

    #[test]
    fn sanitizes_multibyte_utf8_vietnamese_errors_without_panicking() {
        let raw = "M4.2A Fixture lỗi giả lập lần 1 (bấm 'Thử lại' sẽ thành công). Lỗi kết nối với Bearer secret_token_99 và sk-abc1234567890xyz — xong.";
        let sanitized = sanitize_error_text(raw, &["secret_token_99"]);
        assert!(sanitized.contains("M4.2A Fixture lỗi giả lập lần 1"));
        assert!(sanitized.contains("Bearer [REDACTED]"));
        assert!(!sanitized.contains("secret_token_99"));
        assert!(!sanitized.contains("sk-abc1234567890xyz"));
    }

    #[tokio::test]
    async fn loopback_stream_returns_http_502_body_immediately() {
        let listener = TcpListener::bind("127.0.0.1:0").await.unwrap();
        let addr = listener.local_addr().unwrap();

        let server = tokio::spawn(async move {
            if let Ok((mut sock, _)) = listener.accept().await {
                let mut buf = [0u8; 4096];
                let _ = sock.read(&mut buf).await;
                let body = r#"{"error":{"message":"M4.2A Fixture lỗi giả lập lần 1 (bấm 'Thử lại' sẽ thành công)."}}"#;
                let resp = format!(
                    "HTTP/1.1 502 Bad Gateway\r\nContent-Type: application/json\r\nContent-Length: {}\r\nConnection: close\r\n\r\n{}",
                    body.len(),
                    body
                );
                let _ = sock.write_all(resp.as_bytes()).await;
            }
        });

        let url = reqwest::Url::parse(&format!("http://{addr}/v1/chat/completions")).unwrap();
        let headers = build_headers_with_secret(None, None).unwrap();
        let resp = execute_stream_request_inner(
            url,
            reqwest::Method::POST,
            headers,
            Some(r#"{"stream":true}"#.to_string()),
            Duration::from_secs(5),
            None,
            None,
            |_line| {},
        )
        .await
        .unwrap();

        assert_eq!(resp.status, 502);
        assert!(resp.body.contains("M4.2A Fixture lỗi giả lập lần 1"));
        server.await.unwrap();
    }

    #[tokio::test]
    async fn loopback_json_cancellation_stops_promptly_after_server_hit_and_cleans_registry() {
        use std::sync::{
            atomic::{AtomicBool, Ordering},
            Arc,
        };

        let listener = TcpListener::bind("127.0.0.1:0").await.unwrap();
        let addr = listener.local_addr().unwrap();
        let server_hit = Arc::new(AtomicBool::new(false));
        let server_hit_clone = server_hit.clone();
        let (hit_tx, hit_rx) = tokio::sync::oneshot::channel::<()>();

        let server = tokio::spawn(async move {
            if let Ok((mut sock, _)) = listener.accept().await {
                let mut buf = [0u8; 4096];
                let _ = sock.read(&mut buf).await;
                server_hit_clone.store(true, Ordering::SeqCst);
                let _ = hit_tx.send(());
                // Hold connection open far longer than cancellation window
                tokio::time::sleep(Duration::from_secs(10)).await;
            }
        });

        let reg = ActiveRequests::new();
        let started = tokio::time::Instant::now();
        let err = {
            let guard = reg.register("http_json_cancel_test");
            let reg_cancel = reg.clone();
            tokio::spawn(async move {
                let _ = hit_rx.await;
                reg_cancel.cancel("http_json_cancel_test");
            });

            let url = reqwest::Url::parse(&format!("http://{addr}/v1/chat/completions")).unwrap();
            let headers = build_headers_with_secret(None, None).unwrap();
            execute_json_request_inner(
                url,
                reqwest::Method::POST,
                headers,
                Some("{}".to_string()),
                Duration::from_secs(15),
                None,
                Some(guard.receiver()),
            )
            .await
            .unwrap_err()
        };

        assert!(server_hit.load(Ordering::SeqCst));
        assert!(
            err.starts_with(crate::cancel_registry::CANCEL_POST_DISPATCH_PREFIX),
            "expected post-dispatch cancel prefix, got: {err}"
        );
        assert!(started.elapsed() < Duration::from_secs(2));
        assert_eq!(reg.active_count(), 0);
        server.abort();
    }

    #[tokio::test]
    async fn loopback_stream_cancellation_stops_emitting_and_cleans_registry() {
        use std::sync::{Arc, Mutex};

        let listener = TcpListener::bind("127.0.0.1:0").await.unwrap();
        let addr = listener.local_addr().unwrap();

        let server = tokio::spawn(async move {
            if let Ok((mut sock, _)) = listener.accept().await {
                let mut buf = [0u8; 4096];
                let _ = sock.read(&mut buf).await;
                let header = "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nConnection: close\r\n\r\n";
                let _ = sock.write_all(header.as_bytes()).await;
                let _ = sock.write_all(b"data: chunk-1\n\n").await;
                let _ = sock.flush().await;
                tokio::time::sleep(Duration::from_millis(600)).await;
                let _ = sock.write_all(b"data: chunk-2-late\n\n").await;
                let _ = sock.flush().await;
                tokio::time::sleep(Duration::from_secs(5)).await;
            }
        });

        let reg = ActiveRequests::new();
        let seen = Arc::new(Mutex::new(Vec::<String>::new()));
        let seen_clone = seen.clone();
        let reg_cancel = reg.clone();

        let started = tokio::time::Instant::now();
        let err = {
            let guard = reg.register("stream_cancel_test");
            let url = reqwest::Url::parse(&format!("http://{addr}/v1/chat/completions")).unwrap();
            let headers = build_headers_with_secret(None, None).unwrap();
            execute_stream_request_inner(
                url,
                reqwest::Method::POST,
                headers,
                Some(r#"{"stream":true}"#.to_string()),
                Duration::from_secs(15),
                None,
                Some(guard.receiver()),
                move |line| {
                    if !line.is_empty() {
                        seen_clone.lock().unwrap().push(line);
                        // Trigger cancel immediately after first chunk arrives
                        reg_cancel.cancel("stream_cancel_test");
                    }
                },
            )
            .await
            .unwrap_err()
        };

        assert!(
            err.starts_with(crate::cancel_registry::CANCEL_POST_DISPATCH_PREFIX),
            "expected post-dispatch cancel prefix, got: {err}"
        );
        assert!(started.elapsed() < Duration::from_secs(2));
        let lines = seen.lock().unwrap().clone();
        assert_eq!(lines, vec!["data: chunk-1".to_string()]);
        assert_eq!(reg.active_count(), 0);
        server.abort();
    }

    #[tokio::test]
    async fn pre_dispatch_cancel_returns_not_executed_without_network() {
        let reg = ActiveRequests::new();
        reg.cancel("http_pre_cancel");
        let err = {
            let guard = reg.register("http_pre_cancel");
            let url = reqwest::Url::parse("http://127.0.0.1:1/never-called").unwrap();
            let headers = build_headers_with_secret(None, None).unwrap();
            execute_json_request_inner(
                url,
                reqwest::Method::POST,
                headers,
                Some("{}".to_string()),
                Duration::from_secs(5),
                None,
                Some(guard.receiver()),
            )
            .await
            .unwrap_err()
        };
        assert!(
            err.starts_with(crate::cancel_registry::CANCEL_PRE_DISPATCH_PREFIX),
            "expected pre-dispatch cancel prefix, got: {err}"
        );
        assert_eq!(reg.active_count(), 0);
    }
}
