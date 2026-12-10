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
