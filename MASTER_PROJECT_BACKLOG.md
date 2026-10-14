# Master PIN Reconstruction Project Backlog
> **Master Consolidated Tracking Registry**: All remaining tasks, architectural gaps, unimplemented commands, optimizations, and technical debt across the PIN Firefall reconstruction project.  
> **Repository**: `toskaman/PIN` | **Date Generated**: September 26, 2026 | **Authority Baseline**: Firefall 1.7.1962 (`prod-1962`) with 0.7/0.8 Historical Overrides

---

## 📊 Executive Status & Metrics

| Domain | Total Backlog Items | Critical (P1) | High (P2) | Medium (P3) | Low / Polish (P4) |
|---|:---:|:---:|:---:|:---:|:---:|
| **Network & Transport** | 4 | 2 | 0 | 0 | 2 |
| **Server Engine & Loop** | 1 | 0 | 1 | 0 | 0 |
| **Aptitude & Abilities** | 9 | 0 | 1 | 3 | 5 |
| **Entities & Vehicles** | 6 | 0 | 4 | 0 | 2 |
| **Physics & Ballistics** | 4 | 0 | 0 | 0 | 4 |
| **WebHosts & Services** | 4 | 0 | 0 | 0 | 4 |
| **QA & Verification** | 2 | 0 | 0 | 1 | 1 |
| **TOTAL** | **30** | **2** | **6** | **4** | **18** |

---

## 🔴 Priority 1 — Critical Architectural & Network Deficiencies

### [NET-01] Reliable Packet ACK Tracking & Retransmission Window
* **Subsystem**: `UdpHosts/GameServer/NetworkClient.cs:404,409`, `Channel.cs`
* **Issue**: The server processes `ControlPacketType.MatrixAck` and `ControlPacketType.ReliableGSSAck` only by writing a log message. There is no sliding retransmission window or unacknowledged sequence queue.
* **Impact**: Under packet loss or network jitter, critical reliable operations (trade transactions, mission completion, damage events, item slotting) can be lost without automatic retry, desyncing client and server state.
* **Required Implementation**:
  1. Implement a ring buffer of unacknowledged reliable packets (`ConcurrentDictionary<ushort, PendingReliablePacket>`).
  2. Start a retransmission timer per packet; re-send if no ACK received within round-trip timeout (RTO).
  3. Evict acknowledged sequence numbers on incoming `ReliableGSSAck`.

### [NET-02] UGSS MTU Overflow Packet Fragmentation over RGSS
* **Subsystem**: `UdpHosts/GameServer/Channel.cs:635`
* **Issue**: Unreliable GSS messages (`ChannelType.UnreliableGss`) that exceed the network MTU budget are currently truncated or dropped with a TODO marker (`// TODO: Send UGSS messages that are split over RGSS`).
* **Impact**: Large world state snapshots, densely populated area updates, or multi-target ability execution payloads that overflow MTU cause silent data drops and invisible entity/particle desyncs.
* **Required Implementation**:
  1. Detect when `packetData.Length > _maxPacketSize`.
  2. Implement fragmentation router: split oversized payloads into sequential multi-part segments.
  3. Route oversized multi-part segments through `ChannelType.ReliableGss` so the client can reassemble them using the reliable stream engine.

---

## 🟠 Priority 2 — High Priority Game Systems & Entity Gaps

### [ENG-01] Periodic Game Tick Schedulers for Request-Driven Services
* **Subsystem**: `UdpHosts/GameServer/Shard.cs:Tick()`
* **Issue**: `MissionService`, `FabricationService`, `LootService`, `FriendService`, and `VendorService` are instantiated on the shard but are not evaluated in the main 60Hz/20Hz game tick loop.
* **Impact**: Time-sensitive events (timed mission defense counters, manufacturing job timers, expired loot bag despawns, and vendor token shop restock cooldowns) only advance when stimulated by explicit player input rather than real game time.
* **Required Implementation**:
  1. Add an `IScheduledService` or direct `Tick(double deltaTime, ulong currentTime)` interface to time-dependent services.
  2. Register `Missions.Tick()`, `Fabrication.Tick()`, `Loot.Tick()`, and `Vendors.Tick()` into `Shard.Tick()` after entity updates.

