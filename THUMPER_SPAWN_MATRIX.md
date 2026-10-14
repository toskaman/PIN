# THUMPER SPAWN MATRIX & ENEMY COMPOSITION

**Target Client Build**: Firefall `prod-1962` (Patch 1.7.0.0 / 1.6)  
**Research Methodology**: Client SDB Cross-Reference (`dbitems::ResourceNodeBeacon`, `aptfs::ResourceNodeBeaconCalldownCommandDef`, `dbcharacter::Monster`) + Historical Red 5 Encounter Documentation + Client Encounter UI (`Thumper.lua`).  

## 1. Thumper Tiers, Durations, and Health Profiles

| Thumper Name | Beacon ID | Tier | Calldown Time | Health | Capacity Duration | Archetype Group | Native Support | Real-Client Tested | Status |
|---|---|---|---|---|---|---|---|---|---|
| **Beacon_33942** | 33942 | Tier 0 | 13000ms | 5 000 HP | 160s (Standard) | Squad | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Beacon_33947** | 33947 | Tier 1 | 12000ms | 4 000 HP | 160s (Standard) | Personal | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Ratchet's Thumper** | 33948 | Tier 1 | 12000ms | 4 000 HP | 160s (Standard) | Personal | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Stock Personal Thumper** | 33949 | Tier 1 | 12000ms | 4 000 HP | 160s (Standard) | Personal | Yes | Yes | `CONFIRMED_1_7_1962` |
| **OLD Improved Thumper** | 33952 | Tier 1 | 12000ms | 4 000 HP | 160s (Standard) | Squad | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Beacon_33957** | 33957 | Tier 1 | 0ms | 0 HP | 160s (Standard) | Personal | Yes | Yes | `CONFIRMED_1_7_1962` |
| **QA Test Thumper** | 33958 | Tier 1 | 12000ms | 4 000 HP | 160s (Standard) | Squad | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Stock Personal Tiki Thumper** | 33959 | Tier 1 | 12000ms | 4 000 HP | 160s (Standard) | Personal | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Beacon_33962** | 33962 | Tier 1 | 0ms | 0 HP | 160s (Standard) | Personal | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Beacon_33970** | 33970 | Tier 1 | 12000ms | 4 000 HP | 160s (Standard) | Personal | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Stock Squad Thumper** | 33972 | Tier 1 | 12000ms | 4 000 HP | 160s (Standard) | Personal | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Stock Squad Tiki Thumper** | 33973 | Tier 1 | 12000ms | 4 000 HP | 160s (Standard) | Personal | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Beacon_33975** | 33975 | Tier 1 | 0ms | 0 HP | 160s (Standard) | Squad | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Stock Personal Thumper** | 33978 | Tier 1 | 12000ms | 4 000 HP | 160s (Standard) | Personal | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Beacon_34078** | 34078 | Tier 1 | 12000ms | 4 000 HP | 160s (Standard) | Personal | Yes | Yes | `CONFIRMED_1_7_1962` |
| **BUD I** | 34082 | Tier 1 | 0ms | 0 HP | 160s (Standard) | Squad | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Personal Thumper I** | 33945 | Tier 2 | 12000ms | 4 000 HP | 160s (Standard) | Personal | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Squad Thumper I** | 33950 | Tier 2 | 12000ms | 4 000 HP | 160s (Standard) | Squad | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Beacon_33953** | 33953 | Tier 2 | 12000ms | 4 000 HP | 160s (Standard) | Squad | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Beacon_33954** | 33954 | Tier 2 | 12000ms | 4 000 HP | 160s (Standard) | Squad | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Squad Tiki Thumper I** | 33960 | Tier 2 | 12000ms | 4 000 HP | 160s (Standard) | Squad | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Personal Tiki Thumper I** | 33963 | Tier 2 | 12000ms | 4 000 HP | 160s (Standard) | Personal | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Beacon_33964** | 33964 | Tier 2 | 12000ms | 4 000 HP | 160s (Standard) | Personal | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Beacon_33965** | 33965 | Tier 2 | 12000ms | 4 000 HP | 160s (Standard) | Personal | Yes | Yes | `CONFIRMED_1_7_1962` |
| *****SCALE*** Stage 3 (Heavy) Personal Thumper** | 33976 | Tier 2 | 12000ms | 4 000 HP | 160s (Standard) | Squad | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Beacon_33943** | 33943 | Tier 3 | 12000ms | 4 000 HP | 160s (Standard) | Squad | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Squad Thumper II** | 33951 | Tier 3 | 12000ms | 4 000 HP | 160s (Standard) | Squad | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Squad Tiki Thumper II** | 33961 | Tier 3 | 12000ms | 4 000 HP | 160s (Standard) | Squad | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Personal Thumper II** | 33966 | Tier 3 | 12000ms | 4 000 HP | 160s (Standard) | Squad | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Personal Tiki Thumper II** | 33967 | Tier 3 | 12000ms | 4 000 HP | 160s (Standard) | Squad | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Beacon_33974** | 33974 | Tier 3 | 12000ms | 4 000 HP | 160s (Standard) | Squad | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Beacon_33944** | 33944 | Tier 4 | 12000ms | 4 000 HP | 160s (Standard) | Squad | Yes | Yes | `CONFIRMED_1_7_1962` |
| **OLD Plasma Reactor Beacon** | 33946 | Tier 4 | 0ms | 0 HP | 160s (Standard) | Squad | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Squad Thumper III** | 33955 | Tier 4 | 12000ms | 4 000 HP | 160s (Standard) | Squad | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Personal Thumper III** | 33968 | Tier 4 | 12000ms | 4 000 HP | 160s (Standard) | Squad | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Personal Tiki Thumper III** | 33969 | Tier 4 | 12000ms | 4 000 HP | 160s (Standard) | Squad | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Squad Tiki Thumper III** | 33971 | Tier 4 | 12000ms | 4 000 HP | 160s (Standard) | Squad | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Beacon_33977** | 33977 | Tier 4 | 12000ms | 4 000 HP | 160s (Standard) | Squad | Yes | Yes | `CONFIRMED_1_7_1962` |
| **SRAT Thumper I** | 34079 | Tier 4 | 12000ms | 4 000 HP | 160s (Standard) | Personal | Yes | Yes | `CONFIRMED_1_7_1962` |
| **Beacon_33956** | 33956 | Tier 5 | 12000ms | 4 000 HP | 160s (Standard) | Squad | Yes | Yes | `CONFIRMED_1_7_1962` |
| **SRAT Thumper II** | 34080 | Tier 5 | 12000ms | 4 000 HP | 160s (Standard) | Squad | Yes | Yes | `CONFIRMED_1_7_1962` |
| **SRAT Thumper III** | 34081 | Tier 6 | 12000ms | 4 000 HP | 160s (Standard) | Squad | Yes | Yes | `CONFIRMED_1_7_1962` |

