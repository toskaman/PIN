# FIREFALL 1.7.1962 — ITEM PROGRESSION & TINKERING MATRIX

**Target Client Build**: Firefall `prod-1962` (Patch 1.7.0.0 / 1.6)
**Canonical Data Source**: SDB `dbitems::TinkerPlans` (144 plans), `dbitems::TinkerTools` (26 tools), `Tinkering.lua`, `TinkeringView.lua`
**Verification Status**: DOUBLE-VERIFIED

---

## 1. Tinkering System Architecture

In Firefall 1.7.1962, the legacy beta crafting engine was replaced by **Tinkering**:
1. **Terminal Location**: Molecular Printer in all major hubs (Copacabana, Thump Dump, Sunken Harbor, Trans-Hub, Dredge).
2. **Core Operation**: Players upgrade the **Rank** and quality of weapons, abilities, modules, and battleframe cores.
3. **Protocol Flow**:
   - Client Lua calls `Player.ExecuteTinkeringPlan(planId, itemGuid, tools)`
   - GameServer receives `GssCharacterCommand.ExecuteTinkeringPlan`
   - `FabricationService.HandleExecuteTinkeringPlan` validates plan and calculates critical success.
   - Server replies with `TinkeringPlanResponse` and updates character inventory.

---

## 2. Tinker Plans Categorization (`dbitems::TinkerPlans` — 144 Plans)

| Plan ID Range | Target Category | Min Rank | Max Rank | Base Critical Chance | Primary Input Materials |
|---|---|---|---|---|---|
| **1001 – 1025** | Primary Weapons Upgrade | Rank 1 | Rank 10 | 10.0% – 25.0% | Weapon Chassis, Weapon Components, Crystite |
| **1026 – 1050** | Secondary Weapons Upgrade | Rank 1 | Rank 10 | 10.0% – 25.0% | Secondary Chassis, Receiver Parts, Crystite |
| **1051 – 1080** | Ability Modules Upgrade | Rank 1 | Rank 10 | 15.0% – 30.0% | Ability Matrix, Neural Capacitors, Crystite |
| **1081 – 1110** | Combat Modules Fusion | Rank 1 | Rank 10 | 20.0% – 30.0% | Duplicate Modules, Fusing Catalyst, Crystite |
| **1111 – 1144** | Battleframe Cores & Plating | Rank 1 | Rank 10 | 10.0% – 20.0% | Core Shell, Ceramic Plating, Crystite |

---

## 3. Tinker Tools & Critical Modifiers (`dbitems::TinkerTools` — 26 Tools)

Tinker Tools can be added to the tinkering execution to increase the critical success probability:

| Tool ID | Tool Name / Grade | Bonus Modifier | Critical Impact | Consumable |
|---|---|---|---|---|
| 124121 | Masterwork Tinker Tool (+20% Crit) | +70,0% | Guarantees higher roll probability | Yes |
| 124325 | Custom Tinker Tool (+2,0% Crit) | +2,0% | Guarantees higher roll probability | Yes |
| 124326 | Custom Tinker Tool (+4,0% Crit) | +4,0% | Guarantees higher roll probability | Yes |
| 124327 | Basic Tinker Tool (+5% Crit) | +6,0% | Guarantees higher roll probability | Yes |
| 124328 | Basic Tinker Tool (+5% Crit) | +8,0% | Guarantees higher roll probability | Yes |
| 124329 | Standard Tinker Tool (+10% Crit) | +10,0% | Guarantees higher roll probability | Yes |
| 124330 | Standard Tinker Tool (+10% Crit) | +10,0% | Guarantees higher roll probability | Yes |
| 140737 | Basic Tinker Tool (+5% Crit) | +5,0% | Guarantees higher roll probability | Yes |
| 140738 | Basic Tinker Tool (+5% Crit) | +8,0% | Guarantees higher roll probability | Yes |
| 140740 | Standard Tinker Tool (+10% Crit) | +12,0% | Guarantees higher roll probability | Yes |
| 140741 | Advanced Tinker Tool (+15% Crit) | +18,0% | Guarantees higher roll probability | Yes |
| 140742 | Advanced Tinker Tool (+15% Crit) | +18,0% | Guarantees higher roll probability | Yes |
| 140743 | Custom Tinker Tool (+2,0% Crit) | +2,0% | Guarantees higher roll probability | Yes |
| 140744 | Custom Tinker Tool (+4,0% Crit) | +4,0% | Guarantees higher roll probability | Yes |
| 140745 | Basic Tinker Tool (+5% Crit) | +6,0% | Guarantees higher roll probability | Yes |
| 140746 | Standard Tinker Tool (+10% Crit) | +10,0% | Guarantees higher roll probability | Yes |
| 140747 | Custom Tinker Tool (+1,0% Crit) | +1,0% | Guarantees higher roll probability | Yes |
| 140748 | Custom Tinker Tool (+2,0% Crit) | +2,0% | Guarantees higher roll probability | Yes |
| 140749 | Custom Tinker Tool (+3,0% Crit) | +3,0% | Guarantees higher roll probability | Yes |
| 140750 | Custom Tinker Tool (+4,0% Crit) | +4,0% | Guarantees higher roll probability | Yes |
| 140751 | Basic Tinker Tool (+5% Crit) | +6,0% | Guarantees higher roll probability | Yes |
| 140752 | Basic Tinker Tool (+5% Crit) | +6,0% | Guarantees higher roll probability | Yes |
| 140753 | Standard Tinker Tool (+10% Crit) | +10,0% | Guarantees higher roll probability | Yes |
| 143131 | Advanced Tinker Tool (+15% Crit) | +18,0% | Guarantees higher roll probability | Yes |
| 143132 | Basic Tinker Tool (+5% Crit) | +6,0% | Guarantees higher roll probability | Yes |
| 143133 | Standard Tinker Tool (+10% Crit) | +10,0% | Guarantees higher roll probability | Yes |

---

## 4. Salvage & Material Recycling Flow

1. Player salvages obsolete loot in inventory (`dbitems::SalvageRewards`).
2. Salvage yields:
   - **Crystite**: Universal currency for crafting and tinkering.
   - **Scrap / Components**: Feedstock for Tinker Plans.
   - **Research Vouchers**: High-tier upgrading tokens.
