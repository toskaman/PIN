# Firefall v0.8 Reconstruction — Test Infrastructure & Quality Assurance Specification (TEST_INFRA.md)

**Workspace**: `toskaman/PIN`  
**Target Milestone**: Firefall v0.8 Transition Reconstruction & Nanoprinter Reconstitution  
**Governing Standard**: 4-Tier Test Engineering Framework  
**Author**: E2E Test Writer  
**Status**: APPROVED / ACTIVE  

---

## 1. Overview & Architecture

This document defines the comprehensive end-to-end verification framework for the **Firefall v0.8 Reconstruction Project**. Following the **Firefall Research-First Multi-Version Reconstruction Doctrine** (`.agents/skills/firefall-reconstruction/SKILL.md`), all deliverables across Requirements **R1, R2, R3, and R4** must undergo strict empirical verification.

The testing architecture follows a 4-tier methodology:
- **Tier 1: Feature Coverage (Unit & Component Level)**: Minimum of 5 discrete, authoritative test cases for each requirement (R1: Source Mapping, R2: Package Acquisition & PE Audit, R3: Static DB Extraction, R4: UI & Nanoprinter Reconstitution).
- **Tier 2: Boundary, Corner & Adversarial Cases**: Resilience against corrupted hashes, malformed PE structures, empty records, memory leaks, and encoding anomalies.
- **Tier 3: Cross-Feature Integration Chains**: Inter-module contract validations tracing artifacts from CDN URLs $\rightarrow$ Cryptographic Hashes $\rightarrow$ Unpacked Binaries $\rightarrow$ SDB Schemas $\rightarrow$ Lua/XML MPU Client Panel execution.
- **Tier 4: Real-World Simulation & Forensic Verification**: Cold start execution, offline archival audit, in-game terminal interaction simulation, and anti-tamper forensic assertions.

```
Testing Pipeline Architecture:
┌────────────────────────────────────────────────────────────────────────┐
│                   Tier 1: Feature Coverage (R1 - R4)                   │
├───────────────────┬────────────────────┬──────────────────┬────────────┤
│ R1: Sources (≥5)  │ R2: Artifacts (≥5) │ R3: SDB/Ext (≥5) │ R4: UI (≥5)│
└─────────┬─────────┴──────────┬─────────┴─────────┬────────┴─────┬──────┘
          │                    │                   │              │
          ▼                    ▼                   ▼              ▼
┌────────────────────────────────────────────────────────────────────────┐
│                Tier 2: Boundary & Corner Case Tests                    │
│   (Malformed Hashes, Corrupted PEs, Zero-Bytes, Encoding, Widget Leaks)│
└───────────────────────────────────┬────────────────────────────────────┘
                                    │
                                    ▼
┌────────────────────────────────────────────────────────────────────────┐
│             Tier 3: Cross-Feature Integration Chains                   │
│   (CDN URL ↔ Raw Binary ↔ SDB JSON Schema ↔ MPU Addon Rendering)       │
└───────────────────────────────────┬────────────────────────────────────┘
                                    │
                                    ▼
┌────────────────────────────────────────────────────────────────────────┐
│            Tier 4: Real-World & Forensic Verification                  │
│   (Offline Archival Audit, 60-Poll MPU Sim, Anti-Cheat Forensic Audit) │
└────────────────────────────────────────────────────────────────────────┘
```

---

## 2. Test Execution & Automation Stack

Tests are automated using standard Python (`pytest`) alongside the high-performance Lua runtime (`lupa`) and PE parsing libraries (`pefile`):

- **Primary Test Runner**: `pytest -v Tests/Reconstruction/test_firefall_08_reconstruction.py`
- **Client Panel Lua Harness**: `python Tests/ClientPanel/run_mpu_harness.py`
- **C# / xUnit Integration Suite**: `dotnet test Tests/PIN.Tests/PIN.Tests.csproj --filter "FullyQualifiedName~Fabrication|Nanoprinter"`

### Execution Pre-requisites
1. Python 3.10+ with `pytest`, `pefile`, and `lupa` installed.
2. UTF-8 file encoding across all Markdown, Lua, JSON, and XML assets.
3. Access to `research/firefall/0.8/`, `client/Addons/MPU/`, and `Tests/ClientPanel/`.

---