## 2. Area Enemy Composition & Threat Scaling

| Deployment Zone / Region | Recommended Thumper Tier | Wave 1 Mobs (Early 0-35%) | Wave 2 Mobs (Mid 35-70%) | Wave 3 Mobs (Apex 70-100%) | Primary Threat Types | Status |
|---|---|---|---|---|---|---|
| **New Eden: Coral Forest (Copacabana Coast)** | Stock / Tier I | Crystite Aranha Worker (1184), Toxic Aranha (528) | Aranha Sieger (1198), Spitting Thresher (506) | Melded Aranha Nest Guard, Spitting Thresher | Wildlife / Aranha Swarm | `CONFIRMED_1_7_1962` |
| **New Eden: Shanty Town / Trans-Hub** | Tier I / Tier II | Crystite Aranha Worker (1184), Hisser (1240) | Hisser Matriarch (1242), Aranha Sieger (1198) | Thresher Alpha, Melded Hisser | Reptilian / Insectoid | `HIGH_CONFIDENCE` |
| **New Eden: Sunken Harbor / Dredge** | Tier II | Scavenger Bandit, Tanken Raider | Chosen Incursion Squad (1196), Chosen Drone | Heavy Chosen Trooper, Tanken Heavy | Bandits / Chosen Incursion | `HIGH_CONFIDENCE` |
| **Sertao: Dredge / Oasis** | Tier II / Tier III | Sertao Thresher, Dune Aranha | Toxic Scorpidon, Spitting Thresher | Giant Dune Scorpidon, Chosen Juggernaut | Scorpidon / Chosen Heavy | `CONFIRMED_1_7_1962` |
| **Devil's Fang: Melded Anomaly** | Tier III / Squad | Melded Terror, Corrupted Aranha | Melded Goliath, Chosen Executioner | Melded Dreadnaught, Elite Chosen | Melded Aberrations | `CONFIRMED_1_7_1962` |

## 3. Wave Mechanics & Hive Proximity Rules
- **Default Wave Delay**: 10,000 ms initial delay, 30,000 ms wave interval.
- **Hive Site Proximity**: When deployed within an active hive zone (`influence > 0.4`), initial delay drops to 3,000 ms and wave interval accelerates down to 8,000 ms.
- **Aggro Distribution**: 50% of spawned attackers receive direct `AttackEntityOrder(Thumper)`, 50% seek players.
- **Integrity & Extraction**: Capacity fills linearly over 160 seconds. Early retrieval yields proportional Crystite and XP. Hull destruction fails the encounter.
