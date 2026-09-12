# Firefall PINAI — Server Reconstitution Roadmap

**Maintainer / Project Owner**: MSDOS10 (Discord: therealcopper)  
**Target Project**: PINAI (Community Firefall Server Reconstitution)  
**Target Client**: Firefall `prod-1962` (Patch 1.6/1.7 parity)

---

## Overview
This roadmap tracks the complete, evidence-based reconstitution of the Firefall dedicated server infrastructure across all gameplay, protocol, physics, persistence, and social systems.

---

## Phase Breakdown

### Phase 0: Initial Audit & Infrastructure
- [x] **0.1**: Repository code audit and build health restoration.
- [x] **0.2**: Clean build validation with .NET 9 SDK (0 errors, 0 warnings).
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

### Phase 7: Aptitude & Abilities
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
