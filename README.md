# PIN - Pirate Intelligence Network

The Accord may think their Shared Intelligence Network is unique and impenetrable, but not everyone agrees with their restricted access and constant surveillance. That's why PIN, the Pirate Intelligence Network, has been created.

*Fight the Accord - Kill the Chosen*

> **Server Reconstitution & Core Engine Modernization**  
> Maintained by **MSDOS10** (Discord: `therealcopper`) — Targeting client `prod-1962` (Patch 1.6 - 1.7) parity.

---

https://user-images.githubusercontent.com/920861/134824107-03e9f99c-b420-47c7-b742-efe68967161c.mp4

---

## Project Status & Architecture Overview

PIN is a high-performance, server-authoritative reconstitution of the Firefall dedicated server stack, engineered in C# (.NET 9) to power client `prod-1962` (Patch 1.6 - 1.7).

### Core Systems & Implemented Capabilities

- **Networking & Dual-Protocol Multiplexing**:
  - Full matrix handshake and poke protocol (`MatrixPacketPoke`).
  - Game Server Socket (GSS) 4-channel multiplexing (Control, Matrix, ReliableGss, UnreliableGss).
  - Split packet reassembly with XOR resend mask handling.
  - High-performance AeroMessages view replication and controller dispatch.
  - Protocol fuzzing hardening with malformed packet isolation.
- **World Entry, Sharding & Dynamic Streaming**:
  - Multi-zone loading and instance assignment via `WebHostManager`.
  - Client state machine management (`Connecting` -> `Connected` -> `Playing`).
  - Seamless border transition service (`ZoneTransitionService`, `ZoneBorderTransition`) with debounce cooldowns and GM warp (`zone <id>`).
- **Movement, Physics & Vehicles**:
  - 3D spatial positioning, movement relay, and pose estimation.
  - Jetpack thrust and energy consumption synchronization.
  - Glider aerodynamics and glide state management.
  - BepuPhysics2 integration for terrain collision meshes and raycasting.
  - Server-authoritative anti-cheat position and velocity clamping.
  - Multi-passenger vehicle synchronization (LGVs and MGVs) with driver/gunner/passenger pose replication.
  - Vehicle collision damage modeling (`ReceiveCollisionDamage`), shield/health absorption, and emergency occupant ejection on fatal destruction.
- **Combat & Damage Simulation**:
  - Ballistic projectile trajectory simulation with gravity, drag, and velocity vectors (`ProjectileSim.cs`).
  - Faction hostility matrix resolution (Accord, Chosen, Bandit, Monster).
  - Hit detection, headshot multipliers, critical strikes, and death rules.
  - SDB armor class damage mitigation curves.
  - Real-time combat feedback replication (`TookDebugHit`, combat log).
- **Aptitude & Abilities Engine (Milestones 1–27 Complete)**:
  - Server-authoritative aptitude execution tree and dynamic command factory.
  - Ability cooldown management (`ResetCooldownsCommand`, `ReduceCooldownsCommand`, `InflictCooldownCommand`).
  - Ability duration and activation pipeline (`ActivationDurationCommand`, `TimedActivationCommand`, `BattleFrameDurationCommand`, `ShootingDurationCommand`, `ForcedMovementDurationCommand`).
  - Faction hostility targeting suite (`TargetHostilesCommand`, `TargetFriendliesCommand`, `TargetByHostilityCommand`).
  - Deployable scaling, vehicle passenger and squad targeting (`DeployableUpgradeCommand`, `TargetOwnedDeployablesCommand`, `TargetPassengersCommand`, `TargetSquadmatesCommand`, `RequireSquadLeaderCommand`).
  - TinyObject simulation and replication (`TinyObjectCreateCommand`, `TinyObjectDestroyCommand`, `TinyObjectUpdateCommand`, `TargetTinyObjectCommand`, `TargetMyTinyObjectsCommand`).
  - Status effects, auras, and tethers (`ApplyClientStatusEffectCommand`, `RemoveClientStatusEffectCommand`, `BombardmentCommand`).
