<p align="center">
  <img src="docs/assets/brand/logo-v1.svg" width="160" height="160" alt="ChatGPT Creative Workshops logo">
</p>

# ChatGPT Creative Workshops

**Personal monorepo for five independent fiction/worldbuilding projects, Markdown/YAML LLM control stacks (`CI` = Custom Instructions), portable agent skills, and in-repo desktop workbenches.**

[![Mixed licensing](https://img.shields.io/badge/licensing-mixed-263345)](LICENSE)
[![Revamp Project System 3.1.1](https://img.shields.io/badge/Revamp_Project_System-3.1.1-263345)](https://github.com/lead21pc/ChatGPT-Creative-Workshops/releases/tag/revamp-project-system-v3.1.1)
[![Central Hub ChatGPT Project 2.1](https://img.shields.io/badge/Central_Hub_Project-2.1-263345)](https://github.com/lead21pc/ChatGPT-Creative-Workshops/releases/tag/central-hub-chatgpt-project-v2.1)
[![FTH Control Pack 0.1.0](https://img.shields.io/badge/FTH_Control_Pack-0.1.0-D89C3D)](https://github.com/lead21pc/ChatGPT-Creative-Workshops/releases/tag/fth-control-pack-v0.1.0)
[![Central Hub Architecture Pack 0.1.0](https://img.shields.io/badge/Central_Hub_Architecture_Pack-0.1.0-263345)](https://github.com/lead21pc/ChatGPT-Creative-Workshops/releases/tag/central-hub-architecture-pack-v0.1.0)

**Language:** English · [Tiếng Việt](README.vi.md)

[Split-out repos](#split-out--companion-repositories) · [Active tools & workbenches](#active-tools-skills--workbenches) · [Main Projects](#main-projects) · [Install skills](#installing-skills) · [Releases](#packaged-releases) · [Layout](#repository-layout) · [Checks](#local-checks--builds) · [System context](SYSTEM_CONTEXT.md)

**Licensing:** Code, tooling, skills, and technical infrastructure are [MIT](LICENSES/MIT.txt) by default; creative worlds, systems, characters, and lore are proprietary (All Rights Reserved) unless explicitly noted. Standalone repositories and release packages carry their own licenses. See the [licensing policy](LICENSE).

---

## Overview

This repository is a working monorepo that evolved from ChatGPT Custom Instruction versioning into:

1. **Five independent Main Projects** (`FTH`, `C2`, `Fanfiction Engine`, `LitRPG Engine`, `FWE`) with local lore sources, routers, and consistency validators.
2. **Two General Tools** (`Central Hub` and `Revamp Project System`), standalone image tooling (`Image Transcendent`), and reusable agent skills (`skills/` and `codex-workflows/`).
3. **In-repo desktop workbenches & harnesses** (`Office Sụite/.FthHost`, `Project CI/Revamp Next/`) and frozen pre-split origins of tools that moved to standalone repositories.

This is an independent personal project, not an official OpenAI project. Files in Git are not automatically installed or active in ChatGPT or local agents.

---

## Split-out & companion repositories

Projects that graduated out of this monorepo are actively developed in their own repositories. Do not treat the pre-split copies here as active upstreams.

| Path in this repo | Relationship | Active standalone repository | Status |
| --- | --- | --- | --- |
| [Central-Hub-App/](Central-Hub-App/README.md) | **Frozen pre-split root** (`2026-12-11`, `a04fee7`) | [lead21pc/central-hub](https://github.com/lead21pc/central-hub) | **Moved & active** — Tauri + React desktop client (`v1.0.1`, MPL-2.0, hardened post-split with CI, SSRF/IPv6 guards, CLI isolation, and payload containment). |
| [codex-workflows/](codex-workflows/) | Internal working set (11 skills) | [lead21pc/codex-workflow-skills](https://github.com/lead21pc/codex-workflow-skills) | **Public projection (`v1.0.0`, `2026-09-25`)** — 6 general-purpose English Codex skills. Monorepo holds newer workflow & repo-specific skills. |
| [llm-controls/worldbuilding-ci-kernel/](llm-controls/worldbuilding-ci-kernel/) | Base kernel & designs | [lead21pc/codex-worldbuilding-toolkit](https://github.com/lead21pc/codex-worldbuilding-toolkit) | **Public projection (`v1.0.0`, `2026-09-25`)** — standalone generic worldbuilding CI + 6 Codex skills. |
| *(external companion)* | Separate tool in same ecosystem | [lead21pc/Prompt-Manager](https://github.com/lead21pc/Prompt-Manager) | **Active (M3)** — Electron + React + `node:sqlite` workspace for editing, diffing, and changelogging prompt files (MIT). |

---

## Active tools, skills & workbenches

| Component | Entry / Path | Stack | Current status |
| --- | --- | --- | --- |
| **FTH Host & Fiction Workbench** | [Office Sụite/](<Office Sụite/FICTION_WORKBENCH_M0_CURRENT.md>) (`.FthHost/`) | WPF (.NET 10) + Python/C# M0 harnesses | **Active development** — A2R editor (AvalonEdit/Markdig/DiffPlex), UI redesign, Telex `FTHkey`, VI/EN switching, SQLite durable sessions, verified source broker (`fth_read_source`), and **M1 provider-neutral runtime** (Codex CLI, OpenAI Responses, OpenAI-compatible HTTP, Anthropic HTTP). Build & deterministic tests pass; live semantic acceptance remains blocked/pending; `H2 PARTIAL`, `M0-C BLOCKED`. |
| **Revamp Project System** | [CI v3.1](Project%20CI/Revamp_Project_System_CI_v3.1.md) · [Router v2.2](Project%20CI/Revamp%20Project%20System/TASK_ROUTER.yaml) · [AT_R v1.2](Project%20CI/Revamp%20Project%20System/AT_R.md) | Markdown + YAML + Python tests | **Release `v3.1.1` (`2026-12-10`)** — `CI v3.1`, `Router v2.2`, `AT_R v1.2` (`LIVE VERIFIED: NOT RUN`; predecessor `v3.0/2.1/1.1` user-reported active). See [CHANGELOG](Project%20CI/CHANGELOG.md). |
| **Revamp Portable Skill** | [skills/revamp-system/SKILL.md](skills/revamp-system/SKILL.md) | Portable skill + conditional refs | **Implemented in parallel (`2026-12-16`)** — widened canonical activation contract & static contract tests; does not replace Project CI/Router. `INSTALLED / CROSS-CLIENT RUNTIME: NOT RUN`. |
| **Revamp Next** | [Project CI/Revamp Next/](Project%20CI/Revamp%20Next/) | WPF (.NET) | **In-repo workbench · Release blocked** — M1–M4 conversation/evidence/execution workbench, text-only reasoner boundary, Phase B qualification & [M6 context-efficiency report](Project%20CI/Revamp%20Next/qualification/m6/REPORT.md). Stays in this repo; [publication blocked](Project%20CI/Revamp%20Next/qualification/CLEANUP_RELEASE_REPORT.md) pending cleanup & tracked raw-artifact hygiene. |
| **Central Hub (ChatGPT Project)** | [Central Hub/](Central%20Hub/README.md) · [Architecture 2.2](Central%20Hub/HUB_ARCHITECTURE_v2.2.md) · [Catalog 2.2](Central%20Hub/HUB_PACKAGE_CATALOG_v2.2.yaml) | Markdown + YAML (`CI/Router 2.1`, `AIS 2.0`, 5 packages) | **Packaged as `v2.1` (`2026-12-09`)** — Technical (`1.2`), Authoring (`/AT`, `1.1`), Shopping (`1.3`), Food (`0.4`), Media (`1.2`). Deployment/live verification for `2.1/2.2` pending (prior `2.1/2.0` user-reported active). Experimental desktop prototype in [Central Hub New/](Central%20Hub/Central%20Hub%20New/README.md) has Codex CLI `BLOCKED` (HTTP 307 redirect). |
| **Image Transcendent** | [Image Transcendent/](Image%20Transcendent/README.md) | Markdown + YAML (`CI 1.0`, `Router 1.0`) | **Standalone baseline `v1.0`** — detached from Central Hub (`2026-11-25`) with 3 reference sources and regression spec (`tests/TEST_CASES.md`). |

---

## Main Projects

Each Main Project is independent—with its own canon authority, source layout, and local controls. Folder grouping does not imply a shared architecture or ontology.

| Project | Entry | Active controls | Current status |
| --- | --- | --- | --- |
| **Project Feather Core (FTH)** | [Project Feather Core/](Project%20Feather%20Core/README.md) | Path A: `CI 3.4 / Router 5.0` (Library/Project Sources) · Path B: `CI 3.5 / Router 6.0` (local via `AGENTS.md`) · `Pipeline 1.1` · `RP v0.2` | **Active development** (`2026-12-16`: normalized open issues & scoped Host delivery; `2026-12-13`: timeline structure locked). Path B local trial user-reported (`2026-11-02`); local client & RP `v0.2` live probes `NOT RUN`. Companion host in `Office Sụite/.FthHost`. |
| **Project Cosmic Core (C2)** | [Project Cosmic Core/](Project%20Cosmic%20Core/README.md) | `CI 1.2 / Router 1.2` (JSON) + 17 numbered sources + `tools/runtime_probe.py` | **Stable** — `INSTALLED & LIVE ACTIVE: USER-REPORTED (2026-11-24)`; `INDEPENDENT LIVE VERIFICATION: NOT RUN`. |
| **Fanfiction Engine** | [worlds/Fanfiction Engine/](worlds/Fanfiction%20Engine/README.md) | `CI v2.0 / Source Router v1.1` + Anti-Drift Kernel | **Stable post-migration** — `USER-REPORTED LIVE ACTIVE (2026-11-24)`; independent live & 4 narrative-engine writer validations `NOT RUN`; `Academy Revise` branch `PAUSED`. |
| **LitRPG Engine** (`worlds/The Kingdom/`) | [worlds/The Kingdom/](worlds/The%20Kingdom/README.md) | Management Stack `v1.0` (13 controls, Library `"TK Source"`) | **Stable** — display rename only (internal `The Kingdom` / `TK-*` paths unchanged). `USER-REPORTED LIVE ACTIVE (2026-11-24)`; `INDEPENDENT LIVE VERIFICATION: NOT RUN`. |
| **Fiction and Worldbuilding Engine (FWE)** | [Fiction and Worldbuilding Engine/](Fiction%20and%20Worldbuilding%20Engine/README.md) | `CI v2.0 / Router v2.0` (`ACTIVE / STATIC PASS`) | **Stable baseline** — `USER-REPORTED LIVE ACTIVE (2026-11-24)`; `INDEPENDENT LIVE VERIFICATION: NOT RUN`. AIS/Profile/selective bindings not yet attached. |

---

## Installing skills

Skills follow the open Agent Skills directory format (`<skill-name>/SKILL.md` plus sibling `references/` or `assets/`). Always install the **whole skill directory**, not just `SKILL.md`.

### Available skills

| Skill | Path | Lang | Scope / Portability |
| --- | --- | --- | --- |
| `revamp-system` | [skills/revamp-system/](skills/revamp-system/SKILL.md) | EN *(defaults output to VI unless requested)* | **Portable canonical skill (recommended)** — system design, architecture audit, structural restraint, and bounded technical transfers. Self-contained (`SKILL.md` + `references/` + `assets/`). |
| `milestone-executor` | [codex-workflows/milestone-executor/](codex-workflows/milestone-executor/SKILL.md) | EN | **General-purpose** — execute one bounded milestone/issue with hard scope stop. |
| `systematic-debugging` | [codex-workflows/systematic-debugging/](codex-workflows/systematic-debugging/SKILL.md) | EN | **General-purpose** — establish root cause before editing. |
| `review-before-merge` | [codex-workflows/review-before-merge/](codex-workflows/review-before-merge/SKILL.md) | EN | **General-purpose (read-only)** — defect-first review of branches, commits, or diffs. |
| `project-git-workflow` | [codex-workflows/project-git-workflow/](codex-workflows/project-git-workflow/SKILL.md) | VI | **General-purpose** — working-tree Git coordination, READ/WRITE scope, and push gates. |
| `artifact-source-archive` | [codex-workflows/artifact-source-archive/](codex-workflows/artifact-source-archive/SKILL.md) | VI | **General-purpose** — archive superseded predecessor artifacts byte-exact into `source_archive`. |
| `ci-behavior-engineering` | [codex-workflows/ci-behavior-engineering/](codex-workflows/ci-behavior-engineering/SKILL.md) | VI | **CI authoring** — audit, design, patch, compact, and test behavioral Custom Instructions. |
| `ci-language-calibration` | [codex-workflows/ci-language-calibration/](codex-workflows/ci-language-calibration/SKILL.md) | VI | **CI authoring** — calibrate Custom Instructions language and jargon guards alongside reasoning rules. |
| *(workshop-specific)* | `codex-workflows/{aetherfire-source-audit, c2-canon-integration, central-hub-maintenance, revamp-system-maintenance}/` | VI | **Monorepo-specific** — tied to this repository's own packages. Do not install `codex-workflows/Source_Archive/`. |

### Option 1: Skills CLI (`npx skills`) — recommended for `revamp-system`

Works cross-platform (Windows, macOS, Linux) and routes the skill into the target agent's directory automatically:

```bash
# Interactive install (choose agent and project/global scope)
npx skills add lead21pc/ChatGPT-Creative-Workshops --skill revamp-system

# Target a specific CLI agent globally (-g); omit -g for project-local install
npx skills add lead21pc/ChatGPT-Creative-Workshops --skill revamp-system -a claude-code -g
npx skills add lead21pc/ChatGPT-Creative-Workshops --skill revamp-system -a codex -g
npx skills add lead21pc/ChatGPT-Creative-Workshops --skill revamp-system -a gemini-cli -g

# Standalone 6-skill English bundle (milestone-executor, systematic-debugging, review-before-merge, ...)
npx skills add lead21pc/codex-workflow-skills
```

### Option 2: Cross-platform Python sparse install (works for both `skills/` and `codex-workflows/`)

Requires only `git` and Python 3.10+ (no Node, no full monorepo download, identical on Windows/macOS/Linux). Pick `SRC` and `DEST` from the target table below:

```python
import pathlib, shutil, subprocess, tempfile

SRC = "skills/revamp-system"                       # or e.g. "codex-workflows/milestone-executor"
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

### Skill directory targets by CLI agent

| Agent / CLI | Project-local path | User-global path |
| --- | --- | --- |
| **OpenAI Codex CLI** | `.agents/skills/<name>/` | `~/.agents/skills/<name>/` |
| **Claude Code** | `.claude/skills/<name>/` | `~/.claude/skills/<name>/` |
| **Gemini CLI** | `.gemini/skills/<name>/` *(or `.agents/skills/`)* | `~/.gemini/skills/<name>/` *(or `~/.agents/skills/`)* |
| **Antigravity** | `.agents/skills/<name>/` | `~/.gemini/config/skills/<name>/` |
| **Cursor / other Agent Skills CLIs** | `.agents/skills/<name>/` | `~/.agents/skills/<name>/` |

> **Note:** Inspect any `SKILL.md` before installing—some skills coordinate file edits or Git operations under your agent's permissions. Installing a skill makes it discoverable to the client; it does not prove cross-client activation or live behavioral compliance.

---

## Packaged releases

Curated ZIP packages can be downloaded without cloning the full workshop or rebuilt from canonical sources under [distribution/](distribution/README.md). Each release stream is independently versioned; packaging and static tests do not prove live model behavior (`LIVE VERIFIED: NOT_RUN` for portability).

| Package | Contents | Links |
| --- | --- | --- |
| **Revamp Project System v3.1.1** | Deployable ChatGPT Project bundle (`CI v3.1`, `Router v2.2`, `AT_R v1.2`) built from `Project CI/`. | [Release](https://github.com/lead21pc/ChatGPT-Creative-Workshops/releases/tag/revamp-project-system-v3.1.1) · [Source](distribution/revamp-project-system/README.md) |
| **Central Hub for ChatGPT Project v2.1** | Full ChatGPT Project bundle (`CI/Router 2.1`, `Arch/Catalog 2.2`, `AIS 2.0`, 8 modules) built from `Central Hub/`. | [Release](https://github.com/lead21pc/ChatGPT-Creative-Workshops/releases/tag/central-hub-chatgpt-project-v2.1) · [Source](distribution/Central-Hub-ChatGPT-Project/README.md) |
| **FTH Control Pack v0.1.0** | Reusable lore-free control stack extracted from FTH (stage, authority, routing, authoring boundaries). | [Release](https://github.com/lead21pc/ChatGPT-Creative-Workshops/releases/tag/fth-control-pack-v0.1.0) · [Source](distribution/FTH-Control-Pack/README.md) |
| **Central Hub Architecture Pack v0.1.0** | Reference architecture & optional starter for scoped multi-package orchestration (`TECHNICAL` worked example). | [Release](https://github.com/lead21pc/ChatGPT-Creative-Workshops/releases/tag/central-hub-architecture-pack-v0.1.0) · [Source](distribution/Central-Hub-Architecture-Pack/README.md) |

---

## Repository layout

```text
.
├── README.md                              # Technical index, project status, and skill install guide
├── SYSTEM_CONTEXT.md                      # Authoring model, authority rules, evidence boundaries
├── AGENTS.md                              # Local agent entrypoint
├── LICENSE / LICENSES/MIT.txt             # Mixed license policy and MIT text
├── Project Feather Core/                  # Main Project: FTH lore, Path A/B controls, validators
├── Project Cosmic Core/                   # Main Project: C2 lore, JSON router, runtime_probe
├── Fiction and Worldbuilding Engine/      # Main Project: FWE architecture, CI/Router v2.0
├── worlds/
│   ├── Fanfiction Engine/                 # Main Project: simulation engines & Academy platform
│   └── The Kingdom/                       # Main Project: LitRPG Engine (TK-* sources, stack v1.0)
├── Central Hub/                           # General Tool: ChatGPT Project stack (+ Central Hub New prototype)
├── Central-Hub-App/                       # Frozen pre-split desktop root → moved to lead21pc/central-hub
├── Project CI/
│   ├── Revamp Project System/             # General Tool: Revamp v3.1.1 controls & handoffs
│   └── Revamp Next/                       # In-repo WPF workbench (M1–M6, release blocked)
├── Office Sụite/                          # Fiction Workbench M0 harnesses & FTH Host (.FthHost, WPF .NET 10)
├── Image Transcendent/                    # Standalone image-reference CI/Router v1.0 baseline
├── skills/
│   └── revamp-system/                     # Canonical portable Revamp skill (self-contained)
├── codex-workflows/                       # Repo copies of workflow & maintenance skills (not auto-installed)
├── distribution/                          # Release pack sources, ZIPs, and build_*.py scripts
├── llm-controls/
│   ├── global-instructions/               # Plus+, Go-Free, Global Native v9.1.1, Gemini Ecosystem, Neutral Hub
│   ├── project-instruction-designs/       # Project CI design records
│   └── worldbuilding-ci-kernel/           # Reusable worldbuilding control kernel
├── authoring/                             # Cross-project idea transfer model
├── docs/                                  # Instruction history, failure analyses, visuals, brand logo
└── public-release-integration             # Existing unresolved gitlink entry (kept in place)
```

---

## Local checks & builds

Read-only verification commands from the repository root (unless noted). Static/structural checks validate contracts, hashes, and routing schemas; they do not deploy instructions or verify live model compliance.

```bash
# Project Feather Core (run inside "Project Feather Core/")
python -B build_consolidation.py --check

# Project Cosmic Core (run inside "Project Cosmic Core/")
python -B build_consolidation.py --check
python -B build_consolidation.py --check-router
python -B -m unittest discover -s tests -v

# LitRPG Engine / The Kingdom (from repo root)
python -B "worlds/The Kingdom/tools/validate_kingdom_package.py" --check
python -B -m unittest discover -s "worlds/The Kingdom/tests"

# FTH Host (run inside "Office Sụite/")
dotnet build .FthHost/FthHost.csproj

# Revamp Next (run inside "Project CI/Revamp Next/")
dotnet test tests/RevampNext.Tests --configuration Release --filter "Category!=LiveSmoke&Category!=Qualification"

# Rebuild distribution ZIPs (from repo root)
python -B distribution/build_revamp_package.py
python -B distribution/build_central_hub_project.py
```

---

## Scope & deeper context

- **Partial externalization:** Repository contents do not represent complete internal world models or live ChatGPT Project/Library configurations.
- **Evidence boundaries:** Keep structural checks, user-reported live runs, and independently reproduced model runs distinct. File presence or commit history does not imply deployment or canon acceptance.
- **Full model & interpretation rules:** Read [SYSTEM_CONTEXT.md](SYSTEM_CONTEXT.md) before analyzing cross-project relationships, control lineage, or authority boundaries.
