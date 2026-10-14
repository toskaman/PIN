# FIREFALL 1.7.1962 — CLIENT ↔ SERVER CONTRACT MATRIX

**Target Client Build**: Firefall `prod-1962` (Patch 1.7.0.0 / 1.6)
**Scope**: Complete network contracts across GSS Views, Controllers, RPC Messages, and Web APIs
**Verification Status**: DOUBLE-VERIFIED

---

## 1. Character GSS Views & Replication Properties

| View Name | View ID | Primary Replicated Properties | Calling Client Systems | Server Status |
|---|---|---|---|---|
| **BaseController** | 0x01 | `ProgressionXp`, `TimePlayed`, `CurrentHealth`, `CurrentShields`, `MaxHealth`, `MaxShields`, `HostilityInfo`, `VisualOverrides` | HUD, Healthbar, XPBar, CharacterSheet | `WORKING` |
| **EquipmentView** | 0x1B | `Level`, `EffectiveLevel`, `ScalingLevel`, `EliteLevel`, `CurrentEquipment`, `CharacterStats`, `CurrentDurabilityPct` | XPBar, Garage, Paperdoll, Tooltips | `WORKING` |
| **CombatView** | 0x1C | `FireMode_0`, `FireMode_1`, `WeaponIndex`, `WeaponAgilityMod`, `CombatFlags`, `WeaponBurstFired`, `WeaponBurstEnded` | WeaponSim, Reticle, AmmoCounter | `WORKING` |
| **MovementView** | 0x19 | `Position`, `Rotation`, `Velocity`, `MovementStateContainer`, `MovementShortTime` | Camera, CharacterPhysics, MovementRelay | `WORKING` |
| **ObserverView** | 0x13 | `Position`, `Rotation`, `CurrentHealthPct`, `StaticInfo`, `VisualOverrides` | Remote Players, Spectator, Minimap | `WORKING` |
| **MissionAndMarkerController** | 0x03 | `MapMarkers`, `ActiveMissions`, `CompletedAchievements` | SIN Map, Radar, Achievement Tracker | `WORKING` |

---

## 2. GSS Commands & RPC Message Contracts

| Command / Event Name | Msg ID | Direction | Payload & Signature | Handling Server Controller | Status |
|---|---|---|---|---|---|
| `ProgressionXpRefresh` | 0x2A | S -> C | `ProgressionFrameInfo[] Frames` | `CharacterEntity` / `BaseController` | `WORKING` |
| `DisplayRewards` | 0x1E | S -> C | `uint Experience`, `RewardInfoData[]`, `StatInfo[]` | `EncounterService` / `NpcDeathService` | `WORKING` |
| `ExecuteTinkeringPlan` | 0x56 | C -> S | `uint PlanId`, `ItemGuid[]`, `ToolId[]` | `FabricationService.HandleExecuteTinkeringPlan` | `WORKING` |
| `TinkeringPlanResponse` | 0x57 | S -> C | `uint PlanId`, `uint Success`, `ulong OutputGuid`, `sbyte IsCrit` | `FabricationService` | `WORKING` |
| `Fabrication_Start` | 0x58 | C -> S | `uint RecipeId` | `FabricationService.HandleFabricationStart` | `WORKING` |
| `Fabrication_Claim` | 0x59 | C -> S | `uint InstanceId` | `FabricationService.HandleFabricationClaim` | `WORKING` |

---

## 3. WebHost API Contracts (HTTP Ports 4400 – 4411)

| Port | Service Name | Key Endpoints | Client UI Consumers | Status |
|---|---|---|---|---|
| **4400** | OperatorApi | `/api/v1/login`, `/api/v2/login` | Game Launcher, LoginUI | `WORKING` (200 OK) |
| **4400** | ClientApi | `/api/v1/characters`, `/api/v2/characters/list` | Character Selection, NewYou | `WORKING` (200 OK) |
| **4402** | InGameApi | `/api/v1/zones`, `/api/v1/teleport` | Map, Zone Transfers | `WORKING` (200 OK) |
| **4406** | Store | `/api/v1/store/catalog`, `/icons/store/{name}.png` | Red Bean Store, Currency Exchange | `WORKING` (200 OK, binary PNG) |
| **4407** | Chat | `/api/v1/chat/channels` | Zone Chat, Squad Chat, Whispers | `WORKING` (200 OK) |