- **AI Engine & NPC Behavior**:
  - 4 Hz tick rate execution loop (`AIEngine.cs`).
  - Monster pack separation forces to prevent entity stacking.
  - Ballistic trajectory prediction and projectile leading for ranged NPCs.
  - Arachnid combat behaviors with leap attacks and burrowing (`AIEngine.Aranha.cs`).
  - NavMesh waypoint graph with A* pathfinding (`NavNode`, `NavMeshService`, `PatrolPathOrder`, `FollowPathOrder`).
  - Specialized Chosen combat tactics (`AIEngine.Chosen.cs`: sniper dynamic backpedal / tactical retreat, juggernaut heavy suppression and ground slam shockwave).
  - Admin PNJ control commands (`pacify`, `npcfx`, `hive`).
- **Encounters & Missions**:
  - Thumper mineral extraction with dynamic wave scaling, drill integrity, and hive eruptions (`HiveIndex.cs`).
  - Mission & achievement tracking (`MissionAndMarkerController.cs`) with 250-item chunking.
  - SDB mission chain loaders (`Mission`, `MissionChain`, `GoldenPath`, `MissionObjective`).
  - Quest tracker progression events (`SendMissionObjectiveUpdated`, `SendMissionStatusChanged`).
  - Encounter and personal map marker management with clean slot recycling.
- **Loot & Economy**:
  - 3D physical world loot drops (`LootObjectView`) upon monster death.
  - Proximity collection protocol (`CollectLoot`), inventory transfer, and collection broadcast.
  - Recursive SDB loot table rolling with item and subtable distributions.
  - Red Bean store backend (`WebHost.Store`, `StoreController`, `StoreProduct`) serving active product catalogs (`GET /products.json`).
  - Marketplace API (`WebHost.Market`) with listing creation, buy order books, token & SDB searches, and fee calculations.
  - Crafting station manufacturing endpoints (`WebHost.InGameApi`, `WebHost.ClientApi`) for workbenches, recipes, and item claims.
- **Vendors & Token Vending Machines (Milestone 28 & 29 Complete)**:
  - Dynamic vendor catalog query and generation (`VendorProductRequest`, `VendorProductsResponse`) with custom and default supply catalogs.
  - Server-authoritative purchasing transactions (`VendorPurchaseRequest`, `VendorPurchaseResponse`) with Crystite / token validation and instant inventory delivery.
  - Token Vending Machine simulation (`VendorTokenMachineRequest`, `VendorTokenMachineResponse`) supporting decoded `TokenMachineAction` (ROLL, REROLL, RICKROLL, COMMIT) and `TokenMachineState` (IDLE, STARTED, ROLLED, ERROR) state machines integrated with SDB loot tables (`dbitems::VendorTokenMachine`, `dbitems::VendorTokenKeyItems`, `dbitems::VendorTokenLootTables`, `dbitems::VendorTokenDisplayItems`).
  - `LootTableScale` reward scaling, client UI 4-slot clamping, and resilient inventory resource updates upon quantity depletion (`Quantity = 0`).
  - Handling of auxiliary client UI commands (`ClientUIEvent`, `DismissTutorialId`).
- **Social & Army Systems**:
  - Full army management with ranks, rosters, applications, and invitations (`IArmyRepository`).
  - Friend lists and online presence broadcasting (`FriendService`).
  - Multi-channel chat relay for global, zone, army, squad, and whisper channels (`WebHost.Chat`, `ChatRelayService`).
- **Persistence & Database**:
  - Relational SQLite / PostgreSQL database schema (`Database/schema/webapi_schema.sql`).
  - Thread-safe dynamic character persistence (`CharactersRepository.cs`).
  - Inventory bag and gear slot mapping with SDB attribute binding.
  - Session logout state saving (`SaveCharacterSession`) for position, health, experience, and play time.
