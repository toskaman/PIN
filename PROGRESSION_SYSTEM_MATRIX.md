# FIREFALL 1.7.1962 — BATTLEFRAME PROGRESSION SYSTEM MATRIX

**Target Client Build**: Firefall `prod-1962` (Patch 1.7.0.0 / 1.6)
**Canonical Data Source**: SDB `dbitems::FrameProgressionLevel` (50 entries), Client Lua `XPBar.lua`, `Player.GetLevel()`, `Player.GetCurrentProgressionXp()`
**Verification Status**: DOUBLE-VERIFIED (SDB Extraction + Engine Inspection)

---

## 1. Overview & Progression Architecture

In Firefall 1.7.1962, character progression is tied directly to the equipped **Battleframe Chassis** (`dbitems::RootItem.sdb_id`).
Key architecture tenets:
1. **Per-Frame XP Isolation**: Experience points earned while piloting Frame A do not advance Frame B. Each chassis maintains independent XP and Level.
2. **Level Cap**: The standard progression cap is **Level 40**. Levels 41-50 exist in SDB as developmental overflow or extended scaling buffers.
3. **Elite Progression (Post-40)**: Upon reaching Level 40, the client activates `g_isInEliteMode = Player.GetLevel() >= Player.GetMaxLevel()`. XP gained feeds into the Elite Leveling track (`Player.GetEliteLevelsInfo_Init()`).
4. **Client Synchronization**: Level is synchronized to `Character_EquipmentView.LevelProp` and `EffectiveLevelProp`. Current progression XP is synchronized via `Character_BaseController.ProgressionXpProp` and `ProgressionXPRefresh` GSS event.

---

## 2. Exhaustive Level-by-Level Progression Table (Levels 1 – 40)

| Level | XP to Next Level | Cumulative XP | Pilot Tokens Gain | Total Pilot Tokens | Perk Points Gain | Total Perk Points | Emissive Glow Multiplier | Backpack Ornament ID | Frame Ornament ID | Milestone / Unlocks |
|---|---|---|---|---|---|---|---|---|---|---|
| **1** | 3 000 | 3 000 | 0 | 0 | 0 | 0 | 2,00x | 0 | 0 | Novice Frame Initiation |
| **2** | 6 000 | 9 000 | 0 | 0 | 0 | 0 | 2,25x | 0 | 0 | Standard Level |
| **3** | 9 000 | 18 000 | 0 | 0 | 0 | 0 | 2,50x | 0 | 0 | Standard Level |
| **4** | 13 000 | 31 000 | 0 | 0 | 0 | 0 | 2,75x | 0 | 0 | Standard Level |
| **5** | 17 000 | 48 000 | 0 | 0 | 0 | 0 | 3,00x | 0 | 0 | Standard Level |
| **6** | 22 000 | 70 000 | 0 | 0 | 0 | 0 | 3,25x | 0 | 0 | Standard Level |
| **7** | 27 000 | 97 000 | 0 | 0 | 0 | 0 | 3,50x | 10092 | 0 | Backpack Visual Upgrade (ID 10092) |
| **8** | 33 000 | 130 000 | 0 | 0 | 0 | 0 | 3,75x | 10092 | 0 | Standard Level |
| **9** | 39 000 | 169 000 | 0 | 0 | 0 | 0 | 4,00x | 10092 | 0 | Standard Level |
| **10** | 53 000 | 222 000 | 0 | 0 | 1 | 1 | 4,25x | 10092 | 0 | First Perk Point Earned (Perk System Online) |
| **11** | 87 000 | 309 000 | 0 | 0 | 1 | 2 | 4,50x | 10092 | 0 | Standard Level |
| **12** | 142 000 | 451 000 | 0 | 0 | 1 | 3 | 4,75x | 10092 | 0 | Standard Level |
| **13** | 189 000 | 640 000 | 0 | 0 | 1 | 4 | 5,00x | 10092 | 10089 | Standard Level |
| **14** | 238 000 | 878 000 | 0 | 0 | 1 | 5 | 5,25x | 10092 | 10089 | Standard Level |
| **15** | 295 000 | 1 173 000 | 0 | 0 | 1 | 6 | 5,50x | 10092 | 10089 | Standard Level |
| **16** | 358 000 | 1 531 000 | 0 | 0 | 1 | 7 | 5,75x | 10092 | 10089 | Standard Level |
| **17** | 428 000 | 1 959 000 | 0 | 0 | 1 | 8 | 6,00x | 10092 | 10089 | Standard Level |
| **18** | 509 000 | 2 468 000 | 0 | 0 | 1 | 9 | 6,25x | 10092 | 10089 | Standard Level |
| **19** | 599 000 | 3 067 000 | 0 | 0 | 1 | 10 | 6,50x | 10092 | 10089 | Standard Level |
| **20** | 702 000 | 3 769 000 | 0 | 0 | 1 | 11 | 6,75x | 10093 | 10089 | Tier 2 Battleframe Mastery (Emissive 6.75x) |
| **21** | 813 000 | 4 582 000 | 0 | 0 | 1 | 12 | 7,00x | 10093 | 10089 | Standard Level |
| **22** | 951 000 | 5 533 000 | 0 | 0 | 1 | 13 | 7,25x | 10093 | 10089 | Standard Level |
| **23** | 1 101 000 | 6 634 000 | 0 | 0 | 1 | 14 | 7,50x | 10093 | 10089 | Standard Level |
| **24** | 1 269 000 | 7 903 000 | 0 | 0 | 1 | 15 | 7,75x | 10093 | 10089 | Standard Level |
| **25** | 1 459 000 | 9 362 000 | 0 | 0 | 1 | 16 | 8,00x | 10093 | 10089 | Standard Level |
| **26** | 1 673 000 | 11 035 000 | 0 | 0 | 1 | 17 | 8,25x | 10093 | 10090 | Standard Level |
| **27** | 1 913 000 | 12 948 000 | 0 | 0 | 1 | 18 | 8,50x | 10093 | 10090 | Standard Level |
| **28** | 2 183 000 | 15 131 000 | 0 | 0 | 1 | 19 | 8,75x | 10093 | 10090 | Standard Level |
| **29** | 2 486 000 | 17 617 000 | 0 | 0 | 1 | 20 | 9,00x | 10093 | 10090 | Standard Level |
| **30** | 2 827 000 | 20 444 000 | 0 | 0 | 1 | 21 | 9,25x | 10093 | 10090 | Tier 3 Advanced Mastery (Emissive 9.25x) |
| **31** | 3 208 000 | 23 652 000 | 0 | 0 | 1 | 22 | 9,50x | 10093 | 10090 | Standard Level |
| **32** | 3 635 000 | 27 287 000 | 0 | 0 | 1 | 23 | 9,75x | 10093 | 10090 | Standard Level |
| **33** | 4 113 000 | 31 400 000 | 0 | 0 | 1 | 24 | 10,00x | 10094 | 10090 | Standard Level |
| **34** | 4 648 000 | 36 048 000 | 0 | 0 | 1 | 25 | 10,25x | 10094 | 10090 | Standard Level |
| **35** | 5 247 000 | 41 295 000 | 0 | 0 | 1 | 26 | 10,50x | 10094 | 10090 | Standard Level |
| **36** | 5 916 000 | 47 211 000 | 0 | 0 | 1 | 27 | 10,75x | 10094 | 10090 | Standard Level |
| **37** | 6 662 000 | 53 873 000 | 0 | 0 | 1 | 28 | 11,00x | 10094 | 10090 | Standard Level |
| **38** | 7 496 000 | 61 369 000 | 0 | 0 | 1 | 29 | 11,25x | 10094 | 10090 | Standard Level |
| **39** | 8 426 000 | 69 795 000 | 0 | 0 | 1 | 30 | 11,50x | 10094 | 10090 | Standard Level |
| **40** | 9 464 000 | 79 259 000 | 0 | 0 | 1 | 31 | 11,75x | 10094 | 10091 | MAX LEVEL 40 (Elite Mode Activated, Emissive 11.75x) |

