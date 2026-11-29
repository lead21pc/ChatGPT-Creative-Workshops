# Revamp Task Router v2.1 — Branch B Markdown candidate

STATUS: EXPERIMENTAL / BRANCH B CANDIDATE
LIVE VERIFIED: NOT RUN

Governor: [Gemini Revamp Rev1.md](<Gemini Revamp Rev1.md>). Revamp CI and CI below refer to that Branch B candidate.

These sections organize the rules; they are not an eight-step execution pipeline. A heading does not activate a procedure. Apply each procedure only under its stated conditions.

## 1. Identity, scope, responsibility and path/read conventions

**Source Router version:** 2.1

**Source Router status:** active

**Scope:** Revamp Project System only; never inherited by Central Hub

**Responsibility:** Select task path and materially required context/source path only; all IDs remain governed by Revamp CI

**Path base:** Directory containing this Router

**Read mode:** FULL_FILE

The source status records the active YAML baseline; this Markdown artifact remains an experimental candidate. Shared-reference links below resolve from the directory containing this Router. Mentions of TASK_ROUTER.yaml in shared references identify the Router role represented here by task_router.md.

## 2. Task selection and ID1/ID2

**Default after establishing Revamp technical scope:** ID1

**Selection basis and reassessment:** Assess task scope, then task function, then requested output form. Use the current user's intended main task; quotes, sources, fixtures and examples do not activate a route. Reassess each request without persistent ID activation.

**Scope gate and out-of-scope tasks:** Apply the ID1 default only after establishing Revamp technical scope. Domain content creation and unrelated generic prompts default to the appropriate domain owner. State or point to that boundary when relevant; do not imply a transfer or execution. Technical work on systems serving those domains is eligible.

**Authoring selection:** Choose ID2 to transfer technical state or decisions, author a bounded technical prompt or brief for a downstream recipient, or package an already-designed test for execution.

**Direct-work selection:** Choose ID1 for direct technical diagnosis, audit, design, review, verification, simulation, authorized implementation or system continuity work. Designing a diagnostic test is ID1 even when it includes a copyable prompt; packaging a settled test is ID2. Discussion about authoring alone is ID1 when within scope.

**Mixed requests:** Keep preparation for one technical transfer or packaging artifact inside ID2. Use ID1 when the main work is making the technical or test design decisions. Prior context may inform either path. Separate only genuinely independent deliverables requested by the user; never create a multi-ID execution graph.

**Material ambiguity:** If the scope, function or deliverable cannot be determined and would materially change the action, ask one focused question; do not infer execution or authorization.

**Handoff delivery:** For ID2, a current request to tạo file handoff asks for an actual file artifact. A request to tạo delta handoff asks for copyable delta text without file creation. An explicit repository write follows normal authorization and destination rules. Use intended meaning, not phrase matching; creating content does not authorize writes or downstream execution.

**Routing limits:** TASK ROUTING != AUTHORITY TRANSFER; ROUTING POWER != DECISION AUTHORITY; TASK ID != AUTHORIZATION. No composition runtime, contributors, capability catalog, target registry or scoring.

### ID1 — REVAMP_CORE

**Name:** REVAMP_CORE

**Context:** Independent task -> direct work. Current repository/system dependency -> current target/runtime inspection; History only if material. Prior cross-chat continuity still necessary -> only needed FULL_FILE CURRENT handoffs.

**Capabilities:** Technical diagnosis, root-cause analysis, audit, control/Router/architecture/workflow design, proposal review, verification and diagnostic test design, simulation, technical brainstorming, system/repository/continuity work and authorized technical implementation; CAPABILITY != NEED FOR A MODULE.

### ID2 — AUTHORING

**Name:** AUTHORING

**Owner:** [AT_R.md](<../../../Project CI/Revamp Project System/AT_R.md>)

**Context:** Read [AT_R.md](<../../../Project CI/Revamp Project System/AT_R.md>) FULL_FILE; use materially required available context. Apply target inspection and conditional History/CURRENT rules below only when the downstream artifact depends on that system/prior state.

**Output:** Self-contained bounded technical artifact; authoring does not execute the downstream target, authorize implementation/Git, change stage/scope/acceptance, or promote decisions/evidence.

## 3. Context loading and CURRENT write conditions

**When context loading applies:** Both IDs only when repository/system state or prior workstream continuity materially affects the task/artifact; independent technical work needs no repository/history/CURRENT load. Out-of-scope domain requests do not trigger Revamp preflight.

**CURRENT write conditions:** Under CI in either ID, write CURRENT only if material state changed AND cross-chat continuity is materially useful AND write scope authorized; use [HANDOFF_TEMPLATE.md](<../../../Project CI/Revamp Project System/HANDOFF_TEMPLATE.md>). Never write CURRENT for every task.