- **Test Coverage & Quality Gate**:
  - Release readiness evidence and remaining gates: [`RELEASE_TODO.md`](RELEASE_TODO.md) and [`research/testing/FINAL_RELEASE_READINESS_20261001.md`](research/testing/FINAL_RELEASE_READINESS_20261001.md).
  - A full analyzer-enabled rebuild reported 1399 warnings on October 1, 2026. Incremental or warning-suppressed builds do not establish zero warnings.
  - Portable server packaging: `Tools/package-release.ps1`; packaged `RELEASE.md` documents initialization and startup. Physical client validation and missing retail scripts still block a complete release.

---

## Server Reconstitution Roadmap

### Phase 0: Initial Audit & Infrastructure
- [x] **0.1**: Repository code audit and build health restoration.
- [~] **0.2**: Release builds compile; analyzer warnings and complete deployment validation remain tracked in `RELEASE_TODO.md`.
- [x] **0.3**: Automated test suite inception (`PIN.Tests` project created).
- [x] **0.4**: Project memory system and documentation initialization.

### Phase 1: Network & Protocol Foundation
- [x] **1.1**: Matrix handshake and poke packet parsing (`MatrixPacketPoke`).
- [x] **1.2**: Game Server Socket (GSS) 4-channel multiplexing (Control, Matrix, ReliableGss, UnreliableGss).
- [x] **1.3**: Split packet reassembly and resend mask XOR handling.
- [x] **1.4**: View replication and controller dispatch via AeroMessages.
- [x] **1.5**: Comprehensive protocol fuzzing and malformed packet tolerance.

### Phase 2: Authentication & Character Management
- [x] **2.1**: Operator API versioning and client configuration (`firefall.ini`).
- [x] **2.2**: Character list retrieval and validation (`CharactersController.GetCharacters`).
- [x] **2.3**: Thread-safe dynamic character persistence (`CharactersRepository.cs`).
- [x] **2.4**: Character creation with race, gender, head, and warpaint validation.
- [x] **2.5**: Character deletion and name availability checks.
- [x] **2.6**: Multi-character SQLite/PostgreSQL relational database schema provider (`Database/schema/webapi_schema.sql` and `SaveCharacterSession`).

### Phase 3: World Entry & Player Lifecycle
- [x] **3.1**: Zone loading and instance assignment via `WebHostManager`.
- [x] **3.2**: `EnterZoneAck` handling and player state machine (`Connecting` -> `Connected` -> `Playing`).
- [x] **3.3**: BaseController and ObserverView replication upon spawn.
- [x] **3.4**: Player respawn lifecycle and outpost return routing.
- [x] **3.5**: Dynamic zone streaming and seamless border transitions (`ZoneTransitionService`, `ZoneBorderTransition`, `MovementRelay` trigger detection, debounce cooldown, and `ZoneServerCommand`).

### Phase 4: Movement & Physics Simulation
- [x] **4.1**: 3D spatial positioning, movement relay, and pose estimation.
- [x] **4.2**: Jetpack thrust and energy consumption synchronization.
- [x] **4.3**: Glider physics integration and glide state management.
- [x] **4.4**: BepuPhysics2 integration for terrain raycasting and collision meshes.
- [x] **4.5**: Server-authoritative anti-cheat position and velocity clamping.
- [x] **4.6**: Multi-passenger vehicle synchronization, collision damage impact replication, and occupant ejection on fatal vehicle destruction (`MovementRelay`, `VehicleEntity`, `DamageSystem`, `Controllers/Vehicle/BaseController.cs`).

