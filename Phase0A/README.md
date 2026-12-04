# Rimfolk Phase 0A

A standalone single-pawn control prototype for an established RimWorld colony. The owner acceptance test uses Windows, Steam, RimWorld 1.7, all DLC enabled and RimSort. Use a separate copy of the colony save for testing.

## Install with RimSort

1. Close RimWorld. In RimSort settings, check the game's installation path and local Mods folder. For Steam this is typically `<Steam library>\steamapps\common\RimWorld\Mods`. Use the folder configured for your installation.
2. Extract the installable ZIP so the local Mods folder contains `RimfolkPhase0A\About\About.xml` and `RimfolkPhase0A\Assemblies\Rimfolk.Phase0A.dll`. If GitHub Actions downloads an outer artifact ZIP, open it and extract the inner `Rimfolk-Phase0A-…zip`.
3. Install the [RimWorld 1.7 Harmony mod v3.0.4.0](https://github.com/pardeike/HarmonyRimWorld/releases/tag/v3.0.4.0) or the matching Workshop version. Keep one active copy of Harmony and Phase 0A per package ID. Put Harmony before Core and this mod after the DLC. Keep all DLC enabled and use only Harmony and Phase 0A as test mods.
4. Refresh or rescan in RimSort, enable **Rimfolk Phase 0A**, check dependency and load-order warnings, save/apply the list, and launch the game.
5. Load the test save, select one free, conscious colonist on the current map and click **Designate selected pawn** in the Phase 0A panel. The panel shows the PC's name. Use vanilla draft, movement and contextual orders with that pawn selected alone.

To update, close the game and move the old mod folder outside RimSort's scanned paths before extracting its replacement. To remove it, close the game, disable it in RimSort, save/apply the list and remove the folder. To roll back, restore one previous mod folder and load the matching backup save. Save a separate copy before enabling the prototype and use that backup for a clean return to vanilla. Removing the mod discards the stored PC assignment when the game is saved again. Mod-list mismatch warnings may appear.

## Recovery and implementation choices

- PC identity is a saved pawn reference plus a saved record that a designation occurred. Death, despawn, downing, a mental break, captivity and viewing a different map can leave the PC unavailable. Control stays locked until that pawn becomes available or the owner explicitly chooses a replacement.
- Enable RimWorld Development Mode in Options to reveal **Dev override OFF · unlock**. The override restores vanilla controls for setup and troubleshooting. To replace the PC, select a valid colonist, click **Designate selected pawn**, then click **Dev override ON · re-lock** and turn Development Mode off. The override resets on reload and when Development Mode is turned off. Loading a restricted save and re-locking undraft spawned free colonists other than the PC and clear active targeting and designators.
- Harmony guards normal UI entry points. Draft and selected-object commands require the PC alone. Mixed selections remain inspectable and issue no orders. Map and world right-click routes, main-tab activation, designator selection, object commands and editable inspection tabs are restricted. The PC uses vanilla jobs and drafting. Existing bills, allowed areas, schedules and policies can still drive autonomous work.
- The prototype deliberately narrows the visible map inspection tabs to Gear, Health, Bio, Needs and Social where vanilla normally provides them. It removes surgery scheduling and world inspection sub-tabs while locked. Colony-wide configuration, including the PC's work priorities, schedule, policies, and research projects, is handled in override. Clinical treatment and existing jobs continue through vanilla systems.

## Known limitations

- Development tools, console/debug actions, third-party interfaces and scripts can bypass UI restrictions. Leave Development Mode off during ordinary play. This prototype does not enforce authority in the simulation.
- Specialized DLC dialogs and world/quest interactions outside the guarded routes need in-game coverage. Policy here is for an established map colony. Caravan, gravship, mechanitor and other specialized control flows are outside the supported play loop. PC actions such as trading through a PC-initiated interaction can affect shared colony resources.
- There is no new AI to replace player responsibilities. Set up work priorities, bills, schedules and policies before locking as needed. The project has no official Combat Extended support.
- The panel uses a fixed position near the upper-right of the map UI. Verify it remains usable at the owner's resolution and UI scale.

## Automated validation

`Phase0A/build.sh` runs on Linux with .NET 10, Python 3, curl, zip and unzip. The GitHub Actions workflow uses the repository's Observer build and artifact pattern. It compiles with warnings treated as errors against Krafs RimWorld references **1.7.5028** and the checksum-pinned **1.7** assembly from Harmony mod **3.0.4.0**. The metadata test checks every declared Harmony target and hook parameter binding. The ZIP test checks archive integrity, exact installable layout, dependencies, version, assembly presence and commit provenance. The archive contains only the prototype assembly, metadata, these instructions and build information.

The Actions job reports the ZIP checksum and publishes the installable ZIP for the tested commit. These checks use reference metadata. Actual Harmony patch application, RimSort detection and gameplay are owner acceptance tests below.

## Required in-game acceptance

Record the exact RimWorld and Harmony versions, DLC and mod list, ZIP build commit, save or scenario used, and pass/fail per check. Capture any red errors from Player.log and the steps that produce them. Keep Development Mode off except in the recovery and setup checks.

| Test | Expected result |
| --- | --- |
| Install and launch | RimSort detects a single Phase 0A installation and resolves dependencies. The game and a copy of an established vanilla save load with Harmony and all DLC enabled and without prototype startup errors. |
| Initial lock and designation | With no assigned PC, selecting other colonists or opening management confers no authority. Select one eligible colonist and designate them. Verify the visible PC name and that ordinary play cannot reassign it. |
| PC control | Use the draft gizmo and draft hotkey, a drafted move, forced melee or ranged attack with targeting, and an undrafted right-click job. Verify commands affect the PC. Undraft and verify idle work resumes. |
| Other pawns | Select another colonist directly and via the bar. Verify read-only inspection, including health and gear. Try draft button/hotkey, fire/hold fire, move, prioritize work, gear drop/ingest and surgery. Verify these actions do not change the pawn or queue orders. |
| Mixed selections | Repeat with box select and shift-select in both orders, plus two non-PC pawns. Test draft hotkey, right-click, shift-queued move and an active targeter followed by changing selection. Only PC-alone selection can give orders. |
| Colony-wide controls | Try Architect, Work, Schedule, Assign, Animals, Research, Quests and DLC equivalents with mouse and configured hotkeys. Inspect existing blueprints, bills, zones, storage, doors, devices, animals and world objects. Verify there are no edit/management actions through ordinary inspection, context or reverse-designation routes. Check letter and alert shortcuts for direct mutations. |
| Vanilla autonomy and navigation | With existing jobs/bills and an undrafted PC, watch other colonists eat, rest and work while the PC can take idle jobs. Test camera pan/zoom, selecting and inspecting other pawns and objects, pause, speed hotkeys, map/world navigation and the game menu. |
| Save/load | Save and reload the assigned colony. Verify the same PC name and command rights. Save with override on and reload; verify restrictions return. |
| Unavailable PC and recovery | Down or kill the PC on a test copy. Confirm no implicit transfer, the unavailable status, and continued inspection/time controls. For temporary unavailability verify the original pawn regains control on recovery. For death, repeat after save/load and explicitly replace the PC via Dev override. |
| Developer override | Turn Development Mode on and enable override. Check vanilla draft, management and editing are available. Re-lock and verify restricted controls return and non-PC test drafts are cleared. Repeat by turning Development Mode off directly. |
| Disable and roll back | Disable the mod in RimSort and load the original backup. Verify vanilla controls are available and no duplicate package ID appears on reinstall. |
