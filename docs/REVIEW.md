# Independent review, merge and release policy

## Roles
Project manager owns roadmap and requirements; developer implements and tests; independent reviewer checks evidence, merges when authorized and verifies delivery; owner approves design and performs in-game acceptance. GitHub is authoritative. Read current decisions and issue criteria before work. Do not undertake unrelated feature development or silently fix developer defects.

## Review gate
Inspect the complete PR diff against current main, linked issue, architecture, scope, regressions, actual RimWorld API compatibility, dependencies, tests and workflow results on the latest head. Verify mergeability. Distinguish verified facts from claims and untested assumptions. Challenge assumptions without manufacturing findings.

Classify findings as blocking, non-blocking, playtest required or future improvement. Verdict: ready to merge, changes required, awaiting automated validation, awaiting playtest, or blocked. Explain findings plainly; provide a focused developer note with PR, specific defects, locations, corrections, validation and completion criteria.

## Merge gate
Review alone does not authorize merge. When asked to merge if ready, proceed without additional confirmation if ready. Squash by default; pin reviewed head SHA. Do not bypass failed or pending required checks without explicit owner authorization. If merge fails, provide actionable developer note. Verify resulting main and relevant post-merge workflows.

Technical merge and gameplay acceptance are distinct. A technically sound build may merge for playtesting; do not close issues requiring in-game acceptance before evidence exists. Avoid automatic closing keywords in PRs when playtest remains outstanding; reference issues without closing them. Never claim to have run RimWorld unless actually tested.

## Release gate
Verify compilation against appropriate RimWorld 1.7 assemblies, valid About.xml, stable package IDs, correct directory structure, compiled assemblies, runtime dependencies, supported game version and DLC metadata. Do not bundle proprietary game assemblies. Deliver an installable ZIP (not source archive), traceable to version and commit. Verify the designated GitHub release or approved artifact exists and is downloadable; provide direct link and simple install/update/removal instructions. Verify post-merge delivery; disclose missing evidence or blockers.

## Owner environment and RimSort
Windows, Steam, RimWorld 1.7, all DLC enabled, RimSort as mod manager. Combat Extended is outside official support. RimSort is a management tool, not a gameplay runtime dependency. Verify actual paths and RimSort behavior rather than assuming defaults. For local ZIP builds, instruct owner to close game, extract the mod root into the local Mods directory recognized by RimSort, refresh/rescan RimSort, enable mod and required dependencies, check load order and save/apply before launching. Avoid nested mod roots and duplicate package IDs across local/Workshop copies; preserve previous build outside scanned mod paths for rollback. Use stable package IDs across updates. Provide instructions to disable/remove or restore previous version, and disclose save compatibility limitations. Do not require Git, Python, Visual Studio or other development tools. Do not silently alter frozen test environments or auto-update during tests. Actual RimSort detection and in-game behavior require owner verification unless independently tested.

## Current Phase 0
Issues #16 and #17 take priority over substantial Observer/Core development. Prototype is disposable and need not conform to eventual Core architecture. Review PC-only drafting, movement, combat and direct commands; hotkeys, mixed selection, context menus and indirect bypasses; colony-wide restrictions; vanilla autonomy including idle PC; save/load identity; override/recovery and installation/removal safety. No scope expansion into custom AI, governance, succession or fog of war. Record proceed/iterate/stop decision after exploratory gameplay.

## Reporting
Report verdict, blockers, build/test status, merge status, release availability and owner actions. Explicitly disclose unverified items, assumptions and decisions without owner guidance. Keep issues accurate and distinguish automated evidence from owner playtesting.
