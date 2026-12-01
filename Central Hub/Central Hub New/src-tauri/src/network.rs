use futures_util::StreamExt;
use serde::{Deserialize, Serialize};
use serde_json::Value;
use std::time::Duration;
use tokio_util::sync::CancellationToken;
use url::Url;

#[derive(Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Endpoint {
    pub id: String,
    pub configuration_id: String,
    pub base_url: String,
    pub allowed_origins: Vec<String>,
    pub api_key_ref: String,
    pub secret_env: String,
    pub model: String,
    pub streaming: bool,
    pub tool_calls: bool,
    pub structured_output: bool,
    pub continuation: bool,
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct NativeRequest {
    pub request_id: String,
    pub endpoint_id: String,
    pub api_key_ref: String,
    pub path: String,
    pub body: Value,
}

#[derive(Clone, Serialize)]
#[serde(tag = "kind", rename_all = "snake_case")]
pub enum StreamEvent {
    Chunk { bytes: Vec<u8> },
    Error { code: String, message: String },
    End,
}

#[derive(Debug)]
pub struct NetworkError { pub code: String, pub message: String }
impl NetworkError {
    pub fn new(code: &str, message: &str) -> Self { Self { code: code.into(), message: message.into() } }
}

impl Endpoint {
    pub fn validate_base(&self) -> Result<Url, NetworkError> {
        let base = Url::parse(&self.base_url).map_err(|_| NetworkError::new("DESTINATION_DENIED", "Base URL không hợp lệ"))?;
        let loopback = matches!(base.host_str(), Some("127.0.0.1" | "localhost" | "[::1]"));
        if (base.scheme() != "https" && !(base.scheme() == "http" && loopback))
            || !base.username().is_empty() || base.password().is_some() || base.query().is_some() || base.fragment().is_some()
            || !base.path().ends_with('/') || self.model.trim().is_empty()
            || !self.allowed_origins.contains(&base.origin().ascii_serialization()) {
            return Err(NetworkError::new("DESTINATION_DENIED", "Endpoint không thuộc binding được phép"));
        }
        Ok(base)
    }

    pub fn validate_request(&self, request: &NativeRequest) -> Result<Url, NetworkError> {
        let base = self.validate_base()?;
        // Only the single Responses operation is exposed; no absolute paths, queries or redirects.
        if request.endpoint_id != self.id || request.api_key_ref != self.api_key_ref || request.path != "responses" {
            return Err(NetworkError::new("DESTINATION_DENIED", "Đích yêu cầu không khớp binding native"));
        }
        if request.body.get("model").and_then(Value::as_str) != Some(self.model.as_str())
            || request.body.get("stream").and_then(Value::as_bool) != Some(true)
            || request.body.get("store").and_then(Value::as_bool) != Some(false)
            || request.body.get("previous_response_id").is_some() || request.body.get("conversation").is_some() {
            return Err(NetworkError::new("INVALID_REQUEST", "Yêu cầu không khớp target self-managed"));
        }
        if let Some(tools) = request.body.get("tools") {
            let tools = tools.as_array().ok_or_else(|| NetworkError::new("INVALID_REQUEST", "Tools không hợp lệ"))?;
            if tools.iter().any(|t| t.get("type").and_then(Value::as_str) != Some("function")) {
                return Err(NetworkError::new("CAPABILITY_UNSUPPORTED", "Baseline chỉ nhận công cụ do Hub thực thi"));
            }
        }
        base.join("responses").map_err(|_| NetworkError::new("DESTINATION_DENIED", "Không phân giải được đích"))
    }
}

