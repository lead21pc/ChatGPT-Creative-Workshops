<p align="center">
  <img src="docs/assets/brand/logo-v1.svg" width="160" height="160" alt="Logo ChatGPT Creative Workshops">
</p>

# ChatGPT Creative Workshops

**Monorepo cá nhân cho năm dự án fiction/worldbuilding độc lập, bộ điều khiển LLM dạng Markdown/YAML (`CI` = Custom Instructions), skill portable cho agent và các ứng dụng desktop workbench nội bộ.**

[![Mixed licensing](https://img.shields.io/badge/licensing-mixed-263345)](LICENSE)
[![Revamp Project System 3.1.1](https://img.shields.io/badge/Revamp_Project_System-3.1.1-263345)](https://github.com/lead21pc/ChatGPT-Creative-Workshops/releases/tag/revamp-project-system-v3.1.1)
[![Central Hub ChatGPT Project 2.1](https://img.shields.io/badge/Central_Hub_Project-2.1-263345)](https://github.com/lead21pc/ChatGPT-Creative-Workshops/releases/tag/central-hub-chatgpt-project-v2.1)
[![FTH Control Pack 0.1.0](https://img.shields.io/badge/FTH_Control_Pack-0.1.0-D89C3D)](https://github.com/lead21pc/ChatGPT-Creative-Workshops/releases/tag/fth-control-pack-v0.1.0)
[![Central Hub Architecture Pack 0.1.0](https://img.shields.io/badge/Central_Hub_Architecture_Pack-0.1.0-263345)](https://github.com/lead21pc/ChatGPT-Creative-Workshops/releases/tag/central-hub-architecture-pack-v0.1.0)

**Ngôn ngữ:** [English](README.md) · Tiếng Việt

[Repo tách riêng](#repo-đã-tách-riêng-và-công-cụ-đồng-hành) · [Công cụ & workbench](#công-cụ-và-workbench-đang-hoạt-động) · [Năm dự án chính](#năm-dự-án-chính) · [Cài đặt skill](#cài-đặt-skill) · [Bản phát hành](#bản-phát-hành-đóng-gói) · [Cấu trúc repo](#cấu-trúc-repository) · [Kiểm tra cục bộ](#kiểm-tra-và-build-cục-bộ) · [Tài liệu nền](SYSTEM_CONTEXT.md)

**Bản quyền:** Mã nguồn, công cụ, skill và hạ tầng kỹ thuật áp dụng giấy phép [MIT](LICENSES/MIT.txt) theo mặc định; các thế giới hư cấu, hệ thống sáng tác, nhân vật và lore thuộc quyền sở hữu riêng của tác giả (All Rights Reserved) trừ khi có ghi chú khác. Các repository tách riêng và gói phát hành tuân theo giấy phép riêng của từng gói. Xem [chính sách bản quyền](LICENSE).

---

## Tổng quan

Repository này bắt đầu từ việc quản lý phiên bản ChatGPT Custom Instructions và hiện là monorepo làm việc gồm ba nhóm chính:

1. **Năm dự án chính độc lập** (`FTH`, `C2`, `Fanfiction Engine`, `LitRPG Engine`, `FWE`) với nguồn lore cục bộ, bộ định tuyến nguồn (Router) và công cụ kiểm tra tính nhất quán.
2. **Hai công cụ dùng chung** (`Central Hub` và `Revamp Project System`), công cụ ảnh độc lập (`Image Transcendent`), cùng bộ skill tái sử dụng cho các CLI agent (`skills/` và `codex-workflows/`).
3. **Các ứng dụng desktop workbench & harness nội bộ** (`Office Sụite/.FthHost`, `Project CI/Revamp Next/`) và bản gốc trước khi tách của một số công cụ đã chuyển sang repository độc lập.

Đây là dự án cá nhân độc lập, không phải dự án chính thức của OpenAI. Tệp nằm trong Git không tự động cài đặt hay kích hoạt trên ChatGPT hoặc agent cục bộ.

---

## Repo đã tách riêng và công cụ đồng hành

Các dự án đã tách khỏi monorepo này đang được phát triển tích cực tại repository riêng. Không dùng bản gốc đóng băng trong monorepo này làm nguồn phát triển chính.

| Đường dẫn trong repo này | Quan hệ | Repository độc lập hiện hành | Trạng thái |
| --- | --- | --- | --- |
| [Central-Hub-App/](Central-Hub-App/README.md) | **Bản gốc đóng băng trước khi tách** (`2026-12-11`, `a04fee7`) | [lead21pc/central-hub](https://github.com/lead21pc/central-hub) | **Đã tách & đang phát triển** — Ứng dụng desktop Tauri + React (`v1.0.1`, MPL-2.0, đã bổ sung CI, chặn SSRF/IPv6, cô lập tiến trình CLI và giới hạn tăng trưởng payload sau khi tách). |
| [codex-workflows/](codex-workflows/) | Bộ skill nội bộ (11 skill) | [lead21pc/codex-workflow-skills](https://github.com/lead21pc/codex-workflow-skills) | **Bản công khai (`v1.0.0`, `2026-09-25`)** — 6 skill Codex tiếng Anh dùng chung. Monorepo giữ thêm các skill mới hơn và skill đặc thù của workshop. |
| [llm-controls/worldbuilding-ci-kernel/](llm-controls/worldbuilding-ci-kernel/) | Nhân CI nền và thiết kế | [lead21pc/codex-worldbuilding-toolkit](https://github.com/lead21pc/codex-worldbuilding-toolkit) | **Bản công khai (`v1.0.0`, `2026-09-25`)** — Bộ Worldbuilding CI tổng quát độc lập kèm 6 skill Codex. |
| *(công cụ đồng hành ngoài repo)* | Dự án riêng cùng hệ sinh thái | [lead21pc/Prompt-Manager](https://github.com/lead21pc/Prompt-Manager) | **Đang phát triển (M3)** — Ứng dụng Electron + React + `node:sqlite` để sửa, so sánh diff và ghi changelog cho tệp prompt (MIT). |

---

## Công cụ và workbench đang hoạt động

| Thành phần | Điểm vào / Đường dẫn | Công nghệ | Trạng thái hiện hành |
| --- | --- | --- | --- |
| **FTH Host & Fiction Workbench** | [Office Sụite/](<Office Sụite/FICTION_WORKBENCH_M0_CURRENT.md>) (`.FthHost/`) | WPF (.NET 10) + harness M0 (Python/C#) | **Đang phát triển tích cực** — Trình soạn thảo A2R (AvalonEdit/Markdig/DiffPlex), redesign UI, bộ gõ Telex `FTHkey`, chuyển ngôn ngữ VI/EN trực tiếp, phiên bền vững SQLite, broker giao nhận nguồn có kiểm chứng (`fth_read_source`) và **M1 provider-neutral runtime** (Codex CLI, OpenAI Responses, OpenAI-compatible HTTP, Anthropic HTTP). Build & deterministic tests đạt; nghiệm thu ngữ nghĩa live vẫn đang bị chặn/chờ; `H2 PARTIAL`, `M0-C BLOCKED`. |
| **Revamp Project System** | [CI v3.1](Project%20CI/Revamp_Project_System_CI_v3.1.md) · [Router v2.2](Project%20CI/Revamp%20Project%20System/TASK_ROUTER.yaml) · [AT_R v1.2](Project%20CI/Revamp%20Project%20System/AT_R.md) | Markdown + YAML + Python tests | **Phát hành `v3.1.1` (`2026-12-10`)** — `CI v3.1`, `Router v2.2`, `AT_R v1.2` (`LIVE VERIFIED: NOT RUN`; bản tiền nhiệm `v3.0/2.1/1.1` được người dùng báo đã cài và đang chạy). Xem [CHANGELOG](Project%20CI/CHANGELOG.md). |
| **Revamp Portable Skill** | [skills/revamp-system/SKILL.md](skills/revamp-system/SKILL.md) | Portable skill + tài liệu tham chiếu có điều kiện | **Triển khai song song (`2026-12-16`)** — Đã mở rộng hợp đồng kích hoạt chuẩn và kiểm thử hợp đồng tĩnh; không thay thế bộ Project CI/Router. `INSTALLED / CROSS-CLIENT RUNTIME: NOT RUN`. |
| **Revamp Next** | [Project CI/Revamp Next/](Project%20CI/Revamp%20Next/) | WPF (.NET) | **Workbench nội bộ · Bị chặn phát hành** — Workbench hội thoại/thu thập bằng chứng/thực thi M1–M4, ranh giới reasoner thuần văn bản, bằng chứng Phase B và [báo cáo tối ưu context M6](Project%20CI/Revamp%20Next/qualification/m6/REPORT.md). Giữ trực tiếp trong repo này; [chặn xuất bản](Project%20CI/Revamp%20Next/qualification/CLEANUP_RELEASE_REPORT.md) do còn dọn dẹp và tệp qualification thô đang được Git theo dõi. |
| **Central Hub (ChatGPT Project)** | [Central Hub/](Central%20Hub/README.md) · [Architecture 2.2](Central%20Hub/HUB_ARCHITECTURE_v2.2.md) · [Catalog 2.2](Central%20Hub/HUB_PACKAGE_CATALOG_v2.2.yaml) | Markdown + YAML (`CI/Router 2.1`, `AIS 2.0`, 5 gói) | **Đóng gói bản `v2.1` (`2026-12-09`)** — Technical (`1.2`), Authoring (`/AT`, `1.1`), Shopping (`1.3`), Food (`0.4`), Media (`1.2`). Chưa cài/kiểm chứng live bộ `2.1/2.2` (bản `2.1/2.0` trước đó được người dùng báo đang hoạt động). Bản thử nghiệm desktop tại [Central Hub New/](Central%20Hub/Central%20Hub%20New/README.md) có Codex CLI đang bị `BLOCKED` (lỗi HTTP 307 redirect). |
| **Image Transcendent** | [Image Transcendent/](Image%20Transcendent/README.md) | Markdown + YAML (`CI 1.0`, `Router 1.0`) | **Baseline độc lập `v1.0`** — Đã tách khỏi Central Hub (`2026-11-25`), gồm 3 nguồn tham chiếu và đặc tả kiểm thử hồi quy (`tests/TEST_CASES.md`). |

---

## Năm dự án chính

Năm dự án chính hoạt động độc lập, giữ thẩm quyền canon, bố cục nguồn và bộ điều khiển riêng. Việc đặt chung thư mục không đồng nghĩa với việc dùng chung kiến trúc hay cấu trúc thế giới.

| Dự án | Điểm vào | Bộ điều khiển hiện hành | Trạng thái hiện hành |
| --- | --- | --- | --- |
| **Project Feather Core (FTH)** | [Project Feather Core/](Project%20Feather%20Core/README.md) | Đường A: `CI 3.4 / Router 5.0` (Library/Project Sources) · Đường B: `CI 3.5 / Router 6.0` (local qua `AGENTS.md`) · `Pipeline 1.1` · `RP v0.2` | **Đang phát triển tích cực** (`2026-12-16`: chuẩn hóa open issues & giao nhận có kiểm chứng cho Host; `2026-12-13`: khóa cấu trúc niên biểu). Thử nghiệm Đường B do tác giả báo (`2026-11-02`); các probe local client & RP `v0.2` hiện `NOT RUN`. Ứng dụng đồng hành nằm tại `Office Sụite/.FthHost`. |
| **Project Cosmic Core (C2)** | [Project Cosmic Core/](Project%20Cosmic%20Core/README.md) | `CI 1.2 / Router 1.2` (JSON) + 17 nguồn đánh số + `tools/runtime_probe.py` | **Ổn định** — `INSTALLED & LIVE ACTIVE: USER-REPORTED (2026-11-24)`; `INDEPENDENT LIVE VERIFICATION: NOT RUN`. |
| **Fanfiction Engine** | [worlds/Fanfiction Engine/](worlds/Fanfiction%20Engine/README.md) | `CI v2.0 / Source Router v1.1` + Anti-Drift Kernel | **Ổn định sau migration** — `USER-REPORTED LIVE ACTIVE (2026-11-24)`; kiểm live độc lập & 4 bộ writer validation của narrative engine đều `NOT RUN`; nhánh `Academy Revise` đang `PAUSED`. |
| **LitRPG Engine** (`worlds/The Kingdom/`) | [worlds/The Kingdom/](worlds/The%20Kingdom/README.md) | Management Stack `v1.0` (13 controls, thư mục Library `"TK Source"`) | **Ổn định** — Chỉ đổi tên hiển thị (đường dẫn & định danh nội bộ `The Kingdom` / `TK-*` giữ nguyên). `USER-REPORTED LIVE ACTIVE (2026-11-24)`; `INDEPENDENT LIVE VERIFICATION: NOT RUN`. |
| **Fiction and Worldbuilding Engine (FWE)** | [Fiction and Worldbuilding Engine/](Fiction%20and%20Worldbuilding%20Engine/README.md) | `CI v2.0 / Router v2.0` (`ACTIVE / STATIC PASS`) | **Ổn định ở mốc nền** — `USER-REPORTED LIVE ACTIVE (2026-11-24)`; `INDEPENDENT LIVE VERIFICATION: NOT RUN`. Chưa gắn AIS/Profile/selective bindings. |

---

## Cài đặt skill

Các skill trong repository tuân theo chuẩn thư mục Agent Skills (`<tên-skill>/SKILL.md` kèm các thư mục `references/` hoặc `assets/` đi kèm). Luôn cài đặt **trọn bộ thư mục skill**, không chỉ chép riêng tệp `SKILL.md`.

### Danh sách skill hiện có

| Skill | Đường dẫn | Ngôn ngữ | Phạm vi / Khả năng dùng lại |
| --- | --- | --- | --- |
| `revamp-system` | [skills/revamp-system/](skills/revamp-system/SKILL.md) | EN *(mặc định phản hồi tiếng Việt trừ khi yêu cầu khác)* | **Skill portable chuẩn (khuyên dùng)** — Thiết kế hệ thống, audit kiến trúc, kiểm soát độ phức tạp và chuyển giao kỹ thuật có phạm vi. Tự đủ (`SKILL.md` + `references/` + `assets/`). |
| `milestone-executor` | [codex-workflows/milestone-executor/](codex-workflows/milestone-executor/SKILL.md) | EN | **Dùng chung** — Triển khai đúng một milestone/issue có giới hạn phạm vi rõ ràng. |
| `systematic-debugging` | [codex-workflows/systematic-debugging/](codex-workflows/systematic-debugging/SKILL.md) | EN | **Dùng chung** — Chẩn đoán nguyên nhân gốc trước khi sửa mã. |
| `review-before-merge` | [codex-workflows/review-before-merge/](codex-workflows/review-before-merge/SKILL.md) | EN | **Dùng chung (chỉ đọc)** — Rà soát lỗi trước khi merge cho branch, commit hoặc diff. |
| `project-git-workflow` | [codex-workflows/project-git-workflow/](codex-workflows/project-git-workflow/SKILL.md) | VI | **Dùng chung** — Điều phối Git trên working tree hiện tại, khóa phạm vi READ/WRITE và cổng kiểm quyền push. |
| `artifact-source-archive` | [codex-workflows/artifact-source-archive/](codex-workflows/artifact-source-archive/SKILL.md) | VI | **Dùng chung** — Lưu trữ nguyên bản các tệp tiền nhiệm đã bị thay thế vào `source_archive`. |
| `ci-behavior-engineering` | [codex-workflows/ci-behavior-engineering/](codex-workflows/ci-behavior-engineering/SKILL.md) | VI | **Thiết kế CI** — Audit, thiết kế, vá lỗi, rút gọn và kiểm thử hành vi Custom Instructions. |
| `ci-language-calibration` | [codex-workflows/ci-language-calibration/](codex-workflows/ci-language-calibration/SKILL.md) | VI | **Thiết kế CI** — Cân chỉnh quy tắc ngôn ngữ và thuật ngữ trong Custom Instructions ngang hàng với quy tắc lập luận. |
| *(đặc thù workshop)* | `codex-workflows/{aetherfire-source-audit, c2-canon-integration, central-hub-maintenance, revamp-system-maintenance}/` | VI | **Riêng cho monorepo này** — Gắn với cấu trúc gói nội bộ. Không cài thư mục `codex-workflows/Source_Archive/`. |

### Cách 1: Dùng Skills CLI (`npx skills`) — khuyên dùng cho `revamp-system`

Chạy đồng nhất trên Windows, macOS và Linux, tự đặt skill vào đúng thư mục của agent đích:

```bash
# Cài tương tác (tự chọn agent và phạm vi project hoặc global)
npx skills add lead21pc/ChatGPT-Creative-Workshops --skill revamp-system

# Chỉ định thẳng CLI agent và cài toàn cục (-g); bỏ -g nếu chỉ cài cho repo hiện tại
npx skills add lead21pc/ChatGPT-Creative-Workshops --skill revamp-system -a claude-code -g
npx skills add lead21pc/ChatGPT-Creative-Workshops --skill revamp-system -a codex -g
npx skills add lead21pc/ChatGPT-Creative-Workshops --skill revamp-system -a gemini-cli -g

# Hoặc cài gọn bộ 6 skill tiếng Anh tách riêng (milestone-executor, systematic-debugging, review-before-merge, ...)
npx skills add lead21pc/codex-workflow-skills
```

### Cách 2: Cài qua Python đa nền tảng (cài được cả `skills/` lẫn `codex-workflows/`)

Chỉ cần `git` và Python 3.10+ (không cần Node, không tải toàn bộ monorepo, chạy giống nhau trên Windows/macOS/Linux). Chọn `SRC` và `DEST` theo bảng bên dưới:

```python
import pathlib, shutil, subprocess, tempfile

SRC = "skills/revamp-system"                       # hoặc ví dụ "codex-workflows/milestone-executor"
DEST = pathlib.Path.home() / ".agents/skills"      # Claude: ".claude/skills" | Gemini CLI: ".gemini/skills"

with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as tmp:
    repo = pathlib.Path(tmp) / "repo"
    subprocess.run(
        ["git", "clone", "--depth", "1", "--filter=blob:none", "--sparse",
         "https://github.com/lead21pc/ChatGPT-Creative-Workshops.git", str(repo)],
        check=True,
    )
    subprocess.run(["git", "-C", str(repo), "sparse-checkout", "set", SRC], check=True)
    src = repo / SRC
    dst = DEST / src.name
    if dst.exists():
        shutil.rmtree(dst)
    shutil.copytree(src, dst)
    print(f"Installed {src.name} -> {dst}")
```

### Đường dẫn thư mục skill theo từng CLI agent

| Agent / CLI | Đường dẫn cục bộ (trong repo) | Đường dẫn toàn cục (theo user) |
| --- | --- | --- |
| **OpenAI Codex CLI** | `.agents/skills/<name>/` | `~/.agents/skills/<name>/` |
| **Claude Code** | `.claude/skills/<name>/` | `~/.claude/skills/<name>/` |
| **Gemini CLI** | `.gemini/skills/<name>/` *(hoặc `.agents/skills/`)* | `~/.gemini/skills/<name>/` *(hoặc `~/.agents/skills/`)* |
| **Antigravity** | `.agents/skills/<name>/` | `~/.gemini/config/skills/<name>/` |
| **Cursor / các CLI Agent Skills khác** | `.agents/skills/<name>/` | `~/.agents/skills/<name>/` |

> **Lưu ý:** Nên đọc qua `SKILL.md` trước khi cài — một số skill điều phối chỉnh sửa tệp hoặc thao tác Git trong phạm vi quyền của agent. Việc cài đặt chỉ giúp client nhận diện skill, không chứng minh tự kích hoạt hay tuân thủ hành vi live trên mọi client.

---

## Bản phát hành đóng gói

Có thể tải trực tiếp từng gói ZIP mà không cần clone toàn bộ workshop, hoặc tái tạo từ nguồn chuẩn tại [distribution/](distribution/README.md). Mỗi gói có dòng phiên bản độc lập; kiểm tra đóng gói và kiểm tra tĩnh không chứng minh hành vi live của mô hình (`LIVE VERIFIED: NOT_RUN` cho khả năng mang sang dự án khác).

| Gói phát hành | Nội dung | Liên kết |
| --- | --- | --- |
| **Revamp Project System v3.1.1** | Bộ ChatGPT Project hoàn chỉnh (`CI v3.1`, `Router v2.2`, `AT_R v1.2`) dựng từ `Project CI/`. | [Release](https://github.com/lead21pc/ChatGPT-Creative-Workshops/releases/tag/revamp-project-system-v3.1.1) · [Nguồn](distribution/revamp-project-system/README.md) |
| **Central Hub for ChatGPT Project v2.1** | Bộ ChatGPT Project đầy đủ (`CI/Router 2.1`, `Arch/Catalog 2.2`, `AIS 2.0`, 8 module) dựng từ `Central Hub/`. | [Release](https://github.com/lead21pc/ChatGPT-Creative-Workshops/releases/tag/central-hub-chatgpt-project-v2.1) · [Nguồn](distribution/Central-Hub-ChatGPT-Project/README.md) |
| **FTH Control Pack v0.1.0** | Bộ điều khiển tách từ FTH không kèm lore (giai đoạn, thẩm quyền nguồn, định tuyến, điểm dừng sáng tác). | [Release](https://github.com/lead21pc/ChatGPT-Creative-Workshops/releases/tag/fth-control-pack-v0.1.0) · [Nguồn](distribution/FTH-Control-Pack/README.md) |
| **Central Hub Architecture Pack v0.1.0** | Kiến trúc tham chiếu và bộ khởi đầu tùy chọn cho điều phối đa gói theo phạm vi (ví dụ mẫu `TECHNICAL`). | [Release](https://github.com/lead21pc/ChatGPT-Creative-Workshops/releases/tag/central-hub-architecture-pack-v0.1.0) · [Nguồn](distribution/Central-Hub-Architecture-Pack/README.md) |

---

## Cấu trúc repository

```text
.
├── README.md                              # Chỉ mục kỹ thuật, trạng thái dự án và hướng dẫn cài skill (EN)
├── README.vi.md                           # Bản tiếng Việt song song của README.md
├── SYSTEM_CONTEXT.md                      # Mô hình tác giả, quy tắc thẩm quyền và ranh giới bằng chứng
├── AGENTS.md                              # Điểm vào cho agent cục bộ
├── LICENSE / LICENSES/MIT.txt             # Chính sách bản quyền hỗn hợp và toàn văn MIT
├── Project Feather Core/                  # Dự án chính: lore FTH, bộ điều khiển Đường A/B, bộ kiểm gói
├── Project Cosmic Core/                   # Dự án chính: lore C2, Router JSON, runtime_probe
├── Fiction and Worldbuilding Engine/      # Dự án chính: kiến trúc FWE, CI/Router v2.0
├── worlds/
│   ├── Fanfiction Engine/                 # Dự án chính: hệ thống mô phỏng & nền tảng The Academy
│   └── The Kingdom/                       # Dự án chính: LitRPG Engine (nguồn TK-*, stack v1.0)
├── Central Hub/                           # Công cụ chung: bộ ChatGPT Project (+ nguyên mẫu Central Hub New)
├── Central-Hub-App/                       # Bản desktop gốc đóng băng → đã tách sang lead21pc/central-hub
├── Project CI/
│   ├── Revamp Project System/             # Công cụ chung: bộ điều khiển Revamp v3.1.1 & handoffs
│   └── Revamp Next/                       # Workbench WPF nội bộ (M1–M6, đang chặn phát hành)
├── Office Sụite/                          # Harness Fiction Workbench M0 & FTH Host (.FthHost, WPF .NET 10)
├── Image Transcendent/                    # Baseline độc lập v1.0 cho CI/Router tạo ảnh tham chiếu
├── skills/
│   └── revamp-system/                     # Skill portable chuẩn của Revamp (tự đủ)
├── codex-workflows/                       # Bản sao các skill quy trình & bảo trì (không tự cài đặt)
├── distribution/                          # Nguồn các gói phát hành, tệp ZIP và script build_*.py
├── llm-controls/
│   ├── global-instructions/               # Plus+, Go-Free, Global Native v9.1.1, Gemini Ecosystem, Neutral Hub
│   ├── project-instruction-designs/       # Hồ sơ thiết kế Project CI
│   └── worldbuilding-ci-kernel/           # Nhân điều khiển worldbuilding tái sử dụng
├── authoring/                             # Mô hình chuyển giao ý tưởng giữa các dự án độc lập
├── docs/                                  # Lịch sử CI, phân tích lỗi, hình minh họa, logo
└── public-release-integration             # Mục gitlink hiện hữu chưa phân giải (giữ nguyên vị trí)
```

---

## Kiểm tra và build cục bộ

Các lệnh kiểm tra chỉ đọc chạy từ gốc repository (trừ chỗ có ghi chú riêng). Kiểm tra tĩnh/cấu trúc xác minh hợp đồng, hash và schema định tuyến; chúng không cài đặt chỉ dẫn hay chứng minh hành vi live của mô hình.

```bash
# Project Feather Core (chạy trong thư mục "Project Feather Core/")
python -B build_consolidation.py --check

# Project Cosmic Core (chạy trong thư mục "Project Cosmic Core/")
python -B build_consolidation.py --check
python -B build_consolidation.py --check-router
python -B -m unittest discover -s tests -v

# LitRPG Engine / The Kingdom (chạy từ gốc repo)
python -B "worlds/The Kingdom/tools/validate_kingdom_package.py" --check
python -B -m unittest discover -s "worlds/The Kingdom/tests"

# FTH Host (chạy trong thư mục "Office Sụite/")
dotnet build .FthHost/FthHost.csproj

# Revamp Next (chạy trong thư mục "Project CI/Revamp Next/")
dotnet test tests/RevampNext.Tests --configuration Release --filter "Category!=LiveSmoke&Category!=Qualification"

# Tái tạo các gói ZIP phát hành (chạy từ gốc repo)
python -B distribution/build_revamp_package.py
python -B distribution/build_central_hub_project.py
```

---

## Phạm vi và tài liệu nền

- **Ngoại hóa một phần:** Nội dung trong repository không đại diện cho toàn bộ mô hình thế giới của tác giả hay cấu hình ChatGPT Project/Library đang chạy thực tế.
- **Ranh giới bằng chứng:** Tách biệt rõ kiểm tra cấu trúc, kết quả chạy live do người dùng báo và phép kiểm mô hình tái hiện độc lập. Tệp tồn tại trong Git không đồng nghĩa đã triển khai hoặc đã chốt canon.
- **Mô hình đầy đủ & quy tắc diễn giải:** Đọc [SYSTEM_CONTEXT.md](SYSTEM_CONTEXT.md) trước khi phân tích quan hệ giữa các dự án, nguồn gốc bộ điều khiển hoặc ranh giới thẩm quyền.