## 3. Tier 1: Feature Coverage (≥5 Tests per Feature)

### 3.1 Requirement R1: Archival Source Mapping & Provenance (≥5 Tests)

Authoritative sources: `ORIGINAL_REQUEST.md`, Explorer 1 Survey Report (`.agents/explorer_survey_1/survey_report.md`), Explorer 2 Survey Report (`.agents/explorer_survey_2/survey_report.md`).

| Test ID | Test Name | Target / Input | Expected Output / Assertion | Authoritative Source |
|---|---|---|---|---|
| **T1-R1-01** | `test_sources_file_existence` | File `research/firefall/0.8/SOURCES.md` | File exists, size > 2,000 bytes, valid Markdown format. | `ORIGINAL_REQUEST.md` § Acceptance Criteria |
| **T1-R1-02** | `test_sources_cdn_cartography` | `SOURCES.md` content | Contains live Wayback CDX endpoints for: `dl.firefallthegame.com` (beta-1667), `dl-production.firefallthegame.com` (beta-1725), `dl.firefall.com` (beta-1847/1869). | Explorer 1 Survey § 2 |
| **T1-R1-03** | `test_sources_mirror_endpoints` | `SOURCES.md` content | Contains verified mirror documentation for: `download.com.vn` (with base64 decoded link to `beta-1714/1/FirefallInstaller.exe`), `Uptodown` (App ID 23599, File ID 46993), Softonic, and AusGamers. | Explorer 2 Survey § 2, 4 |
| **T1-R1-04** | `test_sources_archive_torrents` | `SOURCES.md` content | Documents Internet Archive identifiers: `nexora-studio-firefall-client` (1.5.1962 baseline) and `Ephemeral_Software_Collection_Firefall_2013-2015` (CurseForge addon repository). | Explorer 2 Survey § 5.3 |
| **T1-R1-05** | `test_sources_herdprotect_hashes` | `SOURCES.md` content | Contains authentic hashes for: Build 1694 (`db268346...`), Build 1724 (`ea3fce69...`), Build 1725 (`b0f766ad...`), and Jan 29 2014 0.8 installer (`c0a65431...`). | Explorer 1 Survey § 4, Explorer 2 Survey § 6 |
| **T1-R1-06** | `test_sources_davelantor_attribution` | `SOURCES.md` content | Documents video ID `qWYe54HxGUY`, title, upload date `2013-03-30`, build watermark `1580r58507`, and pre-release beta banner. | Explorer 1 Survey § 5, Explorer 2 Survey § 3 |

### 3.2 Requirement R2: Raw Artifact Acquisition & PE Cryptographic Auditing (≥5 Tests)

Authoritative sources: Physical files in `research/firefall/0.8/`, `PE_AUDIT.md`, Explorer 1 & 2 forensic hash ledgers.

| Test ID | Test Name | Target / Input | Expected Output / Assertion | Authoritative Source |
|---|---|---|---|---|
| **T1-R2-01** | `test_raw_installer_beta1667_sha256` | `research/firefall/0.8/FirefallInstaller_beta1667.exe` | File exists, size = `17,830,272` bytes, SHA-256 = `4aa91add9728464ea88ebc2b8f1163669ace7e1954d2d18389201c1f6f82da96`. | Uptodown / Explorer 1 Survey § 1 |
| **T1-R2-02** | `test_raw_launcher_beta1725_sha256` | `research/firefall/0.8/FirefallLauncher_beta1725.exe` | File exists, size = `3,603,240` bytes, SHA-256 = `bc142719128d5efc56a56023f21d3f2dd993573e9e17515ce1d36552f72d0f95`. | Wayback dl-production / Explorer 1 Survey § 1 |
| **T1-R2-03** | `test_raw_addons_archive_presence` | `research/firefall/0.8/Ephemeral_Software_Collection_Firefall_2013-2015.zip` | Archive file exists, size > 40 MB, SHA-1 = `88326e5690af53ff4b607fb47260bef66f74d2fc`. | Internet Archive / Explorer 2 Survey § 5.3 |
| **T1-R2-04** | `test_pe_audit_report_validity` | `research/firefall/0.8/PE_AUDIT.md` | File exists, contains section for each acquired executable, documenting PE TimeDateStamp, Machine Type, Linker Version, and Subsystem. | `PROJECT.md` § Interface Contracts |
| **T1-R2-05** | `test_pe_digital_certificates_audit` | `research/firefall/0.8/PE_AUDIT.md` | Contains digital certificate serial audits distinguishing Cert 1 (`7B20BF...`, 2011–2013) from Cert 2 (`1959BB...`, 2013–2014). | Explorer 1 Survey § 4.3 |
| **T1-R2-06** | `test_pe_binary_header_inspection` | Direct PE parsing of `FirefallInstaller_beta1667.exe` and `FirefallLauncher_beta1725.exe` via `pefile` | PE headers parse successfully, Machine = 0x14C (IMAGE_FILE_MACHINE_I386), Subsystem = 0x2 (IMAGE_SUBSYSTEM_WINDOWS_GUI). | PE Format Specification |