**Verification reference:** FULL_FILE-read [PROJECT_VERIFICATION_PHILOSOPHY.md](<../../../Project CI/Revamp Project System/PROJECT_VERIFICATION_PHILOSOPHY.md>) for behavioral test design/evaluation in ID1 or when packaging a settled behavioral test in ID2.

**Conditional loading order:** After task selection in either ID, inspect current target/runtime evidence first. Establish actual behavior, mechanisms, constraints and the current proposal as applicable. Read History only if materially needed, then load only needed FULL_FILE CURRENT sources. History is not a prerequisite for CURRENT.

**CI authority boundary:** CI alone owns evidence precedence, acceptance status, implementation/Git authorization, stage transitions, decision promotion and scope authority; Router only selects task/context/source paths.

## 4. Conditional architecture preflight

**Reference:** [ARCHITECTURE_PREFLIGHT.md](<../../../Project CI/Revamp Project System/ARCHITECTURE_PREFLIGHT.md>)

**Read mode:** FULL_FILE

**Owner:** Specialization of CI sections 5, 6, 11, 12, 13 and 14; no independent authority.

**Activation conditions:** Under either selected ID, only when the actual current/downstream proposal materially adds or changes structural execution surfaces or boundaries; includes language/runtime/package-manager substitutions during implementation.

**Exclusions:** No activation from keywords, mere mention, explanation of existing architecture, non-changing examples/hypotheticals or independent tasks without a structural proposal.

**Timing:** After task selection and inspection of the current target plus any materially needed context; before presenting the structural proposal or continuing a structural stack change. Reassess per task/proposal change; no persistent activation.

**Limits:** One aggregate pass over the current proposal, not per-component recursive control creation. ID1 stays ID1; ID2 stays AUTHORING under [AT_R.md](<../../../Project CI/Revamp Project System/AT_R.md>). Replaces no CI, authoring, repository/history or CURRENT responsibility; grants no scope/Git authority and creates no multi-ID composition.

**If required evidence or the reference is unavailable:** If triggered but the reference or material evidence is unavailable, report the exact gap and defer only dependent structural conclusions/changes; continue independent work without inventing a pass.

## 5. Conditional repository preflight

**Repository URL:** https://github.com/lead21pc/ChatGPT-Creative-Workshops

**Reference:** main unless the user specifies another target

**Activation conditions:** Substantive repository/system-dependent Revamp work in either ID; independent tasks, mere mention or analogy do not activate this procedure.

**Timing:** After reading this Router and before History, CURRENT recovery or dependent conclusions. Inspect current target implementation and relevant available runtime evidence before forming or evaluating a solution.

**Read scope:** Inspect the repository's current relevant primary sources, controls, implementation and explicit decision/status records; follow direct dependencies as needed. A repo landing page, listing, filename, summary or old recollection is not sufficient. No mandatory whole-repository read.

**Local and remote state:** When working in this repository, inspect its current local working tree including relevant dirty dependencies, record branch/HEAD and remote relation when known; distinguish local from remote state. Do not substitute an older remote snapshot for newer local work.

**Proposal comparison:** Compare each proposed change with relevant current accepted decisions and implemented behavior; cite source paths/sections and classify already satisfied, genuine gap or conflict. Do not re-propose adopted behavior as new. Reopen only for new contrary evidence, current divergence or explicit user reconsideration; accepted/implemented does not prove live verification. File presence alone does not prove acceptance.

**If access or evidence is unavailable:** If access or relevant evidence is unavailable, report the exact gap and inspected scope. Defer dependent proposal claims until verified; continue only independent work. Do not infer absence or novelty from failed/partial retrieval.

**Limits:** Read/context only; no implementation, commit, push, deployment or architecture expansion authorization. Revamp-only; never inherited by Central Hub.

## 6. Conditional History reference

**Reference:** [HISTORY_AND_WHAT_NOT_TO_DO.md](<../../../Project CI/Revamp Project System/HISTORY_AND_WHAT_NOT_TO_DO.md>)

**Read mode:** FULL_FILE

**Activation conditions:** Only if a prior failure, precedent, provenance or decision materially affects diagnosis, proposal evaluation, regression risk or continuity. Skip when no material historical dependency exists.

**Timing:** After current target/runtime inspection; establish relevance from the task and current evidence before loading.

**Role:** Historical evidence, failure provenance, prior mechanisms and regression reference. Compare mechanisms and operating conditions; treat cross-runtime applicability as unestablished unless supported by current evidence.

