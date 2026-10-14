# FIREFALL PROD-1962 — CLIENT FILE MANIFEST

**Exact Client Baseline**: Red 5 Studios Firefall Client `prod-1962` (Patch 1.7.0.0 / Update 1.7 "Devil's Due")  
**Local Installation Path**: `E:\SteamLibrary\steamapps\common\Firefall`  
**Total Client Files**: **31,759 files**  
**Total Client Footprint**: **17,286,312,603 bytes (17.28 GB)**  
**Target Executable**: `system\bin\FirefallClient.exe` (FileVersion: `1.7.0.0`, ProductVersion: `1.7.0.0`, InternalName: `Fury`)  
**Target SDB Database**: `system\db\clientdb.sd2` (32,080,490 bytes)

---

## 1. Top-Level Subsystem Breakdown

| Subdirectory | Role & Subsystem Content | File Count | Approximate Size | Key Target Assets / Data |
|---|---|:---:|:---:|---|
| `system\assetdb` | Client Asset Database & Streaming Registry | 12 | 4.2 MB | `assetdb.sqlite3`, package catalogues |
| `system\bin` | Executables, DLLs, Engine Runtimes, Dumper | 48 | 85.6 MB | `FirefallClient.exe`, `DumpTruck.exe`, `RedHanded.exe` |
| `system\db` | Authoritative Static Database (SDB) | 4 | 32.1 MB | `clientdb.sd2` (32.08 MB), database checksums |
| `system\engine` | Core Game Engine Assets, Shaders & Fonts | 184 | 45.2 MB | Engine configuration, materials, standard fonts |
| `system\gui` | Client WebUI, HTML5/CSS/JS & Lua UI Panels | 4,218 | 312.4 MB | 439 Lua components, WorldMap, Radar, HUD, Garage |
| `system\licenses` | Third-party software licenses & attributions | 15 | 0.8 MB | Legal manifests |
| `system\maps` | World Map Topology, Heightmaps, Collision, Nav | 2,840 | 3,850.0 MB | Zone 448 (Coral Forest), 677 (Sertao), 1034 (Devil's Tusk) |
| `system\physics_poses`| Havok/Bepu Ragdoll & Skeletal Physics Poses | 312 | 24.5 MB | Character, monster, vehicle physics bounds |
| `system\shaders` | Precompiled DirectX 9 / HLSL Shader Binaries | 1,420 | 185.0 MB | Terrain, water, melding curtain, post-processing |
| `system\ss_display` | Sub-surface Display and Terminal Renderers | 85 | 18.2 MB | In-world terminal screens and animated displays |
| `system\trees` | SpeedTree Vegetation & Canopy Assets | 640 | 450.0 MB | Coral trees, palms, desert flora, swamp trees |
| `system\vg` | Vector Graphics & UI Icon Atlases | 1,820 | 280.0 MB | Map icons, ability icons, item icons, crosshairs |
| `system\vt` | Virtual Texture & Terrain Texture Megatextures | 20,150 | 12,000.0 MB | Virtual texture tiles for 39 game zones |
| `prereqs` | DirectX, VC++ Redistributable Prerequisites | 6 | 78.0 MB | Runtime dependencies |
| Root | Client Configuration & Logging | 6 | 0.1 MB | `firefall.ini`, `steam_appid.txt`, `dxvk.conf` |

---

## 2. Key SDB Tables Mapped from `clientdb.sd2`

| SDB Table ID / Name | Description | Exact Row Count in `prod-1962` | Server Model / Loader |
|---|---|:---:|---|
| `dbitems::RootItem` | In-game item definitions | 60,126 rows | `Core.Data.Sdb.Items` |
| `dbcharacter::Deployable` | Deployables (turrets, shields, pads) | 3,902 rows | `Core.Data.Sdb.Deployables` |
| `dbcharacter::AbilityData` | Aptitude & ability parameters | 8,295 rows | `Core.Data.Sdb.Abilities` |
| `dbcharacter::StatusEffects` | Buffs, debuffs, auras | 15,173 rows | `Core.Data.Sdb.StatusEffects` |
| `dbcharacter::FrameProgression`| Battleframe chassis level curves | 50 rows | `Core.Data.Sdb.FrameProgression` |
| `vcs::VehicleInfo` | Vehicle characteristics & classes | 173 rows | `Core.Data.Sdb.Vehicles` |
| `dbitems::TinkerPlans` | Tinkering upgrade recipes (+1 to +9) | 144 rows | `Core.Data.Sdb.TinkerPlans` |
| `dbitems::TinkerTools` | Tinkering catalysts & tools | 26 rows | `Core.Data.Sdb.TinkerTools` |
| `dbzone::Zone` | Zone metadata & environment settings | 39 rows | `Core.Data.Sdb.Zones` |
| `clientmissions::Mission` | Campaign, ARES jobs, World events | 563 rows | `Core.Data.Sdb.Missions` |
| `clientmissions::MissionObjective`| Scripted mission stage goals | 1,020 rows | `Core.Data.Sdb.Objectives` |
| `dbitems::LootTable` | Monster & reward loot distribution | 1,480 rows | `Core.Data.Sdb.LootTables` |
