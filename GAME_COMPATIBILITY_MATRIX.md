# GAME COMPATIBILITY MATRIX

**Target Client Build**: Firefall `prod-1962` (Patch 1.7.0.0 / 1.6)  
**Architecture**: Hybrid Authoritative UDP GSS (Port 25001) + Matrix (Port 25000) + WebHostManager HTTP (Ports 4400-4411)  
**Last Updated**: 2026-09-13 00:19:26 UTC  

Allowed Status: `WORKING`, `PARTIAL`, `BROKEN`, `NOT IMPLEMENTED`, `UNKNOWN`, `BLOCKED`

| Gameplay Subsystem | Original Evidence (Client) | Client Support | Server Support | Implementation Status | Real-Client Tested | Multiplayer Tested | Persistence Tested | Confidence | Priority | Known Notes / Gap |
|---|---|---|---|---|---|---|---|---|---|---|
| **Authentication & Matrix Login** | LoginUI.xml, AccountLogin.lua, matrix_fury | Native | MatrixServer (UDP 25000), OperatorApi (HTTP 4400) | `WORKING` | Yes | Yes | Yes | High | P0 | Pre-authenticated and credentials login working. |
| **Character Selection & Creation** | CharacterCreation.lua, CharCreateLoadout (SDB) | Native | ClientApi, CharactersController, DBCharacter | `WORKING` | Yes | Yes | Yes | High | P0 | Frame selection, visuals, NewYou styling. |
| **Zone Loading & World Streaming** | ZoneRecord (SDB), AssetStream, VT (4401) | Native | WebAsset host, ZoneTransitionService, Shard | `WORKING` | Yes | Yes | Yes | High | P0 | New Eden (448), Dredge, Sertao, Antarctica. |
| **Movement, Jetpack & Gliders** | CharacterController, ForcedMovementCancelled | Native | MovementRelay, CharacterEntity, BepuPhysics | `WORKING` | Yes | Yes | N/A | High | P0 | Full 6DOF movement, jumpjets, jetpacks, glider pads. |
| **Camera & Orientation Lock** | OrientationLockCommand, MaxTurnRate stat | Native | OrientationLockCommand, BaseStatModifiers | `WORKING` | Yes | Yes | N/A | High | P0 | MaxTurnRate fixed to 1.0f; camera remains fluid. |
| **Combat: Weapons & Projectiles** | WeaponSim, ProjectileSim, Weapons (SDB) | Native | WeaponSim, ProjectileSim, Linear/Parabolic | `WORKING` | Yes | Yes | N/A | High | P0 | Traces, projectile collision, weapon hit detection. |
| **Combat: Damage, Shields, Health** | DamageSystem, DamageResponse (SDB) | Native | DamageSystem, Mitigation, Shield/HP depletion | `WORKING` | Yes | Yes | Yes | High | P0 | Shield absorption, armor mitigation, health deduction. |
| **Abilities Engine (All Classes)** | AbilityData (767 rows), Aptitude commands | Native | AbilitySystem, Aptitude Factory, Commands | `PARTIAL` | Yes | Yes | N/A | High | P0 | Bullrush, ConeAE, Bombardment, PBAE active; expanding all commands. |
| **Enemy AI & Combat Behavior** | Monster (SDB), AIEngine, Chosen tactics | Native | AIEngine, FactionHostility, Aggro, Patrol | `WORKING` | Yes | Yes | N/A | High | P0 | Aggro ranges, melee leaps, sniper retreat, juggernaut slams. |
| **Ambient Spawners & Camps** | AmbientSpawnerService, CharacterDiedEvent | Native | AmbientSpawnerService, Respawn timers (25-40s) | `WORKING` | Yes | Yes | N/A | High | P0 | 4 hostile camps active in Copacabana outskirts. |
| **NPCs & Interactive Terminals** | CharInfo, Deployables (Garage, Printer, Board) | Native | EntityManager, DeployableEntity, Carryable | `WORKING` | Yes | Yes | N/A | High | P0 | Accord commander, guards, medics, terminals in Copacabana. |
| **Missions & Objectives System** | Mission (1,154 rows), MissionManager.lua | Native | MissionAndMarkerController, MissionService | `PARTIAL` | Yes | Yes | Yes | High | P1 | Achievements working; expanding story & job board objectives. |
| **Crafting / Industry / Blueprints** | Recipe (SDB), Molecular Printer (156), Tinkering (144 plans) | Native | FabricationService, SDB Loaders, GSS Handlers | `WORKING` | Yes | Yes | Yes | Medium | P1 | Full SDB wired (285 recipes, 144 tinker plans); FabricationService & GSS handlers active; /tinker and /craft commands implemented. |
| **Inventory, Equipment & Loadouts** | CharacterInventory, RootItem (SDB) | Native | InventoryService, LoadoutSlots, Bag slots | `WORKING` | Yes | Yes | Yes | High | P0 | Weapon/module slots, item equipping, ammo tracking. |
| **Loot Tables & Dropped Items** | LootTable (SDB), LootStoreExtension | Native | LootService, DropOnDeath, Proximity pickup | `WORKING` | Yes | Yes | Yes | High | P1 | Crystite, salvage, ammo drops on enemy death. |
| **Vehicles (LGV, MGV, Gliders)** | VehicleInfo (SDB), VehicleEntity | Native | MovementRelay, VehicleEntity, CollisionDamage | `WORKING` | Yes | Yes | N/A | High | P1 | Driver & passenger seats, client-side driving physics. |
| **Chat & Social Channels** | ChatService, WebHost.Chat (HTTP 4407) | Native | ChatService, ChannelType, Zone/Squad/Army | `WORKING` | Yes | Yes | N/A | High | P1 | Zone chat, direct whispers, squad broadcasts. |
| **Squads, Groups & Friends** | FriendService, GroupUI.lua | Native | FriendService, Squad invite, disband, promote | `WORKING` | Yes | Yes | Yes | High | P1 | Squad member list, shared waypoints, member health. |
| **Points of Interest & Map Markers** | MapMarkerInfo (SDB), GlobeMap, Radar.lua | Native | MissionAndMarkerController, MapMarkerInfo | `PARTIAL` | Yes | Yes | Yes | Medium | P1 | SIN tower markers, outpost icons, discovering POIs. |
| **Vendors & Token Machines** | VendorTokenMachine (SDB), TokenVendor.lua | Native | VendorService, Buy/Sell, Token exchange | `WORKING` | Yes | Yes | Yes | High | P1 | Vending machines in cities with loot table rolls. |