### [APT-01] SDB Attribute Stat Mapping for Unmapped Aptitude IDs
* **Subsystem**: `UdpHosts/GameServer/Enums/AptitudeStat.cs:5`
* **Issue**: 15 stat indices (`Unknown_29` through `Unknown_57`) remain unmapped. Abilities applying stat modifiers to these indices store them into generic dictionaries but do not propagate to specific combat controller view fields.
* **Impact**: Specific buffs/debuffs from advanced frame perks and VIP modules have no observable effect on client HUD or combat calculations.
* **Required Implementation**:
  1. Extract the complete `attribute` and `stat_type` tables from `clientdb.sd2` (build 1962).
  2. Map confirmed attributes (e.g. VIP bonuses, energy consumption ratios, heavy armor mitigations).
  3. Wire mapped stats into `CharacterEntity.CalculateStatModifiers()`.

### [ENT-01] NPC Monster Speed Fallback Resolution from SDB
* **Subsystem**: `UdpHosts/GameServer/Entities/Character/CharacterEntity.cs:46-48`
* **Issue**: When an NPC character has no associated `FrameRecord` (or `frame == null`), run speed, sprint speed, and crouch speed fall back to hardcoded human constants (`4.5f`, `7.0f`, `2.5f`).
* **Impact**: Bosses, heavy Chosen dreadnaughts, and tiny aranha hatchlings move at identical human player walk speeds if their frame definition fails to load.
* **Required Implementation**:
  1. Query `SDBInterface.GetMonster(monsterId)` for `MonsterRecord.MovementSpeed`.
  2. Compute speed multipliers based on monster archetype rather than hardcoded floats.

### [ENT-02] NPC Monster Weapon Loadout & Socket Architecture
* **Subsystem**: `UdpHosts/GameServer/Entities/Character/CharacterEntity.cs:922`
* **Issue**: Equipping weapons on NPC monsters uses a temporary hack (`SetWeaponIndex()` directly) rather than passing through the weapon slot and loadout system.
* **Impact**: Weapon item effects, module socket stat scaling, and weapon-specific aptitude abilities do not attach to monsters.
* **Required Implementation**:
  1. Refactor monster weapon attachment to build a synthetic `CharacterLoadout` from `MonsterRecord.Weapon1Id`.
  2. Attach weapon stats via the standard `ApplyLoadout` flow.

### [ENT-03] Deployable Hardpoints & GSS HardpointView
* **Subsystem**: `UdpHosts/GameServer/Entities/Deployable/DeployableEntity.cs:15`, `EntityManager.cs:1749`
* **Issue**: Multi-part deployables (turrets with rotating gun barrels, deployable shield generators with core power cells) lack hardpoint slot tracking. `GssDeployableView.HardpointView` is omitted.
* **Impact**: Turret barrel animations do not pitch/yaw independently via hardpoint replication; sub-targetable components on deployables cannot be destroyed separately.
* **Required Implementation**:
  1. Implement `HardpointData` list on `DeployableEntity`.
  2. Populate `GssDeployableView.HardpointView` in `EntityManager.ScopeIn`.

### [ENT-04] Vehicle SIN Card & Utility Ability Slot Handlers
* **Subsystem**: `UdpHosts/GameServer/Entities/Vehicle/VehicleEntity.cs:302`
* **Issue**: Vehicle loadout application (`EquipLoadout`) does not wire SIN card slots or secondary utility abilities (e.g. vehicle horns, headlights, deployable calldown racks).
* **Impact**: Modifying vehicle cosmetic or utility modules has no gameplay effect; vehicle-mounted abilities are inert.
* **Required Implementation**:
  1. Extract vehicle ability mappings from vehicle frame records in SDB.
  2. Wire `VehicleEntity.Abilities` to process activation commands from driver seat inputs.

---

## 🟡 Priority 3 — Medium Priority Ability Commands & World Systems

### [APT-02] `CreateAbilityObjectCommand` — World Ability Entity Spawner
* **Subsystem**: `UdpHosts/GameServer/Systems/Aptitude/Commands/Object/CreateAbilityObjectCommand.cs`
* **Issue**: Stubbed with `result.SetPass()`. 61 abilities in the static database rely on this command to instantiate stationary mines, poison clouds, shields, and healing stations in the game world.
* **Impact**: Placed ability objects have no server-side collision or persistence; traps and area barriers never physically spawn.
* **Required Implementation**:
  1. Create `AbilityObjectEntity` inheriting from `BaseAptitudeEntity`.
  2. Spawn via `EntityManager.AddEntity` with assigned lifetime and bounding volume.
  3. Wire collision triggers to execute the ability's child impact chain.

