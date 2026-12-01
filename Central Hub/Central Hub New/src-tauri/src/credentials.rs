use crate::network::Endpoint;
use serde::Serialize;
use std::sync::Mutex;
use zeroize::Zeroizing;

#[derive(Default)]
pub struct Credentials { session: Mutex<Option<Zeroizing<String>>> }

#[derive(Clone, Serialize, PartialEq, Debug)]
#[serde(rename_all = "snake_case")]
pub enum CredentialSource { Session, Environment, Unavailable }

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct CredentialStatus { pub available: bool, pub source: CredentialSource }

fn environment_name(name: &str) -> bool {
    let mut chars = name.chars();
    chars.next().is_some_and(|c| c.is_ascii_alphabetic() || c == '_')
        && chars.all(|c| c.is_ascii_alphanumeric() || c == '_')
}

impl Credentials {
    fn binding(endpoint: &Endpoint, api_key_ref: &str) -> Result<(), String> {
        endpoint.validate_base().map_err(|_| "CREDENTIAL_BINDING_DENIED")?;
        if endpoint.api_key_ref != api_key_ref { return Err("CREDENTIAL_BINDING_DENIED".into()); }
        Ok(())
    }

    pub fn set(&self, endpoint: &Endpoint, api_key_ref: &str, secret: String) -> Result<(), String> {
        Self::binding(endpoint, api_key_ref)?;
        let secret = Zeroizing::new(secret);
        if secret.is_empty() || secret.len() > 8192 || !secret.is_ascii() || secret.bytes().any(|c| c.is_ascii_whitespace() || c.is_ascii_control()) {
            return Err("INVALID_CREDENTIAL_INPUT".into());
        }
        *self.session.lock().map_err(|_| "CREDENTIAL_STATE_UNAVAILABLE")? = Some(secret);
        Ok(())
    }

    pub fn clear(&self, endpoint: &Endpoint, api_key_ref: &str) -> Result<(), String> {
        Self::binding(endpoint, api_key_ref)?;
        self.session.lock().map_err(|_| "CREDENTIAL_STATE_UNAVAILABLE")?.take();
        Ok(())
    }

    pub fn resolve(&self, endpoint: &Endpoint, api_key_ref: &str, environment: impl Fn(&str) -> Option<String>) -> Result<Option<Zeroizing<String>>, String> {
        Self::binding(endpoint, api_key_ref)?;
        if let Some(secret) = self.session.lock().map_err(|_| "CREDENTIAL_STATE_UNAVAILABLE")?.as_ref() {
            return Ok(Some(Zeroizing::new(secret.to_string())));
        }
        // A legacy config accidentally containing a key here is never treated as a value or returned.
        Ok(if environment_name(&endpoint.secret_env) { environment(&endpoint.secret_env).filter(|s| !s.trim().is_empty()).map(Zeroizing::new) } else { None })
    }

    pub fn status(&self, endpoint: &Endpoint, environment: impl Fn(&str) -> Option<String>) -> CredentialStatus {
        let source = if self.session.lock().is_ok_and(|s| s.is_some()) { CredentialSource::Session }
            else if environment_name(&endpoint.secret_env) && environment(&endpoint.secret_env).is_some_and(|s| !s.trim().is_empty()) { CredentialSource::Environment }
            else { CredentialSource::Unavailable };
        CredentialStatus { available: source != CredentialSource::Unavailable, source }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    fn endpoint() -> Endpoint {
        serde_json::from_value(serde_json::json!({"id":"test","configurationId":"test","baseUrl":"https://api.openai.com/v1/",
            "allowedOrigins":["https://api.openai.com"],"apiKeyRef":"key","secretEnv":"TEST_KEY","model":"test-model",
            "streaming":true,"toolCalls":true,"structuredOutput":false,"continuation":true})).unwrap()
    }
    #[test]
    fn session_override_never_appears_in_public_status_and_forget_restores_environment() {
        let e = endpoint(); let c = Credentials::default();
        let env = |_: &str| Some("dummy-environment".to_owned());
        assert_eq!(c.status(&e, env).source, CredentialSource::Environment);
        c.set(&e, "key", "dummy-session".into()).unwrap();
        assert_eq!(c.resolve(&e, "key", env).unwrap().as_deref().map(|s| s.as_str()), Some("dummy-session"));
        let public = serde_json::to_string(&c.status(&e, env)).unwrap();
        assert!(!public.contains("dummy")); assert!(public.contains("session"));
        c.clear(&e, "key").unwrap();
        assert_eq!(c.status(&e, env).source, CredentialSource::Environment);
        assert_eq!(c.resolve(&e, "key", env).unwrap().as_deref().map(|s| s.as_str()), Some("dummy-environment"));
        assert!(!c.status(&e, |_| None).available);
    }
    #[test]
    fn credential_lifetime_is_one_store_and_binding_is_checked_on_set_and_use() {
        let e = endpoint(); let c = Credentials::default();
        assert!(c.set(&e, "wrong", "dummy-session".into()).is_err());
        for value in ["", "has space", "has\nnewline"] { assert!(c.set(&e, "key", value.into()).is_err()); }
        c.set(&e, "key", "dummy-session".into()).unwrap();
        assert!(c.resolve(&e, "wrong", |_| None).is_err());
        assert!(!Credentials::default().status(&e, |_| None).available);
        c.clear(&e, "key").unwrap(); assert!(!c.status(&e, |_| None).available);
    }
    #[test]
    fn secret_env_is_a_name_and_never_an_inline_credential() {
        let mut e = endpoint(); e.secret_env = "sk-dummy-not-an-env-name".into();
        let c = Credentials::default();
        assert!(!c.status(&e, |_| panic!("Invalid name must not be looked up")).available);
        c.set(&e, "key", "dummy-session".into()).unwrap(); assert!(c.status(&e, |_| None).available);
    }
}
