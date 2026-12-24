# Gameplay Systems Specification

## 1. Aptitude ability engine
Aptitude is the central engine behind every active and passive ability, interaction and status effect in Firefall.

### Aptitude graph architecture
- **SDB tables**:
  - `apt::AbilityData`: links an ability id to its first command node (`chain_id`).
  - `apt::StatusEffectData`: defines the chains run on apply (`apply_chain`), update (`update_chain`), removal (`remove_chain`) and over the duration (`duration_chain`).
  - `apt::BaseCommandDef`: chains commands one after another (`next`) and defines their subtype (`subtype`).
  - `apt::CommandType`: command registry (client, server or shared).
- **Execution context (`Context`)**:
  - Carries the target stack (`Targets Stack`).
  - Numeric and state registers.
  - Initiator, main target, shard time.
- **Command families**:
  - *Targeting*: `TargetSelf`, `TargetInitiator`, `TargetPBAE`, `TargetConeAE`, `TargetByHostility`, `TargetClear`.
  - *Logic*: `ConditionalBranch`, `LogicAndChain`, `LogicOrChain`, `WhileLoop`.
  - *Duration*: `TimeDuration`, `AirborneDuration`, `HasTargetsDuration`.
  - *Damage and impact*: `InflictDamage`, `ModifyDamageByTarget`, `ImpactApplyEffect`, `ImpactRemoveEffect`.
  - *Cooldowns and resources*: `InflictCooldown`, `ReduceCooldowns`, `ConsumeAmmo`, `ConsumeEnergy`.

---

## 2. Combat simulation (`WeaponSim` and `CombatSim`)
- **Weapon fire**:
  - Ammo type lookup (`SDBInterface.GetAmmo`).
  - Velocity, spread and gravity.
  - Dynamic raycast in `PhysicsEngine` (BepuPhysics2), with impacts on zone geometry or entity capsules.
- **Damage and health (`DamageSystem`)**:
  - Shields (`CurrentShields`) absorb damage first, then health (`CurrentHealth`).
  - Client feedback: `TookHit` (to the entity hit and its scoped observers) and `DealtHit` (to the shooter, with the critical/headshot flag).
  - Death events when health <= 0 (`Killed` packet, ragdoll/gibset trigger).

---

## 3. NPC artificial intelligence (`AIEngine`)
- **Think loop (4 Hz / 250 ms)**:
  - Leash handling (maximum distance from the anchor point).
  - Target selection based on a 5000 ms memory, faction and aggressiveness.
  - Order system (`AiOrder`): `AttackEntityOrder`, `DefendPointOrder`, `MoveToOrder`, `FollowEntityOrder`.
- **Combat styles**:
  - Melee (2.5 m engagement distance).
  - Ranged (18 m hold range).
  - Sniper (38 m hold range).
  - Artillery: two ballistic arcs (flat 45° arc or a lob over obstacles).
- **Species-specific behaviour**:
  - *Aranhas*: climbing terrain and thumper hulls, pack spreading, pounce leap.

---

## 4. Encounters (`EncounterManager`)
- **Thumper extraction**:
  - Drop beacon (`ResourceNodeBeaconCalldown`).
  - Thumper landing, drilling and resource accumulation.
  - Progressive assault waves of aranhas and local creatures (`Thumper.cs`).
  - Thumper structural integrity: destroyed under sustained attack, successful extraction when defended to 100%.
- **LGV races and glider challenges**:
  - LGV races: race terminals (deployable 820), Terromoto Cobra, finish-line detection by proximity, bonus time, medals and score submission.
  - Glider challenges (missions 673–681): registration posts (deployables 2525–2533), rings and an `AreaVisualData` finish beacon, HUD timer (`HudTimerView`), gold/silver/bronze medals, Crystite and Mustang Doubloon rewards.
