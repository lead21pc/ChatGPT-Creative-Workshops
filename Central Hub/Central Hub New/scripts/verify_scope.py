"""Read-only comparison against the pre-implementation file inventory."""
import hashlib
import json
import os
from pathlib import Path
import subprocess

target = Path(__file__).resolve().parents[1]
repo = target.parent.parent
baseline = json.loads((target / 'verification/baseline.json').read_text(encoding='utf-8'))
paths = subprocess.check_output(['git', 'ls-files', '--cached', '--others', '--exclude-standard', '-z'], cwd=repo).decode('utf-8').split('\0')
current = {rel: hashlib.sha256((repo / rel).read_bytes()).hexdigest()
           for rel in paths if rel and not rel.startswith('Central Hub/Central Hub New/') and (repo / rel).is_file()}
hub_current = {}
for directory, directories, filenames in os.walk(target.parent):
    directories[:] = [name for name in directories if Path(directory) / name != target]
    for name in filenames:
        p = Path(directory) / name
        hub_current[p.relative_to(target.parent).as_posix()] = hashlib.sha256(p.read_bytes()).hexdigest()
changes = sorted(rel for rel in baseline['files'].keys() | current.keys() if baseline['files'].get(rel) != current.get(rel))
hub_changes = sorted(rel for rel in baseline['hub_files_including_ignored'].keys() | hub_current.keys()
                     if baseline['hub_files_including_ignored'].get(rel) != hub_current.get(rel))
head = subprocess.check_output(['git', 'rev-parse', 'HEAD'], cwd=repo).decode().strip()
result = {'outside_target_changes': changes, 'existing_hub_changes_including_ignored': hub_changes,
          'head_unchanged': head == baseline['head'], 'checked_repository_files': len(current), 'checked_existing_hub_files': len(hub_current)}
print(json.dumps(result, indent=2))
raise SystemExit(1 if changes or hub_changes or head != baseline['head'] else 0)