### Phase 5: AI Engine & NPC Behavior
- [x] **5.1**: NPC tick execution at 4 Hz (`AIEngine.cs`).
- [x] **5.2**: Separation behavior to prevent monster stacking.
- [x] **5.3**: Ballistic trajectory prediction and projectile leading.
- [x] **5.4**: Arachnid-specific combat AI and leap attacks (`AIEngine.Aranha.cs`).
- [x] **5.5**: Admin PNJ control commands (`pacify`, `npcfx`, `hive`).
- [x] **5.6**: Humanoid NPC pathfinding with NavMesh query support (`NavNode`, `NavMeshService` A* search, waypoint graph, `PatrolPathOrder`, and `FollowPathOrder` in `AIEngine.cs`).
- [x] **5.7**: Chosen & humanoid NPC archetype combat tactics (`AIEngine.Chosen.cs`: sniper backpedal/tactical retreat, juggernaut heavy suppression & ground slam shockwave, null-safe faction hostility matrix resolution).

### Phase 6: Combat & Damage System
- [x] **6.1**: Weapon simulation and firing modes (`WeaponSim.cs`).
- [x] **6.2**: Projectile trajectory simulation (`ProjectileSim.cs`).
- [x] **6.3**: Faction hostility resolution (Accord, Chosen, Bandit, Monster).
- [x] **6.4**: Damage application, headshots, critical hits, and death rules.
- [x] **6.5**: Hit feedback replication (`TookDebugHit`, combat log).
- [x] **6.6**: Full SDB armor class damage mitigation curves.

### Phase 7: Aptitude & Abilities (Milestones 1–27)
- [x] **7.1**: Aptitude execution tree and command factory.
- [x] **7.2**: `InflictDamageCommand` & `InflictCooldownCommand`.
- [x] **7.3**: `BombardmentCommand` artillery burst queuing.
- [x] **7.4**: `DeployableUpgradeCommand` level and scaling progression.
- [x] **7.5**: `ApplyClientStatusEffectCommand` & `RemoveClientStatusEffectCommand`.
- [x] **7.6**: Remaining aura and tether aptitude commands.
- [x] **7.7**: Faction hostility targeting commands (`TargetHostilesCommand`, `TargetFriendliesCommand`, `TargetByHostilityCommand` with FilterType 0..5, ExcludeMode, CompareFromInitiator, and entity ownership/initiator filtering).
- [x] **7.8**: TinyObject lifecycle, replication and targeting commands (`TinyObjectCreateCommand`, `TinyObjectDestroyCommand`, `TinyObjectUpdateCommand`, `TargetTinyObjectCommand`, `TargetMyTinyObjectsCommand`, `TargetByObjectTypeCommand` Tinyobject support, container index allocation, and cascading entity cleanup on character removal).
- [x] **7.9**: Ability cooldown management aptitude commands (`InflictCooldownCommand`, `ResetCooldownsCommand`, `ReduceCooldownsCommand` with `Character_CombatView` ability slot cooldown manipulation, type/slot filtering, context clamping, and factory registration).
- [x] **7.10**: Deployable upgrade, vehicle passenger, and squad targeting commands (`DeployableUpgradeCommand`, `TargetOwnedDeployablesCommand`, `TargetPassengersCommand`, `TargetSquadmatesCommand`, `RequireSquadLeaderCommand` with `CharacterEntity.IsSquadLeader`, vehicle occupant filtering, and full test coverage).
- [x] **7.11**: Ability duration and activation commands (`ActivationDurationCommand`, `TimedActivationCommand`, `BattleFrameDurationCommand`, `ShootingDurationCommand`, `ForcedMovementDurationCommand` with interaction duration checking, movement cancellation, archetype matching, combat burst detection, and bitwise movement flag bugfix).

### Phase 8: Inventory & Persistence
- [x] **8.1**: Dynamic bag inventory retrieval (`InventoriesBag`).
- [x] **8.2**: Gear items mapping and SDB attribute binding.
- [x] **8.3**: Currency persistence (Crystite and RedBeans).
- [x] **8.4**: Loadout modification and slot swapping (`EquipItemByGUID`).
- [x] **8.5**: Safe inventory clamping avoiding `NotImplementedException`.
- [x] **8.6**: Calldown consumables inventory deduction & deployable lifecycle (Glider Pads, ARES beacons, deployables, cascading cleanup on owner logout, single-use consumption in `DeployableCalldownCommand`, `EntityManager`, `EndInteractionCommand`, `CombatSim`).