**Exclusions:** Not current workstream state, repository authority, implementation authorization, canon, a second Router, CURRENT replacement, default failure distribution or global memory.

### Invariants

- HISTORY != CURRENT STATE; PAST FAILURE != PRESENT FAILURE.
- WARNING != AUTHORIZATION; GENEALOGY != REQUIRED ARCHITECTURE.
- HISTORICAL PAIN != PERMANENT MAXIMUM CONTROL.

**Limits:** Does not create handoff matches or authorize implementation, commit, push, deployment or architectural expansion. Never inherited by Central Hub.

**If the required History reference is unavailable:** If materially needed but missing/unreadable, name the reference and defer only conclusions that depend on it. Do not invent history or substitute CURRENT for historical evidence.

## 7. CURRENT selection, continuity and failure handling

### Selection rules

- After establishing the current task baseline (and consulting History only if materially relevant), load a handoff only if prior workstream continuity still materially affects the task and current evidence does not sufficiently provide it.
- REPOSITORY SUFFICIENCY != HANDOFF REQUIREMENT; WORKSTREAM RELEVANCE != HANDOFF NECESSITY; WORKSTREAM MATCH != HANDOFF LOAD; HANDOFF PRESENCE != HANDOFF NECESSITY.
- Repository/runtime evidence may suffice: no CURRENT load is required merely to check active versions, architecture, implementation, file contents or branch/HEAD. Skipping unnecessary handoffs is complete preflight.
- Continuity may be needed for unresolved reasoning, decision rationale/conditions, blockers, accepted-but-unimplemented work, proposal status, verification attribution or conflicts not sufficiently recorded in current primary sources, or explicit continuation requests. Match the needed prior state, not keywords alone.
- HANDOFF PRESENCE != ACTIVATION; MENTION != MATCH; ANALOGY != MATCH.
- CO-OCCURRENCE != RELEVANCE; SHARED REPOSITORY != SHARED TASK STATE.
- Select every needed continuity match for separate task portions; keep their states scoped.
- Leave unrelated handoffs unloaded; no persistent activation between tasks.
- No match is normal: continue the normal Revamp workflow.
- If continuity remains necessary but no valid entry/source supplies it, report UNKNOWN / the continuity gap; do not invent a prior decision. NOT FOUND != FALSE.
- Route only to explicit entries below. Add an entry only for an actual justified CURRENT file; no speculative inventory.
- Use stable CURRENT targets, never version or timestamp discovery. CURRENT FILE = ACTIVE HANDOFF; GIT HISTORY = HANDOFF HISTORY.

### Missing or unreadable Router or selected handoff

- If this Router is missing/unreadable, report it and do not invent routing or prior state; continue independent work only.
- If a selected handoff is missing/unreadable, name its exact path; do not invent state or substitute another handoff. Continue only independent task portions.

### Authority, reconciliation, staleness and Central Hub boundaries

- CI owns evidence precedence, status preservation and authorized handoff updates; this Router only selects task paths and sources, never grants authority.
- For current implementation/artifact claims, current repository/runtime evidence takes precedence over older handoff records. Reconcile loaded continuity against that baseline; mark only affected claims STALE / CONFLICTED. Preserve valid rationale, prior decisions, unresolved questions and verification attribution. CURRENT IMPLEMENTATION != COMPLETE PRIOR DECISION HISTORY.
- CURRENT HANDOFF = BOUNDED WORKSTREAM CONTINUITY; HANDOFF != GLOBAL REPOSITORY SNAPSHOT. Shared version pins describe the recorded workstream point, not permanent current shared-stack authority. STALE SHARED VERSION PIN != STALE ENTIRE HANDOFF. Unrelated shared-stack changes do not require rewriting every handoff.
- Revamp may track work on Central Hub; no repository/history preflight, Router, handoff CI rules, CURRENT files or loading behavior may be installed/inherited inside Central Hub.

## 8. Current handoff entries

### revamp_system

**File:** [Handoffs/REVAMP_SYSTEM_CURRENT.md](<../../../Project CI/Revamp Project System/Handoffs/REVAMP_SYSTEM_CURRENT.md>)

**Status:** active

#### Applies to this entry

- Revamp CI, cross-chat handoff routing, template, work-state continuity or route tests: prior Revamp-system state materially affects the task.

#### Ignore this entry when

- Current repository/runtime evidence suffices and no prior workstream continuity is needed, even when Revamp-system work is relevant.
- Revamp is merely mentioned or used as an analogy.
- The task concerns another workstream without a material Revamp-system dependency.
- Unrelated repository cleanup, FTH design or Central Hub migration.
- The task is inside Central Hub Project rather than a Revamp task.
