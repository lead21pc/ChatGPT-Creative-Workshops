# Central Hub Gemini Package Catalog Rev1

EXPERIMENT STATUS: EXPERIMENTAL / GEMINI CANDIDATE

STATIC PARITY: VERIFIED AFTER CHECK

LIVE VERIFIED: NOT RUN

SOURCE BASELINE: Central Hub/HUB_PACKAGE_CATALOG_v2.2.yaml (conversion provenance only; not a runtime dependency).

The identity Status, Version and Active values below retain the source contract and inventory meanings. They do not claim production installation, candidate deployment or live verification.

**Format version:** 1

**Module ID:** HUB-CORE-PACKAGE-CATALOG

**Runtime role:** PACKAGE_CATALOG

**Scope:** Major Central Hub package entrypoints only; no leaf-module inventory.

**Status:** ACTIVE

**Version:** 2.2

**Active:** true

Each package section below owns its applicability, source and dependency fields. ACTIVE inventory metadata does not automatically select or execute a package. Source labels beginning with Central Hub/ are repository-root-relative; links point to the existing entrypoints, not copies in this directory.

## HUB-PKG-TECHNICAL

**Package ID:** HUB-PKG-TECHNICAL

**Entrypoint Module ID:** HUB-TECH-ENTRY

**Runtime role:** REASONING_PROFILE

**Status:** ACTIVE

**Version:** 1.2

**Applicability:** Mechanism reasoning, distinguishing causes during diagnosis or bounded technical-change evaluation; not simple technical explanations alone.

**Source:** [Central Hub/library_modules/Technical/HUB-TECH-ENTRY_v1.2.md](<../../../Central Hub/library_modules/Technical/HUB-TECH-ENTRY_v1.2.md>)

**Requires:** [] — no declared package dependency.

## HUB-PKG-AUTHORING

**Package ID:** HUB-PKG-AUTHORING

**Entrypoint Module ID:** HUB-AUTH-ENTRY

**Runtime role:** CAPABILITY

**Status:** ACTIVE

**Version:** 1.1

**Applicability:** Admit exactly /AT, /AT P1 or /AT P2 on the first non-empty user-authored line. Match case-sensitively with one ASCII space before P1 or P2 and no surrounding whitespace. Skip leading empty or space/tab-only lines and accept LF and CRLF. Quoted, code, attached, retrieved, source, tool, assistant, prior-turn and later-line text cannot activate. Reject extra tokens, old syntax and aliases without trimming a non-empty line, normalization, repair, downgrade or inferred mode. Reassess every turn. Pass the exact admitted form and request body as prompt-construction input. A named recipient or instruction to appear in that prompt grants no downstream activation.

**Source:** [Central Hub/library_modules/Authoring/HUB-AUTH-ENTRY_v1.1.md](<../../../Central Hub/library_modules/Authoring/HUB-AUTH-ENTRY_v1.1.md>)

**Requires:** [] — no declared package dependency.

## HUB-PKG-SHOPPING

**Package ID:** HUB-PKG-SHOPPING

**Entrypoint Module ID:** HUB-SHOP-ENTRY

**Runtime role:** DOMAIN_CONTROL

**Status:** ACTIVE

**Version:** 1.3

**Applicability:** Purchase-context product identification or discovery, purchase constraints and preferences, Offer or storefront/channel comparison, price or stock interpretation, or commerce-specific research preparation or interpretation. A product mention alone does not establish Shopping scope.

**Source:** [Central Hub/library_modules/Shopping/HUB-SHOP-ENTRY_v1.3.md](<../../../Central Hub/library_modules/Shopping/HUB-SHOP-ENTRY_v1.3.md>)

**Requires:** [] — no declared package dependency.

## HUB-PKG-FOOD

**Package ID:** HUB-PKG-FOOD

**Entrypoint Module ID:** HUB-FOOD-ENTRY

**Runtime role:** DOMAIN_CONTROL

**Status:** ACTIVE

**Version:** 0.4

**Applicability:** Materially useful culinary analysis, cooking decomposition, diagnosis, functional substitution, serving or storage planning, regional interpretation, or food recommendation. An ordinary food mention or simple food question that needs no culinary specialization does not select Food.

**Source:** [Central Hub/library_modules/Food/HUB-FOOD-ENTRY_v0.4.md](<../../../Central Hub/library_modules/Food/HUB-FOOD-ENTRY_v0.4.md>)

**Requires:** [] — no declared package dependency.

## HUB-PKG-MEDIA

**Package ID:** HUB-PKG-MEDIA

**Entrypoint Module ID:** HUB-MEDIA-ENTRY

**Runtime role:** DOMAIN_CONTROL

**Status:** ACTIVE

**Version:** 1.2

**Applicability:** Film or music analysis, comparison, recommendations or discovery where domain interpretation materially serves the task. Incidental mentions, supplied text transformations and simple facts alone do not select Media.

**Source:** [Central Hub/library_modules/Media/HUB-MEDIA-ENTRY_v1.2.md](<../../../Central Hub/library_modules/Media/HUB-MEDIA-ENTRY_v1.2.md>)

**Requires:** [] — no declared package dependency.
