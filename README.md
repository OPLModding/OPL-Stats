# OPL Stats

Stats and analytics mod for Puck, maintained by OPL Modding.

The mod provides live player and team statistics, play-by-play exports, expected-goals scoring, boxscore UI support, and client-side network performance reporting from the game’s F5 advanced debug diagnostics.

## Repository layout

- `OPLStats_Stats/` — core stats, tracking, networking, and export implementation.
- `OPLStats_Stats.Configs/` — client, server, and expected-goals configuration.
- `Codebase/` and `Codebase.Configs/` — shared game integration helpers.
- `config/doma_stats/xg_model.json` — bundled expected-goals model.

Generated builds, local game assemblies, decompilation output, and machine-specific analysis are intentionally excluded from version control.

## Build prerequisites

1. Install the .NET SDK with .NET Framework 4.8 targeting support.
2. Install Puck and ensure its managed assemblies are available under the standard Steam installation path, or override `PuckGameDir`/`PuckManagedDir` when building.
3. Keep `config/doma_stats/xg_model.json` present. The model is required by the build and is bundled with deployment.

The build resolves game references from `PuckManagedDir` before any other location. Archived or decompiled DLLs in the workspace must not be used as build references. The build fails early if the current `Puck.dll`, `Puck.Core.dll`, or `Puck.UI.dll` is missing.

Build without deployment:

```powershell
dotnet build DomaStatsBranch.csproj -c Release -p:DeployOnBuild=false
```

Deploy to the local Puck plugins folder:

```powershell
dotnet build DomaStatsBranch.csproj -c Release -p:DeployOnBuild=true
```

The deployment target copies the plugin DLL and `xg_model.json` to the configured Puck plugins directory. The game should be closed before replacing a loaded plugin.

For a B1572 Workshop upload, deploy into the content folder's `B1572` subdirectory by setting `PluginDeployDir` to that subdirectory. Keep `DomaStatsBranch.dll` and `xg_model.json` together there. Puck uses the `B1572` directory name to declare compatibility with B1572 hotfix builds, including B1572.4.

## Hit tracking

Hits are counted once per knockdown during live play on a dedicated server. A player remains down while either `HasSlipped` or `HasFallen` is true; standing up permits another hit. On B1572, `HasFallen` is a property, so the state helpers read the current game API directly. With OPLSkating's legacy body hits enabled, repeat tackles may extend a knockdown without awarding another OPL Stats hit. Puck's native counter can count those repeat tackles separately.

Run the hit-state regression checks against the production helpers and installed game API:

```powershell
dotnet run --project Verification/HitTracking/HitTracking.Verification.csproj -c Release
```

## Exports

Tracked games use the following dated game reference naming convention. Player stats, play by play logs, and network diagnostics for each player are written separately as:

```text
{server}_{game-reference}_stats.json
{server}_{game-reference}_playbyplay.csv
{server}_{game-reference}_network_performance.json
```

The export contains per-player reports for each period, including application frame timing, network traffic/ping/stalls, and object synchronization health. Client reports are aggregated locally and sent at period boundaries; the server rewrites the same game JSON as reports arrive.

## Reliable shot and save tracking

Dedicated servers enable `EnableReliableShotTracking` by default in `config/doma_stats/serverconfig.json`. Restart the plugin/server after changing this setting. Setting it to `false` restores Puck's native shot tracker and the mod's legacy save breakdown logic.

`SogTolerance` in the same server config defaults to `0.35` game units. It adds that amount on each side and above the projected goal opening, in addition to the physical puck collider's world-space half-width/half-height. The standard mesh puck is supported; the auxiliary net-cloth sphere is excluded. Set `SogTolerance` to `0` for just the physical puck allowance, or any finite nonnegative value to adjust it. Existing config files acquire the default on startup; negative/non-finite values revert to `0.35`. Restart the plugin/server after editing it. The setting only affects reliable on-target classification: an actual goalie stop or goal is still required for SOG, and native goal detection/shot-attempt margins are unchanged (an on-target release always qualifies as an attempt).

```json
"EnableReliableShotTracking": true,
"SogTolerance": 0.35
```

The tracker uses Puck's release classifier, trajectory prediction, goal geometry, and normal stat recording API. Its per-puck ledger replaces the native shot resolution bookkeeping while enabled, so the game and mod do not both award the same shot/save. It captures pre-simulation velocity and physical goalie contacts, recovers goal-bound attempts with a fresh known shooter even when a release/touch notification is missed, and resolves rebounds separately. A same-shot dribbling goal retracts its save without adding another SOG. Replay pucks and external shootouts are excluded.

Physical stick exits retain their original simulation time/step in an eight-entry ring per puck. Delayed native releases merge into their original contact episode, including already confirmed saves, rather than creating another shot. A sample taken before the launch or a same-step stick impulse cannot overturn a valid on-target release. Inconclusive goalie contacts retain their first surface evidence until the launch arrives. A later stick touch or newer release can establish a rebound; incidental attacking body brushes and repeated same-step reports cannot establish another attempt by themselves.

