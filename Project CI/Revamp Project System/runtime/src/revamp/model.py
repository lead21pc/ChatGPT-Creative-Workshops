"""Direct, non-streaming Responses API; one HTTP attempt, no provider tool loop."""
import http.client
import json
import socket
import threading
import time
from urllib import parse

from .common import RevampError, json_bytes, strict_json

ENDPOINT = "https://api.openai.com/v1/responses"
SCHEMA = {
    "type": "object", "properties": {
        "type": {"type": "string", "enum": ["final", "capability_request"]},
        "content": {"type": ["string", "null"]},
        "capability": {"type": ["string", "null"], "enum": ["READ_TARGET", None]},
        "operation": {"type": ["string", "null"], "enum": ["LIST_RESOURCE", "READ_RESOURCE", None]},
        "path": {"type": ["string", "null"]}},
    "required": ["type", "content", "capability", "operation", "path"],
    "additionalProperties": False,
}


def validate_result(value):
    if not isinstance(value, dict) or set(value) != set(SCHEMA["required"]):
        raise RevampError("MODEL_RESULT_INVALID", "ModelResult có field thiếu hoặc thừa")
    if value["type"] == "final":
        if not isinstance(value["content"], str) or not value["content"].strip() or any(
                value[key] is not None for key in ("capability", "operation", "path")):
            raise RevampError("MODEL_RESULT_INVALID", "FINAL có tổ hợp field không hợp lệ")
    elif value["type"] == "capability_request":
        if (value["content"] is not None or value["capability"] != "READ_TARGET"
                or value["operation"] not in ("LIST_RESOURCE", "READ_RESOURCE")
                or not isinstance(value["path"], str) or not value["path"].strip()):
            raise RevampError("MODEL_RESULT_INVALID", "CAPABILITY_REQUEST không hợp lệ")
    else:
        raise RevampError("MODEL_RESULT_INVALID", "Loại ModelResult không hợp lệ")
    return value


def parse_response(response):
    if (not isinstance(response, dict) or response.get("status") != "completed"
            or response.get("error") or response.get("incomplete_details")
            or response.get("tools") or response.get("tool_choice", "none") != "none"):
        raise RevampError("MODEL_RESULT_INVALID", "Response chưa hoàn tất hoặc chứa tool ngoài contract")
    output = response.get("output")
    if not isinstance(output, list):
        raise RevampError("MODEL_RESULT_INVALID", "Response thiếu output")
    messages = []
    for item in output:
        if not isinstance(item, dict):
            raise RevampError("MODEL_RESULT_INVALID", "Output item không hợp lệ")
        if item.get("type") == "reasoning":
            # Reasoning is passive provider data, never a callable tool or replay state.
            continue
        if (item.get("type") != "message" or item.get("role") != "assistant"
                or item.get("status") != "completed" or not isinstance(item.get("content"), list)):
            raise RevampError("MODEL_RESULT_INVALID", "Output item nằm ngoài contract")
        content = item["content"]
        if (len(content) != 1 or not isinstance(content[0], dict)
                or content[0].get("type") != "output_text" or not isinstance(content[0].get("text"), str)):
            raise RevampError("MODEL_RESULT_INVALID", "Output chứa refusal hoặc nội dung không hợp lệ")
        messages.append(content[0]["text"])
    if len(messages) != 1:
        raise RevampError("MODEL_RESULT_INVALID", "Response phải có đúng một ModelResult")
    try:
        return validate_result(strict_json(messages[0]))
    except (ValueError, TypeError) as exc:
        raise RevampError("MODEL_RESULT_INVALID", "Không parse được JSON của model") from exc