### 3.3 Requirement R3: Static Database Analysis & Blueprint Extraction (≥5 Tests)

Authoritative sources: `research/firefall/0.8/extracted/`, `FauFau.Formats.StaticDB`, `CLASSIC_NANOPRINTER_UI_REFERENCE.md`.

| Test ID | Test Name | Target / Input | Expected Output / Assertion | Authoritative Source |
|---|---|---|---|---|
| **T1-R3-01** | `test_extracted_directories_structure` | `research/firefall/0.8/extracted/` | Contains dedicated directories: `installer_1667/`, `launcher_1725/`, and `addons/`. | `PROJECT.md` § Milestones M3 |
| **T1-R3-02** | `test_extracted_payload_binaries` | Subdirectories of `research/firefall/0.8/extracted/` | Contains unpacked assemblies: `DeploymentCommon.dll` (November 2013), `Launcher.exe`, and `setup.exe`. | Explorer 1 Survey § 1 |
| **T1-R3-03** | `test_blueprints_json_schema` | `research/firefall/0.8/extracted/dbitems_Blueprints.json` | JSON file exists, is non-empty list of objects with fields: `id`, `name`, `blueprint_type_id`, `item_type_id`, `craft_time_sec`. | `PROJECT.md` § Interface Contracts |
| **T1-R3-04** | `test_recipes_json_schema` | `research/firefall/0.8/extracted/dbfabrication_Recipe.json` | JSON file exists, list of objects with fields: `id`, `name`, `crystite_cost`, `ingredients` array. | `PROJECT.md` § Interface Contracts |
| **T1-R3-05** | `test_localized_text_json_coverage` | `research/firefall/0.8/extracted/dblocalization_LocalizedText.json` | JSON file exists, maps string IDs to localization records including English string (`en`), non-zero count. | `ORIGINAL_REQUEST.md` § R3 |
| **T1-R3-06** | `test_dynamic_resource_mapping` | Extraction documentation / schema | Maps 5 resource families (Ceramics, Polymers, Metals, Carbons, Biomaterials) across 3 variants (15 total). | `CLASSIC_NANOPRINTER_UI_REFERENCE.md` Part 6 |

### 3.4 Requirement R4: Native UI Reconstitution & MPU Client Panel (≥5 Tests)

Authoritative sources: `research/CLASSIC_NANOPRINTER_UI_REFERENCE.md`, `client/Addons/MPU/MPU.lua`, `MPU.xml`, `Tests/ClientPanel/run_mpu_harness.py`.

