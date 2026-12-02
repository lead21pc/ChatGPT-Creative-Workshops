"""Single-writer receipts and conservative, execution-independent recovery parsing."""
import json
import os
from pathlib import Path
import re
import uuid

from .common import Redactor, RevampError, bounded_path, digest, json_bytes, now, strict_json, verify_open_file


class RecordingError(RevampError):
    def __init__(self):
        super().__init__("RECORDING_FAILED", "Không ghi được bằng chứng; dừng mọi lời gọi tiếp theo")


class RunWriter:
    def __init__(self, data_root, redactor=None, capture_limit=262144, total_capture_limit=8388608):
        self.redactor = redactor or Redactor()
        self.run_id = uuid.uuid4().hex
        self.path = Path(data_root).resolve() / "runs" / self.run_id
        self.failed, self.seq, self.artifact_count, self.captured = False, 0, 0, 0
        self.capture_limit, self.total_capture_limit = capture_limit, total_capture_limit
        self.metadata = {"format_version": 1, "run_id": self.run_id, "started_at": now(), "status": "running"}
        try:
            self.path.mkdir(parents=True, exist_ok=False)
            (self.path / "artifacts").mkdir()
            self._metadata()
            self.emit("run_started", self.metadata)
        except OSError as exc:
            self.failed = True
            raise RecordingError() from exc

    def _guard(self):
        if self.failed:
            raise RecordingError()

    def _write(self, path, data, append=False):
        # Kept as a small seam for fault injection; not a general fault framework.
        with path.open("ab" if append else "wb") as stream:
            stream.write(data)
            stream.flush()
            os.fsync(stream.fileno())

    def _metadata(self):
        temporary = self.path / "metadata.json.tmp"
        self._write(temporary, json_bytes(self.redactor.clean(self.metadata)))
        temporary.replace(self.path / "metadata.json")

    def emit(self, event_type, payload=None, attempt_id=None):
        self._guard()
        event = {"format_version": 1, "seq": self.seq + 1, "timestamp": now(),
                 "event_type": event_type, "payload": self.redactor.clean(payload or {})}
        if attempt_id:
            event["attempt_id"] = attempt_id
        try:
            self._write(self.path / "events.jsonl", json_bytes(event) + b"\n", append=True)
            self.seq += 1
        except OSError as exc:
            self.failed = True
            raise RecordingError() from exc
        return event

    def capture(self, value, transformed=False):
        self._guard()
        raw = json_bytes(value)
        clean = json_bytes(self.redactor.clean(value))
        states = []
        if clean != raw:
            states.append("REDACTED_CAPTURE")
        if transformed:
            states.append("TRANSFORMED_CAPTURE")
        available = max(0, min(self.capture_limit, self.total_capture_limit - self.captured))
        stored = clean[:available]
        if len(stored) < len(clean):
            # JSON artifact can be a partial byte capture; consumers must use the state.
            states.insert(0, "TRUNCATED_CAPTURE")
        if not states:
            states = ["FULL_CAPTURE"]
        self.artifact_count += 1
        relative = f"artifacts/{self.artifact_count:05d}.json"
        try:
            temporary = self.path / (relative + ".tmp")
            self._write(temporary, stored)
            temporary.replace(self.path / relative)
        except OSError as exc:
            self.failed = True
            raise RecordingError() from exc
        self.captured += len(stored)
        return {"artifact_id": f"a{self.artifact_count}", "relative_path": relative,
                "observed_size": len(raw), "filtered_size": len(clean), "size": len(stored),
                "sha256": digest(stored), "capture_state": states[0], "capture_states": states,
                "reason": "capture-size limit" if "TRUNCATED_CAPTURE" in states else None}

    def finish(self, status, **details):
        self._guard()
        self.metadata.update(status=status, ended_at=now(), **details)
        try:
            # Metadata is only an index: a crash before the terminal event cannot prove success.
            self._metadata()
        except OSError as exc:
            self.failed = True
            raise RecordingError() from exc
        self.emit("run_completed" if status == "completed" else "run_failed", details)


def run_path(data_root, run_id):
    if not isinstance(run_id, str) or not re.fullmatch(r"[0-9a-f]{32}", run_id):
        raise RevampError("INVALID_SCOPE", "Run ID không hợp lệ")
    return bounded_path(Path(data_root) / "runs", run_id)


