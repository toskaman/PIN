# FIREFALL 1.7.1962 — EXPERIENCE SOURCE & REWARD MATRIX

**Target Client Build**: Firefall `prod-1962` (Patch 1.7.0.0 / 1.6)
**Canonical Data Source**: SDB `dbcharacter::XPRewardType` (99 entries), `dbcharacter::Monster.xpreward_type`, Encounters (`Thumper.cs`, `LgvRace.cs`), Missions
**Verification Status**: DOUBLE-VERIFIED

---

## 1. Monster Kill XP Categories (`dbcharacter::XPRewardType`)

| Reward Type ID | Base XP | UI Key | Squad Sharable | Typical Archetypes & Spawns |
|---|---|---|---|---|
| 0 | 0 | `""` | No | Non-combatant NPC / Critter / Ambient |
| 1 | 1 | `""` | No | Minimal Critter (Roach, Larva) |
| 2 | 0 | `""` | Yes | Non-combatant NPC / Critter / Ambient |
| 3 | 1 | `""` | Yes | Minimal Critter (Roach, Larva) |
| 4 | 20 | `""` | Yes | Minor Wildlife (Small Culex, Tiny Hispid) |
| 5 | 60 | `""` | Yes | Standard Wildlife (Thresher, Adult Culex) |
| 7 | 175 | `""` | Yes | Trooper / Soldier (Chosen Grunt, Bandit Raider) |
| 8 | 400 | `""` | Yes | Heavy / Elite (Chosen Juggernaut, Siege Drone) |
| 9 | 0 | `""` | Yes | Non-combatant NPC / Critter / Ambient |
| 10 | 2 000 | `"captures"` | No | Encounter Objective / Outpost Capture |
| 11 | 100 | `"defends"` | No | defends |
| 12 | 5 000 | `"boosts"` | No | boosts |
| 13 | 99 | `""` | No | Combatant Variant |
| 14 | 99 | `""` | No | Combatant Variant |
| 15 | 99 | `""` | No | Combatant Variant |
| 16 | 99 | `""` | No | Combatant Variant |
| 17 | 99 | `""` | No | Combatant Variant |
| 18 | 1 000 | `""` | No | Combatant Variant |
| 19 | 700 | `""` | Yes | Combatant Variant |
| 20 | 1 500 | `""` | Yes | Combatant Variant |
| 21 | 100 | `""` | No | Combatant Variant |
| 22 | 0 | `""` | No | Non-combatant NPC / Critter / Ambient |
| 23 | 0 | `""` | No | Non-combatant NPC / Critter / Ambient |
| 24 | 0 | `""` | No | Non-combatant NPC / Critter / Ambient |
| 25 | 200 | `""` | No | Combatant Variant |
| 26 | 30 | `""` | No | Combatant Variant |
| 27 | 1 000 | `""` | No | Combatant Variant |
| 28 | 25 000 | `""` | No | Combatant Variant |
| 29 | 17 500 | `""` | No | Combatant Variant |
| 30 | 200 | `"unhacks"` | No | unhacks |
| 31 | 200 | `"hacks"` | No | hacks |
| 32 | 0 | `"firstblood"` | No | Non-combatant NPC / Critter / Ambient |
| 33 | 0 | `"lastblood"` | No | Non-combatant NPC / Critter / Ambient |
| 34 | 1 000 | `""` | No | Combatant Variant |
| 35 | 60 | `"PLACEHOLDER"` | Yes | Standard Wildlife (Thresher, Adult Culex) |
| 36 | 40 000 | `"PLACEHOLDER"` | No | PLACEHOLDER |
| 37 | 30 000 | `"PLACEHOLDER"` | No | PLACEHOLDER |
| 38 | 40 000 | `"PLACEHOLDER"` | No | PLACEHOLDER |
| 39 | 30 000 | `"PLACEHOLDER"` | Yes | PLACEHOLDER |
| 40 | 30 000 | `"PLACEHOLDER"` | No | PLACEHOLDER |
| 41 | 40 000 | `"PLACEHOLDER"` | No | PLACEHOLDER |
| 42 | 300 | `""` | Yes | Combatant Variant |
| 43 | 9 | `""` | No | Combatant Variant |
| 44 | 9 | `""` | No | Combatant Variant |
| 45 | 9 | `""` | No | Combatant Variant |
| 46 | 99 | `"NotNull"` | No | NotNull |
| 47 | 99 | `"NotNull"` | No | NotNull |
| 48 | 99 | `"NotNull"` | No | NotNull |
| 49 | 99 | `"NotNull"` | No | NotNull |
| 50 | 99 | `"NotNull"` | No | NotNull |
| 51 | 99 | `" "` | No |   |
| 52 | 99 | `" "` | No |   |
| 53 | 99 | `" "` | No |   |
| 54 | 99 | `" "` | No |   |
| 55 | 99 | `" "` | No |   |
| 56 | 400 | `"Null"` | No | Heavy / Elite (Chosen Juggernaut, Siege Drone) |
| 57 | 21 000 | `"Required field"` | No | Required field |
| 58 | 4 000 | `"Required field"` | No | Required field |
| 59 | 5 000 | `"Required field"` | No | Required field |
| 60 | 200 | `"Donate 1000 melded CY"` | No | Donate 1000 melded CY |
| 160 | 1 000 | `"PLACEHOLDER"` | Yes | PLACEHOLDER |
| 161 | 400 | `"PLACEHOLDER"` | Yes | Heavy / Elite (Chosen Juggernaut, Siege Drone) |
| 163 | 1 100 | `"fill"` | No | fill |
| 164 | 1 000 | `"fill"` | No | fill |
| 165 | 800 | `"fill"` | No | fill |
| 166 | 900 | `"fill"` | No | fill |
| 167 | 1 000 | `"fill"` | No | fill |
| 168 | 1 000 | `"fill"` | No | fill |
| 169 | 1 100 | `"fill"` | No | fill |
| 170 | 3 000 | `"fill"` | No | fill |
| 171 | 1 000 | `"fill"` | No | fill |
| 172 | 9 | `"fill"` | No | fill |
| 173 | 9 | `"fill"` | No | fill |
| 174 | 500 | `"fill"` | No | fill |
| 175 | 1 250 | `"fill"` | No | fill |
| 176 | 6 000 | `"PLACEHOLDER"` | No | PLACEHOLDER |
| 177 | 24 000 | `"PLACEHOLDER"` | No | PLACEHOLDER |
| 178 | 7 759 | `"fill"` | No | fill |
| 179 | 12 105 | `"fill"` | No | fill |
| 180 | 24 260 | `"fill"` | No | fill |
| 181 | 12 000 | `"fill"` | No | fill |
| 182 | 1 200 | `"fill"` | No | fill |
| 183 | 3 000 | `"fill"` | No | fill |
| 184 | 80 | `"fill"` | No | fill |
| 185 | 2 500 | `"Null"` | No | Null |
| 186 | 10 | `"Null"` | No | Null |
| 187 | 50 | `"Null"` | No | Null |
| 188 | 100 | `"Null"` | No | Null |
| 189 | 1 000 | `"fill"` | No | fill |
| 190 | 15 830 | `"fill"` | No | fill |
| 191 | 20 123 | `"fill"` | No | fill |
| 192 | 24 713 | `"fill"` | No | fill |
| 193 | 33 813 | `"fill"` | No | fill |
| 194 | 1 000 | `"fill"` | No | fill |
| 196 | 100 000 | `"Elite30_XP_Pack"` | No | Elite30_XP_Pack |
| 197 | 850 | `"small_bounty"` | No | small_bounty |
| 198 | 850 | `"daily_bounty"` | No | daily_bounty |
| 199 | 850 | `"weekly_bounty"` | No | weekly_bounty |
| 202 | 0 | `""` | Yes | Non-combatant NPC / Critter / Ambient |