pub async fn stream<F>(endpoint: &Endpoint, request: &NativeRequest, secret: &str, cancel: CancellationToken, mut emit: F) -> Result<(), NetworkError>
where F: FnMut(StreamEvent) -> Result<(), NetworkError> {
    let url = endpoint.validate_request(request)?;
    if cancel.is_cancelled() { return Err(NetworkError::new("CANCELLED", "Đã hủy trước khi gửi")); }
    let client = reqwest::Client::builder()
        .redirect(reqwest::redirect::Policy::none())
        .connect_timeout(Duration::from_secs(20))
        .timeout(Duration::from_secs(180))
        .build().map_err(|_| NetworkError::new("EXECUTOR_UNAVAILABLE", "Không tạo được kết nối native"))?;
    let response = tokio::select! {
        biased;
        _ = cancel.cancelled() => return Err(NetworkError::new("CANCELLED", "Đã hủy yêu cầu")),
        result = client.post(url).bearer_auth(secret).json(&request.body).send() => result.map_err(|e| {
            NetworkError::new(if e.is_timeout() { "TIMEOUT" } else { "NETWORK_FAILED" }, "Không nhận được phản hồi từ endpoint")
        })?,
    };
    let status = response.status();
    if status.is_redirection() { return Err(NetworkError::new("DESTINATION_DENIED", "Native đã từ chối chuyển hướng; không chuyển tiếp khóa")); }
    if !status.is_success() {
        let code = match status.as_u16() { 401 | 403 => "AUTH_FAILED", 429 => "RATE_LIMITED", _ => "PROVIDER_FAILED" };
        return Err(NetworkError::new(code, &format!("Endpoint trả HTTP {}", status.as_u16())));
    }
    if !response.headers().get(reqwest::header::CONTENT_TYPE).and_then(|h| h.to_str().ok()).is_some_and(|s| s.starts_with("text/event-stream")) {
        return Err(NetworkError::new("INVALID_OUTPUT", "Endpoint không trả luồng SSE"));
    }
    let mut chunks = response.bytes_stream();
    loop {
        tokio::select! {
            biased;
            _ = cancel.cancelled() => return Err(NetworkError::new("CANCELLED", "Đã hủy luồng phản hồi")),
            next = chunks.next() => match next {
                Some(Ok(bytes)) => emit(StreamEvent::Chunk { bytes: bytes.to_vec() })?,
                Some(Err(e)) => return Err(NetworkError::new(if e.is_timeout() { "TIMEOUT" } else { "NETWORK_FAILED" }, "Luồng phản hồi bị gián đoạn")),
                None => return Ok(()),
            }
        }
    }
}

pub async fn stream_authenticated<F>(endpoint: &Endpoint, request: &NativeRequest, credentials: &crate::credentials::Credentials,
    environment: impl Fn(&str) -> Option<String>, cancel: CancellationToken, emit: F) -> Result<(), NetworkError>
