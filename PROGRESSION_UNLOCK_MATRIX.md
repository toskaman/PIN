# FIREFALL 1.7.1962 — PROGRESSION UNLOCK & EMISSIVE MATRIX

**Target Client Build**: Firefall `prod-1962` (Patch 1.7.0.0 / 1.6)
**Canonical Data Source**: SDB `dbitems::FrameProgressionLevel`, `LoadoutSlotter.lua`, `XPBar.lua`
**Verification Status**: DOUBLE-VERIFIED

---

## 1. Battleframe Unlock Progression

| Chassis Archetype | Base Frame (Free at Start) | Advanced Frame (10 Pilot Tokens) | Advanced Frame (10 Pilot Tokens) | Role & Class Focus |
|---|---|---|---|---|
| **Assault** | Accord Assault (76331) | Firecat (76332) | Tigerclaw (76333) | High Mobility Direct DPS & Area Denial |
| **Dreadnaught** | Accord Dreadnaught (76334) | Mammoth (76335) | Rhino (76336) / Arsenal (76337) | Heavy Armor, Suppression, Defensive Shields |
| **Biotech** | Accord Biotech (76338) | Dragonfly (76339) | Recluse (76340) | Healing, Bio-Poison, Siphon Damage |
| **Engineer** | Accord Engineer (76341) | Bastion (76342) | Electron (76343) | Deployable Turrets, Energy Shields, Boopers |
| **Recon** | Accord Recon (76344) | Nighthawk (76345) | Raptor (76346) | Long-range Sniping, SIN Scanners, Teleports |

---

## 2. Perk Slot & Point Allocation Schedule

In 1.7.1962, Perks are slotted in the Battleframe Garage (`SNV_LoadoutSlotter.lua`):
- Total Perk Point Budget: **31 Points** at Level 40.
- Perks cost between 1 and 8 perk points depending on tier.

| Level Band | Perk Points Gained | Cumulative Budget | Perk Slots Available | Available Perk Tiers |
|---|---|---|---|---|
| **1 – 9** | 0 | 0 Points | 0 Slots | None (Introductory Phase) |
| **10 – 19** | +1 / level | 10 Points (at L19) | Slot 1 & Slot 2 | Minor Perks (Cost: 1–2 pts) |
| **20 – 29** | +1 / level | 20 Points (at L29) | Slot 3 & Slot 4 | Intermediate Perks (Cost: 3–5 pts) |
| **30 – 39** | +1 / level | 30 Points (at L39) | Slot 5 & Slot 6 | Major Perks (Cost: 5–8 pts) |
| **40 (Max)** | +1 | 31 Points | All 7 Slots Active | Master & Frame-Specific Perks |

---

## 3. Visual & Shader Progression Curve

Battleframe armor energy conduits brighten dynamically with level. The client applies `EmissiveMultiplier` from `FrameProgressionLevel`:

| Level Tier | Emissive Range | Visual Visual Effect | Backpack Ornament ID |
|---|---|---|---|
| **Levels 1 – 6** | `2.00x – 3.25x` | Dim conduit pulse | Standard Chassis Model |
| **Levels 7 – 12** | `3.50x – 4.75x` | Moderate conduit glow | `10092` (Upgraded Jumpjet Cowling) |
| **Levels 13 – 20** | `5.00x – 6.75x` | Bright vibrant conduits | `10092` |
| **Levels 21 – 30** | `7.00x – 9.25x` | Intense glowing energetic circuits | `10092` |
| **Levels 31 – 40** | `9.50x – 11.75x` | Blinding overload radiance | `10092` |