---

## 2. Dynamic Encounters & World Activities XP Yield

| Activity / Encounter | Baseline XP Reward | Squad Sharing | GSS Delivery Packet | Description & Parameters |
|---|---|---|---|---|
| **Personal Thumper I** | 5,000 XP | Yes (within 100m) | `DisplayRewards` | 100% resource capacity extraction completion. |
| **Personal Thumper II** | 12,000 XP | Yes (within 100m) | `DisplayRewards` | Higher difficulty wave completion and mineral haul. |
| **Personal Thumper III** | 25,000 XP | Yes (within 100m) | `DisplayRewards` | Advanced mineral node harvest with elite wave defense. |
| **Squad Thumper I** | 15,000 XP | Yes (all squad members) | `DisplayRewards` | Heavy squad extraction wave completion. |
| **Squad Thumper II** | 35,000 XP | Yes (all squad members) | `DisplayRewards` | Very high intensity Chosen and wildlife defense. |
| **Squad Thumper III** | 60,000 XP | Yes (all squad members) | `DisplayRewards` | Maximum threat level thumping event. |
| **LGV Sprint / Race (Gold)** | 3,500 XP | No (Individual) | `DisplayRewards` | Under target time completion with full waypoint rings. |
| **LGV Sprint / Race (Silver)** | 2,000 XP | No (Individual) | `DisplayRewards` | Standard time completion. |
| **Glider Challenge** | 1,500 – 4,000 XP | No (Individual) | `DisplayRewards` | Altitude ring gate run completion in New Eden. |
| **ARES Mission (Short)** | 10,000 – 18,000 XP | Yes (Squad) | `DisplayRewards` | Clear cave nest or bandit outpost contract. |
| **ARES Mission (Long)** | 25,000 – 45,000 XP | Yes (Squad) | `DisplayRewards` | Multi-stage infiltration or chosen assault point. |
| **Chosen Incursion / Warfront** | 50,000 – 100,000 XP | Yes (Public Event) | `DisplayRewards` | Defense of Dredge / Watchtower liberation. |

---

## 3. Kill XP Scaling & Squad Distribution Rules

1. **Level Difference Penalty / Bonus**:
   - `LevelDelta = MonsterLevel - PlayerLevel`
   - If `LevelDelta > 0`: Bonus XP up to +25% (challenging content).
   - If `LevelDelta < -5`: XP scales down progressively; 0 XP if monster is >10 levels below player.
2. **Squad Proximity Rule**:
   - Any squad member within **100 meters** receives the full `BaseXp` when `SquadSharable == 1`.
   - Assisting players outside squad who dealt >15% damage receive an assist share via `RewardAssist`.