class ResponsesAdapter:
    def __init__(self, model, api_key, max_output_tokens=2048, response_limit=2097152):
        if not isinstance(model, str) or not model.strip():
            raise RevampError("MODEL_PROFILE_UNAVAILABLE", "Model ID phải được cung cấp tường minh")
        if type(max_output_tokens) is not int or max_output_tokens < 1 or response_limit < 1:
            raise ValueError("invalid model limits")
        self.model, self._key = model, api_key
        self.max_output_tokens, self.response_limit = max_output_tokens, response_limit
        self._endpoint = ENDPOINT

    @classmethod
    def _loopback_for_tests(cls, model, api_key, endpoint, **kwargs):
        url = parse.urlsplit(endpoint)
        if (url.scheme != "http" or url.hostname not in ("127.0.0.1", "::1")
                or url.username or url.password or url.query or url.fragment or url.path != "/v1/responses"):
            raise ValueError("test endpoint must be a literal loopback /v1/responses URL")
        adapter = cls(model, api_key, **kwargs)
        adapter._endpoint = endpoint
        return adapter

    def payload(self, instructions, messages):
        return {"model": self.model, "instructions": instructions, "input": messages,
                "tools": [], "tool_choice": "none", "store": False, "stream": False,
                "max_output_tokens": self.max_output_tokens,
                "text": {"format": {"type": "json_schema", "name": "revamp_model_result",
                                     "strict": True, "schema": SCHEMA}}}

    def send(self, payload, timeout, observe):
        if not self._key:
            raise RevampError("MODEL_PROFILE_UNAVAILABLE", "OPENAI_API_KEY chưa có", "NOT_ATTEMPTED")
        # Enforce isolation again at the transport boundary, not only during construction.
        if (payload.get("model") != self.model or payload.get("tools") != []
                or payload.get("tool_choice") != "none" or payload.get("stream") is not False
                or payload.get("text", {}).get("format", {}).get("schema") != SCHEMA
                or payload.get("text", {}).get("format", {}).get("strict") is not True
                or "previous_response_id" in payload or "conversation" in payload):
            raise RevampError("MODEL_RESULT_INVALID", "Request vi phạm contract cách ly API", "NOT_ATTEMPTED")
        url = parse.urlsplit(self._endpoint)
        connection_type = http.client.HTTPSConnection if url.scheme == "https" else http.client.HTTPConnection
        connection = connection_type(url.hostname, url.port, timeout=timeout)
        deadline = time.monotonic() + timeout
        expired = threading.Event()
        timer = None
        status = None
        observe("http_request_attempted", {"boundary": "Runtime -> HTTP transport", "method": "POST",
                                          "endpoint": self._endpoint})
        try:
            connection.connect()
            remaining = deadline - time.monotonic()
            if remaining <= 0:
                raise TimeoutError()
            connected_socket = connection.sock
            connected_socket.settimeout(remaining)

            def abort_at_deadline():
                expired.set()
                try:
                    # Interrupt header/body reads even when the peer keeps sending small chunks.
                    connected_socket.shutdown(socket.SHUT_RDWR)
                except OSError:
                    pass

            timer = threading.Timer(remaining, abort_at_deadline)
            timer.daemon = True
            timer.start()
            connection.request("POST", url.path, body=json_bytes(payload),
                               headers={"Authorization": f"Bearer {self._key}", "Content-Type": "application/json"})
            response = connection.getresponse()
            status = response.status
            observe("http_response_observed", {"status_code": status})
            data = response.read(self.response_limit + 1)
            if expired.is_set() or time.monotonic() >= deadline:
                raise TimeoutError()
            if not 200 <= status < 300:
                body = data[:65536].decode("utf-8", errors="replace")
                code = "MODEL_PROFILE_UNAVAILABLE" if status in (401, 403, 404) else "API_REQUEST_FAILED"
                try:
                    provider_code = strict_json(body).get("error", {}).get("code")
                    if provider_code in ("model_not_found", "unsupported_model", "model_not_supported",
                                         "unsupported_response_format"):
                        code = "MODEL_PROFILE_UNAVAILABLE"
                except (ValueError, AttributeError):
                    pass
                raise RevampError(code, f"HTTP {status}: {body}")
            if len(data) > self.response_limit:
                raise RevampError("MODEL_RESULT_INVALID", "Response vượt giới hạn byte")
        except (socket.timeout, TimeoutError, OSError, http.client.HTTPException) as exc:
            if status is not None and not 200 <= status < 300:
                code = "MODEL_PROFILE_UNAVAILABLE" if status in (401, 403, 404) else "API_REQUEST_FAILED"
                raise RevampError(code, f"HTTP {status}: error body không hoàn chỉnh") from exc
            raise RevampError("EXECUTION_UNKNOWN", "Không quan sát được HTTP response hoàn chỉnh",
                              "EXECUTION_UNKNOWN") from exc
        finally:
            if timer:
                timer.cancel()
                timer.join()
            connection.close()
        try:
            return strict_json(data.decode("utf-8"))
        except (ValueError, UnicodeError) as exc:
            raise RevampError("MODEL_RESULT_INVALID", "HTTP body không phải JSON UTF-8 hợp lệ") from exc