### Phase 9: Missions, Quests & Encounters
- [x] **9.1**: `MissionAndMarkerController` achievement retrieval with 250-item chunking.
- [x] **9.2**: `RequestAchievementStatus` and tutorial chain resuming.
- [x] **9.3**: SDB `clientmissions` loaders (`Mission`, `MissionChain`, `GoldenPath`, `MissionObjective`).
- [x] **9.4**: Thumper encounter waves, drill integrity, and hive spawning.
- [x] **9.5**: Map marker slot recycling without index exhaustion (64-slot pool).
- [x] **9.6**: Dynamic quest tracker progression events.

### Phase 10: Loot & Economy
- [x] **10.1**: Monster death loot drops via `LootObjectView` (multi-slot, 3D world drops, lifetime expiry).
- [x] **10.2**: `CollectLoot` command handling, proximity check (25m), inventory award, `LootObjectCollected` broadcast.
- [x] **10.3**: SDB loot table loaders (`LootTable`, `LootTableItemDist`, `LootTableSubTableDist`) with recursive rolling.
- [x] **10.4**: Red Bean store product catalog in `WebHost.Store` (`StoreController`, `StoreProduct`, `GET /products.json` providing active featured products avoiding client dashboard UI crash).
- [x] **10.5**: Marketplace API in `WebHost.Market` (listing creation/cancellation, buy order books, token & SDB searches, fee calculations).
- [x] **10.6**: Crafting station & manufacturing endpoints in `WebHost.InGameApi` and `WebHost.ClientApi` (workbenches, certs, recipe preview, crafting lifecycle, claim).

### Phase 11: Social & Army Systems
- [x] **11.1**: Army creation, roster, and rank management in `WebHost.ClientApi` (`IArmyRepository`, `ArmyRepository`, REST CRUD).
- [x] **11.2**: Friend list persistence and online presence broadcasting (`FriendService`, `FriendsListRequest`, `UpdateFriendStatus`, `FriendsListChanged`).
- [x] **11.3**: Global, zone, army, and squad chat relay in `WebHost.Chat` (`ChatRelayService`) and UDP targeted chat routing in `ChatService`.

### Phase 12: Release Hardening & Soak Testing
- [x] **12.1**: Continuous soak testing for entity and memory leaks (inactive client timeout pruning and client map cleanup).
- [x] **12.2**: Packet fuzzing and protocol resilience across all 4 UDP channels.
- [x] **12.3**: Multi-player concurrent load benchmarks and stress testing (`EventBus` thread-safe lock-free draining, 50-player parallel movement simulation, 30-player concurrent zone transitions in `ConcurrentLoadAndStressTests.cs`).
- [x] **12.4**: Final independent verification against clean Steam client baseline (`E:\SteamLibrary\steamapps\common\Firefall` multi-drive auto-detection of `clientdb.sd2`, `maps`, and `assetdb` in `GameServerModule.cs`).

### Phase 13: Vendors & Vending Machine Systems
- [x] **13.1**: SDB vendor token loaders and static records (`VendorTokenMachine`, `VendorTokenKeyItems`, `VendorTokenLootTables`, `VendorTokenDisplayItems`).
- [x] **13.2**: Dynamic vendor catalog query and generation engine (`VendorService`, `VendorProductRequest`, `VendorProductsResponse`).
- [x] **13.3**: Server-authoritative vendor purchasing transaction pipeline (`VendorPurchaseRequest`, `VendorPurchaseResponse`) with currency validation.
- [x] **13.4**: Token vending machine simulation (`VendorTokenMachineRequest`, `VendorTokenMachineResponse`) with loot table rolling and inventory synchronization.
- [x] **13.5**: Client UI event handlers (`ClientUIEvent`, `DismissTutorialId`).
- [x] **13.6**: Protocol reverse engineering & hardening: `TokenMachineAction` and `TokenMachineState` protocol decoding, `LootTableScale` reward multiplier, 4-slot client UI clamping, and partial inventory update 0-quantity resilience.