where F: FnMut(StreamEvent) -> Result<(), NetworkError> {
    endpoint.validate_request(request)?;
    let secret = credentials.resolve(endpoint, &request.api_key_ref, environment)
        .map_err(|_| NetworkError::new("AUTH_FAILED", "Không truy xuất được khóa cho binding này"))?
        .ok_or_else(|| NetworkError::new("AUTH_FAILED", "Chưa có khóa API cho endpoint này"))?;
    stream(endpoint, request, &secret, cancel, emit).await
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::{io::{Read, Write}, net::TcpListener, sync::{Arc, atomic::{AtomicUsize, Ordering}}, thread};
    use serde_json::json;

    fn test_credentials(e: &Endpoint, session: bool) -> crate::credentials::Credentials {
        let credentials = crate::credentials::Credentials::default();
        if session { credentials.set(e, &e.api_key_ref, "dummy-bound-key".into()).unwrap(); }
        credentials
    }
    #[tokio::test]
    async fn session_and_environment_keys_reach_only_bound_native_http() {
        for session in [false, true] {
            let listener = TcpListener::bind("127.0.0.1:0").unwrap();
            let e = endpoint(&format!("http://{}/v1/", listener.local_addr().unwrap()));
            let credentials = test_credentials(&e, session);
            let server = thread::spawn(move || {
                let (mut socket, _) = listener.accept().unwrap(); socket.set_read_timeout(Some(Duration::from_secs(3))).unwrap();
                let mut buffer = [0; 8192]; let n = socket.read(&mut buffer).unwrap();
                let headers = String::from_utf8_lossy(&buffer[..n]).to_lowercase();
                assert!(headers.starts_with("post /v1/responses ")); assert!(headers.contains("authorization: bearer dummy-bound-key"));
                let body = "data: {\"type\":\"response.completed\"}\n\n";
                write!(socket, "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nContent-Length: {}\r\nConnection: close\r\n\r\n{}", body.len(), body).unwrap();
            });
            let mut events = vec![];
            stream_authenticated(&e, &request(), &credentials, |_| Some("dummy-bound-key".into()), CancellationToken::new(), |event| {
                events.push(serde_json::to_string(&event).unwrap()); Ok(())
            }).await.unwrap();
            server.join().unwrap(); assert!(!events.join("").contains("dummy-bound-key"));
        }
    }
    #[tokio::test]
    async fn both_credential_sources_reject_wrong_origin_path_endpoint_and_key_before_dispatch() {
        for session in [false, true] {
            let listener = TcpListener::bind("127.0.0.1:0").unwrap(); listener.set_nonblocking(true).unwrap();
            let e = endpoint(&format!("http://{}/v1/", listener.local_addr().unwrap()));
            let credentials = test_credentials(&e, session);
            for case in 0..4 {
                let mut r = request(); let mut bound = e.clone();
                match case { 0 => r.path = "https://other.invalid/responses".into(), 1 => r.endpoint_id = "other".into(),
                    2 => r.api_key_ref = "other".into(), _ => bound.allowed_origins = vec!["https://other.invalid".into()] }
                let error = stream_authenticated(&bound, &r, &credentials, |_| panic!("Binding must precede credential retrieval"), CancellationToken::new(), |_| Ok(())).await.unwrap_err();
                assert_eq!(error.code, "DESTINATION_DENIED");
            }
            assert_eq!(listener.accept().unwrap_err().kind(), std::io::ErrorKind::WouldBlock);
        }
    }
    #[tokio::test]
    async fn both_credential_sources_refuse_same_origin_and_cross_origin_redirects() {
        for session in [false, true] { for same_origin in [false, true] {
            let sink = TcpListener::bind("127.0.0.1:0").unwrap(); sink.set_nonblocking(true).unwrap();
            let listener = TcpListener::bind("127.0.0.1:0").unwrap();
            let e = endpoint(&format!("http://{}/v1/", listener.local_addr().unwrap()));
            let credentials = test_credentials(&e, session);
            let location = if same_origin { "/redirect-sink".into() } else { format!("http://{}/steal", sink.local_addr().unwrap()) };
            let server = thread::spawn(move || {
                let (mut socket, _) = listener.accept().unwrap(); socket.set_read_timeout(Some(Duration::from_secs(3))).unwrap();
                let mut buffer = [0; 8192]; let n = socket.read(&mut buffer).unwrap();
                assert!(String::from_utf8_lossy(&buffer[..n]).to_lowercase().contains("authorization: bearer dummy-bound-key"));
                write!(socket, "HTTP/1.1 307 Temporary Redirect\r\nLocation: {location}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n").unwrap();
                socket.flush().unwrap(); listener.set_nonblocking(true).unwrap();
                listener
            });
            let error = stream_authenticated(&e, &request(), &credentials, |_| Some("dummy-bound-key".into()), CancellationToken::new(), |_| Ok(())).await.unwrap_err();
            assert_eq!(error.code, "DESTINATION_DENIED");
            let original = server.join().unwrap();
            assert_eq!(sink.accept().unwrap_err().kind(), std::io::ErrorKind::WouldBlock);
            assert_eq!(original.accept().unwrap_err().kind(), std::io::ErrorKind::WouldBlock);
        } }
    }

    fn endpoint(base: &str) -> Endpoint {
        Endpoint { id: "test".into(), configuration_id: "test".into(), base_url: base.into(), allowed_origins: vec![Url::parse(base).unwrap().origin().ascii_serialization()], api_key_ref: "test-key".into(), secret_env: "UNUSED_TEST_KEY".into(), model: "test-model".into(), streaming: true, tool_calls: true, structured_output: false, continuation: true }
    }
    fn request() -> NativeRequest {
        NativeRequest { request_id: "test-request".into(), endpoint_id: "test".into(), api_key_ref: "test-key".into(), path: "responses".into(), body: json!({"model":"test-model","stream":true,"store":false,"tools":[{"type":"function","name":"test"}]}) }
    }
    #[test]
    fn credential_binding_rejects_wrong_endpoint_origin_key_and_path() {
        let e = endpoint("https://api.openai.com/v1/");
        assert_eq!(e.validate_request(&request()).unwrap().as_str(), "https://api.openai.com/v1/responses");
        for path in ["https://evil.invalid/responses", "//evil.invalid", "../responses", "/responses", "responses?url=evil", "%2e%2e/responses"] {
            let mut r = request(); r.path = path.into(); assert!(e.validate_request(&r).is_err());
        }
        let mut r = request(); r.endpoint_id = "other".into(); assert!(e.validate_request(&r).is_err());
        r = request(); r.api_key_ref = "other".into(); assert!(e.validate_request(&r).is_err());
        let mut wrong = e; wrong.allowed_origins = vec!["https://other.invalid".into()]; assert!(wrong.validate_base().is_err());
    }
    #[test]
    fn hosted_tools_and_provider_history_are_not_exposed() {
        let e = endpoint("https://api.openai.com/v1/");
        let mut r = request(); r.body["tools"] = json!([{"type":"web_search"}]); assert!(e.validate_request(&r).is_err());
        r = request(); r.body["previous_response_id"] = json!("old"); assert!(e.validate_request(&r).is_err());
    }
    #[tokio::test]
    async fn native_http_streams_authorized_dummy_credential_without_disclosing_it() {
        let listener = TcpListener::bind("127.0.0.1:0").unwrap();
        let e = endpoint(&format!("http://{}/v1/", listener.local_addr().unwrap()));
        let server = thread::spawn(move || {
            let (mut socket, _) = listener.accept().unwrap(); let mut buffer = [0; 8192];
            let n = socket.read(&mut buffer).unwrap(); let request = String::from_utf8_lossy(&buffer[..n]).to_lowercase();
            assert!(request.contains("authorization: bearer dummy-native-test"));
            let body = "data: {\"type\":\"response.completed\"}\n\n";
            write!(socket, "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nContent-Length: {}\r\nConnection: close\r\n\r\n{}", body.len(), body).unwrap();
        });
        let mut bytes = vec![];
        stream(&e, &request(), "dummy-native-test", CancellationToken::new(), |event| { if let StreamEvent::Chunk { bytes: chunk } = event { bytes.extend(chunk); } Ok(()) }).await.unwrap();
        server.join().unwrap(); assert!(String::from_utf8(bytes).unwrap().contains("response.completed"));
    }
    #[tokio::test]
    async fn redirect_does_not_forward_credentials_to_other_origin() {
        let sink = TcpListener::bind("127.0.0.1:0").unwrap(); sink.set_nonblocking(true).unwrap();
        let sink_address = sink.local_addr().unwrap();
        let listener = TcpListener::bind("127.0.0.1:0").unwrap();
        let e = endpoint(&format!("http://{}/v1/", listener.local_addr().unwrap()));
        let server = thread::spawn(move || {
            let (mut socket, _) = listener.accept().unwrap(); let mut buffer = [0; 8192]; let _ = socket.read(&mut buffer);
            write!(socket, "HTTP/1.1 307 Temporary Redirect\r\nLocation: http://{sink_address}/steal\r\nContent-Length: 0\r\nConnection: close\r\n\r\n").unwrap();
        });
        let error = stream(&e, &request(), "dummy-native-test", CancellationToken::new(), |_| Ok(())).await.unwrap_err();
        assert_eq!(error.code, "DESTINATION_DENIED"); server.join().unwrap();
        assert_eq!(sink.accept().unwrap_err().kind(), std::io::ErrorKind::WouldBlock);
    }
    #[tokio::test]
    async fn cancellation_before_dispatch_makes_no_connection() {
        let listener = TcpListener::bind("127.0.0.1:0").unwrap(); listener.set_nonblocking(true).unwrap();
        let e = endpoint(&format!("http://{}/v1/", listener.local_addr().unwrap()));
        let token = CancellationToken::new(); token.cancel();
        let calls = Arc::new(AtomicUsize::new(0)); let count = calls.clone();
        let error = stream(&e, &request(), "dummy-native-test", token, |_| { count.fetch_add(1, Ordering::SeqCst); Ok(()) }).await.unwrap_err();
        assert_eq!(error.code, "CANCELLED"); assert_eq!(calls.load(Ordering::SeqCst), 0); assert!(listener.accept().is_err());
    }
    #[tokio::test]
    async fn cancellation_after_stream_begins_stops_further_reads() {
        let listener = TcpListener::bind("127.0.0.1:0").unwrap();
        let e = endpoint(&format!("http://{}/v1/", listener.local_addr().unwrap()));
        let server = thread::spawn(move || {
            let (mut socket, _) = listener.accept().unwrap();
            socket.set_read_timeout(Some(Duration::from_secs(2))).unwrap();
            let mut buffer = [0; 8192]; let _ = socket.read(&mut buffer);
            let body = "data: {}\n\n";
            write!(socket, "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n{:x}\r\n{}\r\n", body.len(), body).unwrap();
            socket.flush().unwrap();
            let _ = socket.read(&mut buffer);
        });
        let token = CancellationToken::new(); let cancel = token.clone(); let mut observed = false;
        let error = stream(&e, &request(), "dummy-native-test", token, |event| {
            if matches!(event, StreamEvent::Chunk { .. }) { observed = true; cancel.cancel(); } Ok(())
        }).await.unwrap_err();
        assert!(observed); assert_eq!(error.code, "CANCELLED"); server.join().unwrap();
    }
}