### [APT-03] Ability Object Transform Manipulation (`SetOrientation` & `SetYaw`)
* **Subsystem**: `UdpHosts/GameServer/Systems/Aptitude/Commands/Object/SetOrientationCommand.cs`, `SetYawCommand.cs`
* **Issue**: Stubbed with `result.SetPass()`. Placed ability objects cannot dynamically align to terrain surface normals or match caster facing direction.
* **Impact**: Directional barriers (such as Accord Dreadnaught deployable shields) always spawn facing world north rather than caster aim direction.
* **Required Implementation**:
  1. Read pitch/yaw from execution context init pose.
  2. Update `AbilityObjectEntity.Pose.Orientation` and synchronize via GSS view changes.

### [APT-04] Dynamic Interactive Entity Tagging (`ImpactMarkInteractives`)
* **Subsystem**: `UdpHosts/GameServer/Systems/Aptitude/Commands/Interaction/ImpactMarkInteractivesCommand.cs`
* **Issue**: Stubbed with `result.SetPass()`. Scripted abilities that make world props interactive (e.g., revealing a hackable terminal or unlocking an ancient chest) do not update entity interaction masks.
* **Impact**: Scripted mission objects cannot dynamically prompt the player with `[E]` interact dials.
* **Required Implementation**:
  1. Toggle interaction permission bits on target entities via `IEntity.IsInteractive`.
  2. Replicate interaction state changes to clients scoped to that entity.

### [QA-01] D3D11 User Interface End-to-End Verification for 11 World Terminals
* **Subsystem**: `research/testing/FULL_FEATURE_COVERAGE_MATRIX.md`
* **Issue**: 11 core interactive terminals are validated at protocol level (`PROTOCOL_VERIFIED`) but pending automated visual verification:
  * ARES Job Board Terminal (3046)
  * Molecular Printer Crafting Terminal (156)
  * Battleframe Garage (44)
  * Resupply Ammo Depot (2739)
  * Bounty Terminal (741)
  * Vending Machine Terminal (1247)
  * Marketplace Terminal (1249)
  * New You Station (676)
  * Daily Rewards Claim Window
  * Accord Perimeter Turrets (306)
  * Cobra XLR LGV Vehicle Controls
* **Impact**: Protocol responses work correctly, but client-side UI rendering regressions remain possible.
* **Required Action**: Execute live client automation pass and record D3D visual proof into `research/testing/`.

---

## 🟢 Priority 4 — Low Priority Code Polish, Physics & WebHost Fixes

### Network & Transport Polish
* **[POL-01] Resent Message De-duplication Validation**: `UdpHosts/GameServer/Channel.cs:116` — Verify circular sliding window prevents duplicate packet replay during extreme lag spikes.
* **[POL-02] Steam Authentication & Client Capability Header Flags**: `UdpHosts/GameServer/IPlayer.cs:44-45` — Persist Steam 64-bit ID from handshake and parse client feature flags to conditionally disable unhandled features.

### Aptitude & Abilities Polish
* **[POL-03] Ability Status Effect Storage Decoupling**: `UdpHosts/GameServer/Systems/Aptitude/AbilitySystem.cs:157` — Decouple internal status effects from network field limits so hidden passive effects do not consume network state slots.
* **[POL-04] Aptitude Target Stack Management**: `UdpHosts/GameServer/Systems/Aptitude/Commands/Target/PushTargetsCommand.cs:15`, `TargetClearCommand.cs:21` — Verify whether target stack push operations require auto-clearing previous target registers.
* **[POL-05] `TargetTrimCommand` Chomp Semantics**: `UdpHosts/GameServer/Systems/Aptitude/Commands/Target/TargetTrimCommand.cs:19` — Validate behavior of `Params.Chomp` (present as 0 in 298 abilities, 1 in 70 abilities).
* **[POL-06] `ApplySinCardCommand` Field Synchronization**: `UdpHosts/GameServer/Systems/Aptitude/Commands/Other/ApplySinCardCommand.cs:21` — Complete synchronization of `SinCardFields` for radar identification and faction tagging.
* **[POL-07] Aptitude Command Extra Data Slot**: `UdpHosts/GameServer/Systems/Aptitude/Command.cs:45` — Implement `std::any Data` property to preserve cooldown duration metadata across chained commands.

