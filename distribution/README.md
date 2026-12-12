# Distribution

Curated reusable projections extracted from the working repository. These packs offer independently readable controls or architecture references; they do not install themselves or replace the author's active systems.

```text
WORKSHOP SOURCE != RELEASE PACK
RELEASE PACK != ACTIVE PERSONAL RUNTIME
```

## FTH Control Pack v0.1.0

A reusable control stack for operation/stage preservation, source authority, unresolved state, routing, and authoring stop points, extracted from Project Feather Core. It contains no FTH lore or world-state. Configure the recipient project's own source ownership and discovery/open-state/reconciliation mechanisms.

- [Published Release and curated ZIP](https://github.com/lead21pc/ChatGPT-Creative-Workshops/releases/tag/fth-control-pack-v0.1.0)
- [Source folder](FTH-Control-Pack/) · [README and adaptation guide](FTH-Control-Pack/README.md)
- [Release notes and evidence](FTH-Control-Pack/RELEASE_NOTES.md)

## Central Hub Architecture Pack v0.1.0

A reference architecture and optional starter for mission-oriented routing, scoped authority, and package/module composition. It is not the author's personal deployment. The included TECHNICAL singleton is a replaceable worked example, not a universal architecture dependency.

- [Published Release and curated ZIP](https://github.com/lead21pc/ChatGPT-Creative-Workshops/releases/tag/central-hub-architecture-pack-v0.1.0)
- [Source folder](Central-Hub-Architecture-Pack/) · [README and starter guide](Central-Hub-Architecture-Pack/README.md)
- [Release notes and evidence](Central-Hub-Architecture-Pack/RELEASE_NOTES.md)

## Central Hub for ChatGPT Project v2.1

Bản phân phối bộ Central Hub Project hiện hành, dẫn xuất từ nguồn canonical trong
`Central Hub/`. CI/Router 2.1, Architecture/Catalog 2.2, AIS 2.0 và 8 module giữ
version riêng. Đây là bộ Project đầy đủ, khác Architecture Pack và Central Hub App.

- [ZIP bộ Project](Central-Hub-ChatGPT-Project_v2.1.zip)
- [README](Central-Hub-ChatGPT-Project/README.md) · [Cài đặt](Central-Hub-ChatGPT-Project/INSTALL.md) · [Cách dùng](Central-Hub-ChatGPT-Project/USAGE.md)
- [GitHub Release](https://github.com/lead21pc/ChatGPT-Creative-Workshops/releases/tag/central-hub-chatgpt-project-v2.1)

Đóng gói/kiểm tra tĩnh không cài đặt hoặc xác nhận hành vi live trên ChatGPT Project.

## Revamp Project System v3.1.1

Bản phân phối dẫn xuất từ bộ Project active: CI v3.1, Router v2.2 và AT_R v1.2.
Tải [ZIP Revamp](Revamp_Project_System_v3.1.1.zip) hoặc xem [README trong package](revamp-project-system/README.md).
Nguồn canonical vẫn ở `Project CI/`; giữ nguyên cấu trúc thư mục khi copy/upload.
Package không cài đặt hoặc kiểm chứng hành vi live.
[GitHub Release v3.1.1](https://github.com/lead21pc/ChatGPT-Creative-Workshops/releases/tag/revamp-project-system-v3.1.1).

## ZIP or source?

Download the curated ZIP from the exact Release when you want the fixed published pack with its README, license, release notes, and scenarios. Choose the explicitly named pack asset; GitHub's automatic source-code archives contain the repository snapshot, not the curated pack. You do not need to clone the whole workshop.

Read the source folder when you want to inspect, copy, fork, or adapt the controls and their assumptions. The branch may evolve; the tagged Release identifies the published version. Start with the pack README and test your configured copy rather than assuming identical behavior in another project.

The two release streams are independent. Pack version 0.1.0 is not a workshop version, a logo revision, or an active runtime version.

## Evidence and maintenance

Each pack's release notes distinguish SOURCE-DERIVED, STATICALLY VERIFIED, REGRESSION VERIFIED, PACKAGING VERIFIED, and **LIVE VERIFIED: NOT_RUN**. Automated source-preservation/configuration checks are not model-behavior or portability proof. Publication does not upgrade that evidence or deploy anything to ChatGPT Project/Library.

The [FTH Control Pack](FTH-Control-Pack/LICENSE) and [Central Hub Architecture Pack](Central-Hub-Architecture-Pack/LICENSE) each include their own MIT license. Package terms apply within that package. See the [repository policy](../LICENSE) for other material.

The published Central Hub ChatGPT Project v2.1 and Revamp Project System v3.1 and v3.1.1 ZIPs predate bundled notices. See the MIT text at the respective tags ([Hub v2.1](https://github.com/lead21pc/ChatGPT-Creative-Workshops/blob/central-hub-chatgpt-project-v2.1/LICENSE), [Revamp v3.1](https://github.com/lead21pc/ChatGPT-Creative-Workshops/blob/revamp-project-system-v3.1/LICENSE), [Revamp v3.1.1](https://github.com/lead21pc/ChatGPT-Creative-Workshops/blob/revamp-project-system-v3.1.1/LICENSE)). New builds include the full MIT notice.

Maintainers can consult [PACKAGING.md](PACKAGING.md); readers do not need the packaging procedure to adopt a pack. For the active creative workshop and its interpretation boundaries, return to the [repository README](../README.md) and [SYSTEM_CONTEXT.md](../SYSTEM_CONTEXT.md).