| Test ID | Test Name | Target / Input | Expected Output / Assertion | Authoritative Source |
|---|---|---|---|---|
| **T1-R4-01** | `test_ui_reference_document_completeness` | `research/CLASSIC_NANOPRINTER_UI_REFERENCE.md` | Document contains verified watermark `1580r58507`, pixel geometry (width 19.64% left, 20.2% right), and Eurostile typography. | `ORIGINAL_REQUEST.md` § R4 |
| **T1-R4-02** | `test_ui_extracted_assets_present` | `research/firefall/0.8/extracted/ui/` | Contains extracted period UI assets (Lua scripts, XML widget templates, textures). | `PROJECT.md` § Milestones M4 |
| **T1-R4-03** | `test_client_mpu_lua_syntax` | `client/Addons/MPU/MPU.lua` | File exists, size > 25 KB, valid Lua 5.1 syntax (loads via `lupa` or `luac` with zero syntax errors). | `PROJECT.md` § Code Layout |
| **T1-R4-04** | `test_client_mpu_xml_validity` | `client/Addons/MPU/MPU.xml` | File exists, size > 8 KB, well-formed XML structure containing `<Component>`, `<Frames>`, and `<Text>` widgets. | `PROJECT.md` § Code Layout |
| **T1-R4-05** | `test_client_mpu_synchronization` | Target `Documents\Firefall\Addons\MPU\` | Files `MPU.lua` and `MPU.xml` exist in user addons directory and match repository copies. | `PROJECT.md` § Interface Contracts |
| **T1-R4-06** | `test_mpu_harness_execution` | `Tests/ClientPanel/run_mpu_harness.py` | Runs 60 polls over 1,348 prints, exits with return code 0, prints `"OK: bounded and flat"`, live widgets remain stable (~1,318). | `Tests/ClientPanel/run_mpu_harness.py` |

---

## 4. Tier 2: Boundary, Corner & Adversarial Cases

| Test ID | Test Category | Target / Condition | Expected Behavior | Rationale / Defense |
|---|---|---|---|---|
| **T2-BC-01** | Hash Case-Insensitivity | SHA-256 strings in uppercase vs lowercase in `SOURCES.md` | Test normalizes all hex strings to lowercase before matching. | Prevents false negative failures due to format variations. |
| **T2-BC-02** | Truncated Artifact Detection | Synthetic 0-byte or corrupted file in `research/firefall/0.8/` | Test detects hash mismatch or premature EOF and raises descriptive `AssertionError`. | Prevents dummy/facade files from passing integrity checks. |
| **T2-BC-03** | Malformed PE Header Handling | Non-PE binary or truncated DOS stub | PE parser catches exception, reports corrupt header, fails verification gracefully. | Protects against corrupted web downloads. |
| **T2-BC-04** | Empty JSON Array Guard | Empty list `[]` in `dbitems_Blueprints.json` or `dbfabrication_Recipe.json` | Test asserts row count > 0; raises assertion failure on empty dataset. | Prevents empty dummy files from satisfying file existence checks. |
| **T2-BC-05** | SDB Schema Missing Field | Missing `id` or `craft_time_sec` in blueprint entry | Schema validator flags missing required keys and fails test. | Ensures data integrity between SDB extraction and game server models. |
| **T2-BC-06** | MPU Search Filter Boundary | Search query with empty string `""` or special chars (`*`, `?`, `[`) | Lua harness loads and filters tree without crashing; returns full or filtered list safely. | Validates Lua string matching pattern escaping in `unicode.find`. |
| **T2-BC-07** | MPU Widget Leak Under Pressure | Session simulation with `MPU_NOPOOL=1` environment variable set | Test harness detects growth > 64 widgets, exits code 1, reports leak. | Proves that the memory leak test is an active oracle, not a facade test. |
| **T2-BC-08** | Unicode & Encoding Integrity | Non-ASCII characters in `dblocalization_LocalizedText.json` (Russian, Chinese, German accents) | JSON deserializes with UTF-8 encoding without `UnicodeDecodeError`. | Ensures localization strings for international Firefall clients preserve fidelity. |

---

## 5. Tier 3: Cross-Feature Integration Chains

Integration tests exercise the dependencies between distinct project deliverables:

### Chain 1: Provenance to Binary Verification (`R1 ↔ R2`)
- **Test ID**: `T3-INT-01` (`test_provenance_to_binary_hash_consistency`)
- **Execution Flow**:
  1. Parse `research/firefall/0.8/SOURCES.md` to extract documented SHA-256 hashes for `FirefallInstaller_beta1667.exe` and `FirefallLauncher_beta1725.exe`.
  2. Compute SHA-256 checksums of the actual binary files in `research/firefall/0.8/`.
  3. Parse `research/firefall/0.8/PE_AUDIT.md` to extract audited SHA-256 hashes.
  4. Assert all three values match identically:
     $$\text{SOURCES.md Hash} == \text{Actual File Hash} == \text{PE\_AUDIT.md Hash}$$

### Chain 2: Binary Acquisition to Extracted Assemblies (`R2 ↔ R3`)
- **Test ID**: `T3-INT-02` (`test_raw_binary_to_unpacked_payload_linkage`)
- **Execution Flow**:
  1. Inspect `FirefallLauncher_beta1725.exe` in `research/firefall/0.8/`.
  2. Inspect unpacked directory `research/firefall/0.8/extracted/launcher_1725/`.
  3. Verify that `Launcher.exe` and `DeploymentCommon.dll` exist in the extracted folder.
  4. Parse PE headers of extracted `Launcher.exe` and verify compilation timestamp is November 2013.

### Chain 3: SDB Blueprint Schema to MPU Addon Catalogue (`R3 ↔ R4`)
- **Test ID**: `T3-INT-03` (`test_sdb_blueprint_to_mpu_catalogue_compatibility`)
- **Execution Flow**:
  1. Load `research/firefall/0.8/extracted/dbitems_Blueprints.json`.
  2. Validate that each blueprint's `category` maps cleanly into one of MPU's recognized categories:
     `{"Frames", "Weapons", "Abilities", "Equipment", "Consumables", "Resources"}`.
  3. Validate that each blueprint has valid ingredient requirements compatible with MPU's recipe rendering logic.

### Chain 4: Authoritative UI Spec to Addon Implementation (`R1 ↔ R4`)
- **Test ID**: `T3-INT-04` (`test_ui_spec_to_xml_widget_geometry`)
- **Execution Flow**:
  1. Extract column width specifications from `research/CLASSIC_NANOPRINTER_UI_REFERENCE.md` (Left Column: ~19.64% / 377px; Right Column: ~20.2% / 388px).
  2. Inspect `client/Addons/MPU/MPU.xml`.
  3. Verify that frames `<TreeFrame>` and `<QueueFrame>` match the specified dimensional constraints and layout hierarchy.

---

## 6. Tier 4: Real-World Scenarios & Forensic Verification

| Test ID | Scenario Name | Description | Pass Criteria |
|---|---|---|---|
| **T4-RW-01** | Offline Archival Verification | Execute entire test suite in fully disconnected/offline environment (no external network requests). | All assertions pass using local files in `research/` and `client/`. Zero network timeout failures. |
| **T4-RW-02** | Extended Session MPU Simulation | Run MPU test harness across 60 polling cycles with aggressive category toggling and selection changes. | Memory remains flat: widget growth between poll 10 and 60 is $\le 64$, total live widgets $\le 1,350$. |
| **T4-RW-03** | Clean-Room Addon Installation | Deploy `client/Addons/MPU/` to clean target directory; verify file integrity, path structure, and XML schema. | Addon folder contains valid `MPU.lua` and `MPU.xml` without missing relative includes. |
| **T4-RW-04** | Forensic Anti-Tamper Audit | Inspect test runner and verification suite for hardcoded mock returns, fake assertions, or bypasses. | All assertions compute cryptographic hashes and inspect real file system entities directly. |

---

## 7. Quality Gate: TEST_READY.md Criteria

Before declaring the reconstruction milestone `TEST_READY`, the following criteria must be satisfied:
1. **100% Pass Rate**: All Tier 1, Tier 2, Tier 3, and Tier 4 automated tests must exit with code 0.
2. **Zero Failures or Skipped Core Tests**: No tests marked skipped due to missing deliverables.
3. **Artifact Completeness**:
   - `research/firefall/0.8/SOURCES.md` populated and verified.
   - `research/firefall/0.8/PE_AUDIT.md` populated and verified.
   - Raw executables verified against SHA-256 sums.
   - Extracted SDB / Blueprint JSON files present and structurally valid.
   - `client/Addons/MPU/` passes Lua harness test.
4. **Publication**: `c:\Users\user\Desktop\PIN\TEST_READY.md` written to repository root with full summary of test execution results.


## Round 26 — règles pour les longs runs (testdrive)
- `server_eval` s'exécute sur le fil du shard (TestDriveHub.Pump) : tout appel qui attend (WaitForExit, Sleep, E/S longues) gèle le tick du jeu et provoque des « Connection problems » / timeouts d'agent client. Pendant un run : aucun appel au hub ; lancer les processus en détaché (`cmd /c start`) sans attendre.
- Constat 24/10 : `exhaustive.all_machines` 20 erreurs client sur 63 avec appels concurrents → 267/267 sans erreur sans appel.
- Après une reconnexion, l'ancienne session reste jusqu'à son timeout : le hub sélectionne désormais la session « Playing » connectée en dernier.