### Entities & World Polish
* **[POL-08] Multi-Passenger Vehicle Last-Seat Constraint**: `UdpHosts/GameServer/Entities/Vehicle/VehicleEntity.cs:260` — Recheck seat assignment boundary logic for A1 Hauler (ID 201) and Convoy (ID 66).
* **[POL-09] Character Race Enumeration Behaviors**: `UdpHosts/GameServer/Enums/CharacterRace.cs` — Implement specialized faction aggression alignments for `Monster`, `Friendly`, and `Melding` race tags.
* **[POL-10] Hardcoded Entity Spawner Data Migration**: `UdpHosts/GameServer/Systems/EntityManager/EntityManager.cs:742` — Replace remaining hardcoded test entity coordinates with dynamic loading from zone JSON manifests.
* **[POL-11] Null Safety on Warfront Outpost Property**: `UdpHosts/GameServer/Systems/Warfront/IWarfrontDirector.cs:20` — Eliminate `null!` suppression on `Outpost` property by providing explicit initialization.

### Physics & Combat Polish
* **[POL-12] Guided Missile & Homing Projectile Targeting**: `UdpHosts/GameServer/Systems/WeaponSim/WeaponSim.cs:149` — Implement homing vectors toward locked targets for guided rockets and swarm drones.
* **[POL-13] Projectile Bounce Friction Tuning**: `UdpHosts/GameServer/Systems/ProjectileSim/ProjectileSim.cs:454` — Tune bouncy grenade physics to blend elasticity and friction for realistic grenade rolling behavior.
* **[POL-14] Weapon Burst Scaling Attribute Verification**: `UdpHosts/GameServer/StaticDB/SDBUtils.cs:426,429` — Validate rate-of-fire scaling math for `MsPerBurst` and `MsBurstDuration`.
* **[POL-15] Havok Collision Channel Isolation**: `UdpHosts/GameServer/Physics/PhysicsEngine.Shapes.cs:65` — Separate `CatchAll` and `NPCWarning` collision layers from physical world geometry.

### WebHosts & In-Game API Polish
* **[POL-16] Replace Placeholder Zone Media Assets**: `WebHosts/WebHost.ClientApi/Zones/ZonesController.cs` — Replace generic placeholder PNGs (`placeholder-ss.png`, `placeholder-tbn.png`) across 16 zones with genuine Firefall screenshots.
* **[POL-17] Dynamic `bfAbiMap` Query Parameter Parser**: `WebHosts/WebHost.ClientApi/Characters/CharactersController.cs:46-48` — Replace hardcoded `"76336_0"` / `"0,1,2,3"` query string with dynamic battleframe ability mapping.
* **[POL-18] Clean Nanoprinter Placeholder Recipe IDs**: `WebHosts/WebHost.ClientApi/Manufacturing/NanoprinterController.cs:404` — Replace temporary fallback IDs (`BUG-90010`–`BUG-90040`) with official SDB tinker plans.

---

## 🗺️ Recommended Implementation Phasing

```mermaid
flowchart TD
    subgraph Phase 1: Network Resilience & Reliability
        P1A["NET-01: Reliable Packet ACK Window"]
        P1B["NET-02: UGSS MTU Split over RGSS"]
    end

    subgraph Phase 2: Game Loop & Ability Objects
        P2A["ENG-01: Shard Periodic Service Schedulers"]
        P2B["APT-02: CreateAbilityObject Spawner"]
        P2C["APT-03: Ability Object Orientation & Yaw"]
    end

    subgraph Phase 3: Entity Fidelity & Loadouts
        P3A["ENT-01: Monster Speed from SDB"]
        P3B["ENT-02: Monster Weapon Loadout Pipeline"]
        P3C["ENT-03: Deployable Hardpoints"]
        P3D["ENT-04: Vehicle SIN & Utility Slots"]
    end

    subgraph Phase 4: Polish & Production Hardening
        P4A["WebHosts: Real Assets & Clean Recipes"]
        P4B["Physics: Homing Missiles & Bounce Tuning"]
        P4C["QA-01: Full D3D11 Visual Terminal Audit"]
    end

    Phase 1 --> Phase 2
    Phase 2 --> Phase 3
    Phase 3 --> Phase 4
```
