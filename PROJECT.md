# Project: Firefall v0.8 Reconstruction

## Architecture
- Multi-version Firefall research & reconstruction workspace (`toskaman/PIN`).
- Adherence to `.agents/skills/firefall-reconstruction/SKILL.md` (Evidence-First, Multi-Version Awareness, Dual-Log Correlation, Persistent Project Memory in `research/`).
- Pipeline: Source Mapping (R1) → Acquisition & PE Auditing (R2) → Static DB clientdb.sd2 Extraction (R3) → UI MPU Reconstitution (R4) → E2E Verification & Forensic Audit.

## Feature Inventory
| # | Feature | Description | Milestone | Source |
|---|---------|-------------|-----------|--------|
| 1 | Archival CDN & Mirror Cartography | Mapping of dl.firefall.com, dl-production, download.com.vn, Uptodown, herdProtect hashes, and Archive.org torrents | M1 | Survey (Explorer 1 & 2) |
| 2 | Sources Specification | Complete SOURCES.md documentation in research/firefall/0.8/ with PE stamps, hashes, and URLs | M1 | Survey (Explorer 1 & 2) |
| 3 | Package Acquisition | Retrieval and storage of beta-1667 installer, beta-1725 launcher, and 2013-2015 addons archive | M2 | Survey (Explorer 1 & 2) |
| 4 | PE & Cryptographic Auditing | Binary audit (compilation timestamps, code signing certs, SHA-256) recorded in research/firefall/0.8/ | M2 | Survey (Explorer 1 & 2) |
| 5 | Archive Unpacking | Extraction of packages into research/firefall/0.8/extracted/ | M3 | Survey (Explorer 1) |
| 6 | Static Database (clientdb.sd2) Extraction | Extraction and schema inspection of clientdb.sd2 / patch tables (dbitems::Blueprints, dbfabrication::Recipe, LocalizedText) | M3 | Survey (Explorer 1 & 3) |
| 7 | Native UI Asset Extraction | Extraction of Lua scripts, XML widget definitions, and textures from acquired assets | M4 | Survey (Explorer 1, 2, 3) |
| 8 | Nanoprinter MPU Reconstitution | Updating research/CLASSIC_NANOPRINTER_UI_REFERENCE.md and client/Addons/MPU with verified 0.8 specs | M4 | Survey (Explorer 2 & 3) |
| 9 | E2E Testing Suite | Verification tests for SOURCES.md, PE hashes, SDB extraction, and MPU addon syntax/execution | M5 | E2E Testing Track |

## Milestones
| # | Name | Scope | Dependencies | Status |
|---|------|-------|-------------|--------|
| M1 | Sources Mapping & Provenance | Generate research/firefall/0.8/SOURCES.md with complete mirror, CDN, torrent, and hash mapping | Survey complete | IN_PROGRESS |
| M2 | Package Acquisition & PE Integrity | Transfer raw artifacts to research/firefall/0.8/ and audit PE headers, timestamps, signatures, SHA-256 | M1 | PLANNED |
| M3 | Extraction & Static DB Analysis | Unpack archives to research/firefall/0.8/extracted/, inspect clientdb.sd2, extract Blueprints/Recipes | M2 | PLANNED |
| M4 | Native UI & Nanoprinter Reconstitution | Reconcile Lua/XML/textures, update CLASSIC_NANOPRINTER_UI_REFERENCE.md and client/Addons/MPU | M3 | PLANNED |
| M5 | E2E Validation & Forensic Audit | Run test suite, Reviewers, Challengers, and Forensic Auditor | M4 | PLANNED |

## Interface Contracts
### Raw Artifacts ↔ Extraction
- Input: `research/firefall/0.8/*.exe`, `*.zip`, `*.7z`
- Output: `research/firefall/0.8/extracted/<package_name>/`
- Validation: SHA-256 checksum verification before and after extraction.

### SDB Extraction ↔ Reconstitution
- Input: `clientdb.sd2` or unpacked SDB tables
- Output: `research/firefall/0.8/extracted/dbitems_Blueprints.json`, `dbfabrication_Recipe.json`
- Schema: compatible with FauFau SDB reader and PIN SQLite/C# models.

### UI Reference ↔ Client Addon
- Reference: `research/CLASSIC_NANOPRINTER_UI_REFERENCE.md`
- Target: `client/Addons/MPU/MPU.lua` & `MPU.xml`
- Synchronized to: `c:\Users\user\Documents\Firefall\Addons\MPU\`
- Verification: clean execution in `Tests/ClientPanel/run_mpu_harness.py`.

## Code Layout
- `research/firefall/0.8/`: Raw artifacts, `SOURCES.md`, `PE_AUDIT.md`.
- `research/firefall/0.8/extracted/`: Unpacked binaries, SDB files, assets, Lua/XML scripts.
- `research/CLASSIC_NANOPRINTER_UI_REFERENCE.md`: Authoritative specification document.
- `client/Addons/MPU/`: Native Firefall client addon.
- `Tests/PIN.Tests/`: Unit tests and extraction validation.