The release hook also covers a shot released while Puck still reports a stick claim; native Puck would otherwise skip `HandleStickRelease`. It only takes ownership when the release is classified as a shot or is within the configured on-target geometry, leaving ordinary pass/non-shot releases on the native path.

If a body redirect changes the native goal scorer within that same episode, its existing owned attempt/SOG credits move to the scorer. Team totals and the shot ID stay intact; a previously confirmed save is retracted, and goal corrections retain the new credit owner's role.

Stick/pad/body classification uses the actual collider and component hierarchy, with cached collider mappings. Different surfaces in the same physics step are retained as `Unknown`; a later stick clearance does not overwrite an earlier pad contact. Unknown saves still count toward total saves and SV%, and exports include `unclassifiedSaves` rather than assuming they were body saves. Play-by-play CSV appends a `shotId` column linking a shot to its save/block; snapshot copies preserve this ID.

The production path keeps bounded contact buffers per puck and updates save categories incrementally. It does not scan the match's save history or transmit raw contacts to clients. `TrackingDiagnosticLogging` includes resolved shot IDs/outcomes when investigating a recording.

Successful blocks update Puck's native total, the mod's live block cache, and the existing client block messages. Reliable-tracking server snapshots read the native block total for both connected and disconnected players, so live/final JSON exports do not depend on whether a player has left. Repeated publication copies the total and does not count another block.

Run the deterministic ledger scenarios and installed-game binding checks without launching Unity:

```powershell
dotnet run --project Verification/ShotTracking/ShotTracking.Verification.csproj -c Release
```

These checks cover accounting, surface ambiguity, missed/delayed releases, delivery-order permutations, stale incoming samples, rebounds, body brushes, dribbling goals, independent pucks, server config round trips, tolerance boundaries, tick-rate independence, and managed allocations in the ledger's pending-update path. They do not replace in-game collider validation or full server performance profiling. For a nonstandard game installation, set `PUCK_MANAGED_DIR` before running the binding checks.

Block publication and snapshot selection have separate regression checks using the production counter code with a simulated native registry:

```powershell
dotnet run --project Verification/BlockTracking/BlockTracking.Verification.csproj -c Release
```

## Stat reconciliation and export format

New exports use `exportSchemaVersion: 2` and `teamLabelConvention: "native"`. Red/Blue labels and team totals now refer to Puck's actual teams in both JSON and CSV. CSV keeps its existing columns and appends `goalId`, `hasReleaseGeometry` and `exportSchemaVersion` after `shotId`. Consumers that compensated for the old colour inversion should stop doing so for version 2. Historical files are not rewritten. `scoreState` keeps its existing numeric convention: opponent score first on player events, Blue-Red on neutral/game-end events. The xG score-differential input and final-score parser retain that convention.

Goals are committed from an accepted native goal record, or a ruleset notification followed by its corresponding score increase. Stable goal/shot IDs join the goal list to its events. Duplicate notifications do not award another goal or shot. The goal-time roster supplies plus/minus even if the shot event was missed; shot attempts retain their release-time roster. A recovered goal without a known release is retained in attempts/SOG but marked `hasReleaseGeometry=false` and excluded from xG rather than using an invented release position.

Missing native shot credits are repaired only when the existing native total is fully accounted for by known credits. Extra unlinked native activity is preserved. Goal/assist exports use confirmed goal records when the mod has observed the match from its start; a plugin enabled midmatch retains available official totals. SOG exports retain native shots and enforce the minimum proven by confirmed credited goals.

The goal audit reports aggregate discrepancies instead of deleting the latest goal or assist to force totals to agree. Removing a specifically identified goal reconciles its linked event, owned native goal/assist/goalie credits, owned shot credits and live notifications. Independent release attempts/saves are retained; an unsupported outcome becomes `unresolved`, not an invented save. Native match resets freeze/export the old result before clearing the related mod state. Manual score edits do not manufacture player credits. Faceoff tracking rules are unchanged.

Turnovers and takeaways retain the existing possession criteria and one-second cooldown. Both counters and both events now commit together, use the returned event identities for backdated insertion, and cancel together only for the same puck, period, play and lost possession. Current-play history covers the full five-second cancellation window, resets clear cooldowns, and exports use the committed mod totals for connected and disconnected players.

Run the reconciliation regressions against production bookkeeping, event models, snapshot copies and team export mapping (with simulated Unity/native services):

```powershell
dotnet run --project Verification/Reconciliation/Reconciliation.Verification.csproj -c Release
```

Optionally append the December 10-11 investigation archive directory to exercise its 15 matched game fixtures. These checks validate the recorded rosters and recovery/correction bookkeeping, not a physics replay. A dedicated-server smoke test is still needed for real callback ordering, scoring/restarts, substitutions and existing client integrations. No complete Unity runtime or server performance profile is implied by these regressions.
