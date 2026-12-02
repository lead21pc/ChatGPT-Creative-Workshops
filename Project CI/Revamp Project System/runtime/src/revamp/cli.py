"""Parse recovery commands before importing execution code."""
import argparse
import json
import os
from pathlib import Path
import sys

from .common import Redactor, RevampError


def main(argv=None):
    parser = argparse.ArgumentParser(description="Revamp Runtime M1")
    parser.add_argument("--data-root", required=True, type=Path)
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("doctor")
    inspect = commands.add_parser("inspect")
    inspect.add_argument("run_id")
    export = commands.add_parser("export-debug")
    export.add_argument("run_id")
    export.add_argument("--output", required=True, type=Path)
    execute = commands.add_parser("run")
    execute.add_argument("--model", required=True)
    execute.add_argument("--target-root", required=True, type=Path)
    execute.add_argument("--request", required=True)
    execute.add_argument("--region", action="append", default=None,
                         help="Vùng đọc tương đối được user/host cấp; mặc định toàn target root")
    execute.add_argument("--authority-source", choices=("user", "host"), required=True)
    execute.add_argument("--reference", action="append", default=[],
                         choices=("history", "architecture", "verification", "handoff"))
    execute.add_argument("--max-model-turns", type=int, default=6)
    execute.add_argument("--max-capability-calls", type=int, default=5)
    execute.add_argument("--timeout", type=float, default=120)
    execute.add_argument("--capture-limit", type=int, default=262144)
    execute.add_argument("--max-output-tokens", type=int, default=2048)
    args = parser.parse_args(argv)
    redactor = Redactor((os.environ.get("OPENAI_API_KEY", ""),))
    try:
        if args.command in ("doctor", "inspect", "export-debug"):
            from . import recovery
            if args.command == "doctor":
                result = recovery.doctor(args.data_root)
            elif args.command == "inspect":
                result = recovery.inspect(args.data_root, args.run_id)
            else:
                result = recovery.export_debug(args.data_root, args.run_id, args.output)
        else:
            from .core import Limits, run
            from .model import ResponsesAdapter
            from .target import AuthorityGrant, TextRoot
            model = ResponsesAdapter(args.model, os.environ.get("OPENAI_API_KEY", ""), args.max_output_tokens)
            target = TextRoot(args.target_root)
            grants = (AuthorityGrant("MODEL_CALL", "openai", (args.model,), args.authority_source),
                      AuthorityGrant("READ_TARGET", target.target_id, tuple(args.region or ["."]), args.authority_source))
            limits = Limits(args.max_model_turns, args.max_capability_calls, args.timeout, args.capture_limit)
            result = run(args.request, model, target, grants, args.data_root, limits=limits, references=args.reference)
        print(json.dumps(redactor.clean(result), ensure_ascii=False, indent=2))
        return 0 if result.get("status", "completed") == "completed" else 1
    except (RevampError, OSError, ValueError) as exc:
        result = {"status": "failed", "code": getattr(exc, "code", "LOCAL_CONFIGURATION_FAILED"),
                  "detail": redactor.text(str(exc))}
        print(json.dumps(result, ensure_ascii=False), file=sys.stderr)
        return 1