---

## Parity Status & Protocol Discovery Focus

All major server subsystems (combat, projectiles, damage, AI, abilities, vehicles, encounters, thumpers, store, and chat) are **fully implemented and server-authoritative**.

Active reverse engineering and discovery focuses on:
- **Aptitude Commands Deep Discovery**: 27 core command types implemented and tested; active discovery on remaining client-only opcode edge cases.
- **Client UI Edge Cases**: Reverse engineering client Lua scripts and SDB schemas to ensure 100% UI feature coverage.
- **Dynamic World Encounters**: Deep extraction and verification of encounter spawn tables and events from client `clientdb.sd2`.

---

## Setup & Running

### Prerequisites
- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)
- Firefall Steam installation (`steam://install/227700`) or client build `prod-1962`

### Client Configuration (`firefall.ini`)

Edit `firefall.ini` located in your Firefall root folder (`steamapps\common\Firefall`):

```ini
[Config]
OperatorHost = "localhost:4400"

[FilePaths]
AssetStreamPath = "http://localhost:4401/AssetStream/%ENVMNEMONIC%-%BUILDNUM%/"
VTRemotePath = "http://localhost:4401/vtex/%ENVMNEMONIC%-%BUILDNUM%/static.vtex"

[UI]
PlayIntroMovie = false
```

### Running the Server

1. Clone repository:
   ```bash
   git clone --recurse-submodules https://github.com/toskaman/PINAI.git
   ```
2. Build the solution:
   ```bash
   dotnet build PIN.sln
   ```
3. Run tests:
   ```bash
   dotnet test Tests/PIN.Tests/PIN.Tests.csproj
   ```
4. Trust development certificates:
   ```bash
   dotnet dev-certs https --trust
   ```
5. Start the servers (or launch compound target in Visual Studio / Rider):
   - `WebHostManager`
   - `MatrixServer`
   - `GameServer`
6. Launch `FirefallClient.exe` and enter New Eden!

### TestDrive: driving the real client in tandem with the server

For development tests, the GameServer can expose a loopback hub (`PIN_TESTDRIVE_ENABLE=1`) that drives a test
installation of `FirefallClient.exe` through an in-client Lua agent and records client and server events in one
timeline. `python -m Tools.testdrive run --launch` starts the stack, runs scenarios that compare what the client
shows with what the server holds, and writes reports and coverage. Never enable it on a public server.
See [Docs/TESTDRIVE.md](Docs/TESTDRIVE.md).

---

## Ports & Services

### Web Hosts

| Host       | HTTP | HTTPS | Status / Catch All |
|------------|------|-------|--------------------|
| Operator   | 4400 | 44300 | Dedicated          |
| WebAsset   | 4401 | 44301 | Catch All          |
| ClientApi  | 4402 | 44302 | Dedicated          |
| InGame     | 4403 | 44303 | Dedicated          |
| WebAccount | 4404 | 44304 | Catch All          |
| Frontend   | 4405 | 44305 | Catch All          |
| Store      | 4406 | 44306 | Dedicated          |
| Chat       | 4407 | 44307 | Dedicated          |
| Replay     | 4408 | 44308 | Catch All          |
| Web        | 4409 | 44309 | Catch All          |
| Market     | 4410 | 44310 | Dedicated          |
| RedHanded  | 4411 | 44311 | Catch All          |

### UDP Servers

| Host          | UDP Port | Protocols Handled               |
|---------------|----------|---------------------------------|
| Matrix Server | 25000    | Handshake, Login, Server Redir  |
| Game Server   | 25001    | GSS 4-Channel, Movement, Combat |