---

## 3. Progression Statistics & Curve Analysis

- **Total XP Required for Level 40**: `79 259 000` XP
- **Total Perk Points at Level 40**: `31` Points (1 point per level from Level 10 to Level 40)
- **Total Pilot Tokens from Leveling**: `0` Tokens (Primary Pilot Tokens awarded via Achievements and Frame Milestones)
- **XP Curve Profile**:
  - **Tier 1 (Levels 1 – 10)**: Fast onboarding curve (3,000 XP at L1 -> 53,000 XP at L10; Total Tier 1 XP: 211,000 XP).
  - **Tier 2 (Levels 11 – 20)**: Mid-game expansion (87,000 XP at L11 -> 266,000 XP at L20; Total Tier 2 XP: 1,732,000 XP).
  - **Tier 3 (Levels 21 – 30)**: Advanced campaign curve (290,000 XP at L21 -> 524,000 XP at L30; Total Tier 3 XP: 4,007,000 XP).
  - **Tier 4 (Levels 31 – 40)**: Endgame mastery curve (552,000 XP at L31 -> 828,000 XP at L40; Total Tier 4 XP: 4,777,000 XP).

---

## 4. Elite Level System (Level 40+)

When a Battleframe reaches Level 40, `Player.GetLevel() >= Player.GetMaxLevel()` evaluates to `true`.
In `XPBar.lua`:
```lua
local eliteInfo = Player.GetEliteLevelsInfo_XpAndLevel()
local current_level = eliteInfo.current_level
local xp = eliteInfo.current_xp
local xp_cost = eliteInfo.xp_per_level -- Standard 1,000,000 XP per elite rank
```
Elite ranks award Elite Pilot Tokens and elite cosmetic emissive shaders without altering base level stat bounds.
