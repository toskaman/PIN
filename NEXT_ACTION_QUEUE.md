# FIREFALL PROD-1962 — NEXT ACTION QUEUE

**Target**: Firefall `prod-1962` (Patch 1.7.0.0 / Update 1.7 "Devil's Due" — Baseline 1.6) + Classic 2013 Crafting Override  
**Audit Priority**: P0 (Game/Progression Breaking), P1 (Major Gameplay/Fidelity), P2 (Important Fidelity), P3 (Minor Polish)

---

## Active Queues

| Item ID | Priority | Subsystem | Action Description | Dependency / Trigger | Verification Gate | Status |
|---|:---:|---|---|---|---|:---:|
| **ACT-001** | **P0** | Crafting Bridge | Verify Classic 2013 5-family material DAG to 1.7 chassis constraints mapping | `CLASSIC_TO_PROD1962_CRAFTING_BRIDGE.md` | Unit Tests + SDB Item Check | `CERTIFIED` |
| **ACT-002** | **P0** | World / NPE | Audit Copacabana spawn point and Mushroom Rock door terminal interaction | `COPACABANA_SPAWN_REFERENCE.md` | GSS World Entry & Event Tracing | `CERTIFIED` |
| **ACT-003** | **P0** | Progression | Audit Level 20 Advanced Battlelab XP gate and choice commitment persistence | `ADVANCED_BATTLELAB_PROGRESSION_MATRIX.md` | CharacterProgression Test Suite | `CERTIFIED` |
| **ACT-004** | **P0** | Level Cap | Verify 41-45 XP progression curve and Elite Rank point generation | `ELITE_RANK_MATRIX.md` | SDB Data Extraction + Calculations | `CERTIFIED` |
| **ACT-005** | **P1** | Map / UI | Audit Map icon state transitions (Yellow / Purple / Grey) and Combat Zoom | `MAP_ICON_ATLAS.md` | Lua UI Event Inspection | `CERTIFIED` |
| **ACT-006** | **P1** | Encounters | Audit Devil's Tusk 1.7 3-phase World Event state machine | `DEVILS_TUSK_1_7_WORLD_MATRIX.md` | World Event Lifecycle Test | `CERTIFIED` |
| **ACT-007** | **P1** | Economy | Validate Market search with "Show Available" filter to prevent UI error | `MARKETPLACE_TARGET_MATRIX.md` | WebHost.Market Query Verification | `CERTIFIED` |
| **ACT-008** | **P1** | Social | Verify cross-zone Squad invites and Squad map icon replication near and far | `SOCIAL_GROUP_MATRIX.md` | Multi-Client Packet Matrix | `CERTIFIED` |
| **ACT-009** | **P2** | Social | Audit Army special-character name and tag search query normalization | `ARMY_SYSTEM_MATRIX.md` | WebHost.ClientApi Roster Queries | `CERTIFIED` |
| **ACT-010** | **P2** | Combat | Verify Duel initiation restrictions during cutscenes and cinematics | `DUEL_SYSTEM_MATRIX.md` | GSS DuelRequest Validation | `CERTIFIED` |
