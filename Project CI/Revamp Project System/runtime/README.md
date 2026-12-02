# Revamp Runtime M1

Runtime Python 3.11 chỉ đọc: nạp gói semantic được ghim, gọi trực tiếp Responses API,
kiểm JSON, áp quyền tại Gate rồi mới đọc target. Core sở hữu mọi lượt model tiếp theo.
Không dùng Codex CLI, Agents SDK, function calling hoặc công cụ của provider.

## Chạy tại source checkout

Từ thư mục `runtime/`, dùng interpreter Python 3.11:

```powershell
$env:PYTHONPATH = (Resolve-Path 'src').Path
python -X utf8 -B -m unittest discover -s tests -p 'test_*.py' -v
```

Không cần cài package để chạy tại checkout. `pyproject.toml` cung cấp console entry
`revamp` khi người dùng chủ động cài package. Runtime không có dependency ngoài;
setuptools chỉ dùng cho đóng gói. Bộ test baseline Revamp bên ngoài vẫn dùng PyYAML.
Source distribution được kiểm bằng `python -m build --sdist --no-isolation`;
build wheel cần công cụ build `wheel` trong môi trường build. Không cần công cụ đó
để chạy runtime hoặc recovery từ checkout.

## Cấu hình và chạy một yêu cầu

Credential lấy từ `OPENAI_API_KEY` đã được cung cấp bên ngoài. Không đặt key trong
repository. Model ID là tham số bắt buộc, không có mặc định hoặc fallback.
Ví dụ dưới đây dùng các biến đã được người chạy thiết lập, không tự chọn model.

```powershell
python -X utf8 -B -m revamp --data-root "$env:TEMP\revamp-data" run `
  --model "$env:REVAMP_MODEL" `
  --target-root (Resolve-Path 'tests/fixtures').Path `
  --authority-source user `
  --request 'Chỉ đọc notes.txt và báo mã fixture được ghi trong đó.'
```

Người/host gọi CLI là nguồn cấp quyền đáng tin cậy. `--authority-source` ghi
provenance; nó không xác thực người dùng từ xa. Model không có khả năng gọi CLI.
`--region docs` thu hẹp quyền đọc tới vùng tương đối đó; có thể lặp lại. Không có
quyền ghi target, shell, Git, web research, MCP, plugin hoặc subagent.

Các giới hạn: `--max-model-turns`, `--max-capability-calls`, `--timeout`,
`--capture-limit`, `--max-output-tokens`. HTTP không tự retry hoặc theo redirect.
Production endpoint cố định là `https://api.openai.com/v1/responses`.
Endpoint loopback chỉ có constructor nội bộ cho test, không có CLI option.

## Nguồn semantic và tham chiếu có điều kiện

Năm tài nguyên nguyên byte nằm trong `src/revamp/resources/semantic/`.
`manifest.json` ghi HEAD, đường canonical, đường đóng gói, kích thước và SHA-256.
Runtime không tìm repository hoặc bản mới nhất. Hash được kiểm khi nạp tài nguyên.

Host chọn reference theo phụ thuộc thật của tác vụ qua `--reference architecture`,
`history`, `verification` hoặc `handoff`; không dùng keyword để đoán thao tác.
Core luôn nạp SKILL, không tự nạp History. Reference được yêu cầu mà thiếu/sai hash
chặn run phụ thuộc nó; run không cần reference vẫn hoạt động. Nếu model cần thêm
nguồn chưa được host cung cấp và capability hiện tại không đáp ứng, nó phải báo
gap thay vì giả vờ đã nạp. M1 không bổ sung router ngữ nghĩa tự động.

## Hồ sơ và recovery

Data root do người chạy chọn, nằm ngoài target và package source. Mỗi run có
`runs/<run-id>/metadata.json`, `events.jsonl` và `artifacts/`.
Metadata là index; chuỗi sự kiện cùng artifact được kiểm mới hỗ trợ trạng thái.
Intent không chứng minh gửi; HTTP attempt không chứng minh provider đã thực thi.

```powershell
python -X utf8 -B -m revamp --data-root "$env:TEMP\revamp-data" doctor
python -X utf8 -B -m revamp --data-root "$env:TEMP\revamp-data" inspect $runId
python -X utf8 -B -m revamp --data-root "$env:TEMP\revamp-data" export-debug $runId `
  --output "$env:TEMP\revamp-debug-$runId"
```

Đích export phải chưa tồn tại. Ba lệnh không import Core hoặc adapter implementation,
không gọi API và không tự sửa hồ sơ. `doctor` kiểm key theo hiện diện, không in giá trị.
Log hỏng vẫn cho xem các event nguyên vẹn nhưng không suy thành công qua evidence gap.

Known credential fields, authentication lines và các giá trị secret đã biết được lọc
trước persistence. Runtime không nhận diện mọi secret tùy ý trong văn bản. Chỉ đưa
target được phép gửi cho provider vào root. Capture được ghi rõ FULL/REDACTED/
TRANSFORMED/TRUNCATED; bản bị cắt không phải full context. Provider-internal context
không quan sát được không thuộc tuyên bố capture. Export kiểm hash artifact và không
đọc symlink hoặc đường thoát run root.

## Kiểm chứng và giới hạn

Bộ test dùng HTTP loopback thật với response giả, gồm hai lượt model, Gate, scope,
symlink/junction, HTTP/network failure, redaction, lỗi ghi, process crash và recovery.
Loopback là STATIC/local integration, không phải LIVE HARNESS.

M1 chỉ hướng tới PROCESS-CRASH RECOVERABLE. Có `fsync` không tự chứng minh chịu mất điện.
Không có qualification M2, không chứng minh model tuân thủ semantics trong hội thoại dài,
không thay baseline Project hiện hành và không tự tiếp tục sang milestone khác.

Hợp đồng API được đối chiếu ngày 2026-12-03:

- [Responses create](https://developers.openai.com/api/reference/resources/responses/methods/create)
- [Structured Outputs](https://developers.openai.com/api/docs/guides/structured-outputs)

Request dùng `tools=[]`, `tool_choice="none"`, `text.format` với JSON Schema strict,
`store=false`, `stream=false` và model tường minh. Không dùng `previous_response_id`.
Core vẫn kiểm tổ hợp field; refusal, output item lạ và response chưa hoàn tất đều bị từ chối.