def artifact_bytes(root, reference):
    relative = reference["relative_path"]
    if not relative.startswith("artifacts/"):
        raise ValueError("artifact outside artifact directory")
    path = bounded_path(root, relative)
    with path.open("rb") as stream:
        verify_open_file(stream, root)
        data = stream.read(16777217)
    if len(data) > 16777216 or len(data) != reference["size"] or digest(data) != reference["sha256"]:
        raise ValueError("artifact size/hash mismatch")
    return data


def references_in(value):
    if isinstance(value, dict):
        if {"relative_path", "sha256", "size", "capture_state"} <= value.keys():
            yield value
        else:
            for child in value.values():
                yield from references_in(child)
    elif isinstance(value, list):
        for child in value:
            yield from references_in(child)


def inspect_record(data_root, run_id):
    root = run_path(data_root, run_id)
    issues, events, references = [], [], []
    metadata = {}
    try:
        path = bounded_path(root, "metadata.json")
        with path.open("rb") as stream:
            verify_open_file(stream, root)
            metadata = strict_json(stream.read(1048577).decode("utf-8"))
        if not isinstance(metadata, dict):
            raise ValueError("metadata is not an object")
    except (OSError, ValueError, RevampError) as exc:
        issues.append({"kind": "metadata_invalid", "detail": str(exc)})
        metadata = {}
    try:
        path = bounded_path(root, "events.jsonl")
        with path.open("rb") as stream:
            verify_open_file(stream, root)
            raw = stream.read(16777217)
        if len(raw) > 16777216:
            issues.append({"kind": "event_log_size_limit"})
            raw = raw[:16777216]
        expected_seq = 1
        for number, line in enumerate(raw.splitlines(keepends=True), 1):
            try:
                if not line.endswith(b"\n"):
                    raise ValueError("incomplete line")
                event = strict_json(line.decode("utf-8"))
                if (not isinstance(event, dict) or event.get("format_version") != 1
                        or type(event.get("seq")) is not int or not isinstance(event.get("payload"), dict)
                        or not isinstance(event.get("timestamp"), str)
                        or not isinstance(event.get("event_type"), str)):
                    raise ValueError("invalid event envelope")
                if event["seq"] != expected_seq:
                    issues.append({"kind": "sequence_gap", "line": number,
                                   "expected": expected_seq, "observed": event["seq"]})
                expected_seq = event["seq"] + 1
                events.append(event)
            except (ValueError, UnicodeError) as exc:
                issues.append({"kind": "corrupt_record", "line": number, "detail": str(exc)})
    except (OSError, RevampError) as exc:
        issues.append({"kind": "events_unreadable", "detail": str(exc)})
    pending = {}
    for event in events:
        kind, aid = event["event_type"], event.get("attempt_id")
        if kind in ("model_attempt_created", "capability_attempt_created"):
            if not aid or aid in pending:
                issues.append({"kind": "attempt_id_invalid", "seq": event["seq"]})
            pending[aid] = "EXECUTION_UNKNOWN"
        if kind in ("model_result_received", "model_result_failed", "capability_result_received"):
            if not aid or aid not in pending:
                issues.append({"kind": "uncorrelated_result", "seq": event["seq"]})
            pending.pop(aid, None)
        for reference in references_in(event["payload"]):
            references.append(reference)
            try:
                artifact_bytes(root, reference)
            except (OSError, ValueError, KeyError, RevampError) as exc:
                issues.append({"kind": "artifact_invalid", "seq": event["seq"], "detail": str(exc)})
    terminal = events[-1]["event_type"] if events else None
    if not events or events[0]["event_type"] != "run_started":
        issues.append({"kind": "missing_run_started"})
    if pending:
        issues.append({"kind": "unresolved_attempts", "attempt_ids": list(pending)})
    if terminal == "run_completed":
        final_results = [event["payload"].get("result", {}) for event in events
                         if event["event_type"] == "model_result_validated"]
        if (not final_results or final_results[-1].get("type") != "final"
                or final_results[-1].get("content") != events[-1]["payload"].get("final")):
            issues.append({"kind": "missing_validated_final"})
        if not any(event["event_type"] == "semantic_loaded"
                   and event["payload"].get("source", {}).get("path") == "SKILL.md" for event in events):
            issues.append({"kind": "missing_semantic_core_evidence"})
    inferred = "completed" if terminal == "run_completed" and not issues else (
        "failed" if terminal == "run_failed" and not issues else "UNKNOWN")
    conflict = bool(metadata.get("status") and metadata["status"] != inferred)
    return {"run_id": run_id, "state": inferred, "metadata": metadata,
            "metadata_conflict": conflict, "issues": issues, "events": events,
            "unresolved_attempts": pending, "artifacts": references}
