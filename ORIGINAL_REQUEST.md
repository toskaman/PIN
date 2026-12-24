# Original User Request

## 2026-09-20T21:11:48Z

# Teamwork Project Prompt — Final

> Status: Launched
> Goal: Craft prompt → get user approval → delegate to teamwork_preview
> Requested team: Full multi-agent research & reverse-engineering team

Search for, download and extract the full installation or the asset packages of Firefall v0.8 (transition builds ~1580 / 1725 to 1750, late 2013 - early 2014), using the fingerprints and hashes from an earlier ChatGPT investigation. Extract the clientdb.sd2 static database and the native Lua/XML interface scripts of the Nanoprinter / MPU, to rebuild the authentic 0.8 interface and catalogue.

Working directory: `<repo root>`
Integrity mode: development

Starting research references:
- Earlier ChatGPT investigation (shared conversation; link not published).
- Key fingerprints identified:
  * Red 5 installers signed in 2013 (~17,830,040 - 17,830,424 bytes): SHA-1 `ce5a2c54fdb091ecd8d1ea13a87031c89d168780`, `d977638620a1a0bcf5be03eeccd1de6c167c6871`, SHA-256 `4aa91add9728464ea88ebc2b8f1163669ace7e1954d2d18389201c1f6f82da96` (Uptodown listing, July 2013).
  * Client executables identified on herdProtect: 0.7.1694 (`db26834647d3bccc3926fb1a706919fe02ff6c71`), 0.7.1724 (`ea3fce69a14a61188bc6dd45457d5c856e335700`), 0.7.1725 (`b0f766adee51f575089268119ba2cfb401eef5ee`).
  * Vietnamese mirror `download.com.vn/firefall-beta-55921` (16/10/2013, 12.7 MB installer).
  * Target build from the Davelantor video: `firefall public beta (beta) 1580r58507 - firefall pre-release beta` (banner `Work In Progress. All nanoprints available for testing.`).
- Local reference document: `research/CLASSIC_NANOPRINTER_UI_REFERENCE.md`.

## Requirements

### R1. Exhaustive tracing and location of the 0.8 sources
Actively explore every archive lead and historical mirror to obtain an installer, binary or archive of the 0.8 branch (builds 1580 / 1725–1750):
- Scrape and probe the identified mirrors (Uptodown, download.com.vn, GameFront, GamersHell, Softonic, AusGamers).
- Query the Wayback Machine snapshots of Red 5's historical CDNs (`dl.firefall.com`, `dl.firefallthegame.com`, `dl-production.firefallthegame.com`, `assets.firefallthegame.com`).
- Search historical torrent indexes (Wayback copies of ThePirateBay, Kickass, Rutracker, NNM-Club) and Chinese/Russian search engines (Baidu, Yandex) for late 2013 / early 2014 dumps or repacks.

### R2. Download and integrity validation
Download the archives or installers found. Check that they are authentic by inspecting the PE metadata (build version, compile timestamp, Red 5 certificate signatures) and comparing checksums. Store the raw artefacts in `research/firefall/0.8/`.

### R3. Extraction of the clientdb.sd2 static database
Unpack the installation or patch archives found. Extract `system/db/clientdb.sd2` from the 0.8 build and pull out the complete crafting tables:
- `dbitems::Blueprints`, `dbitems::Blueprint_Items`, `dbitems::Blueprint_Resources`.
- `dbfabrication::Recipe`, `dbfabrication::Ingredient`.
- The localized strings of `dblocalization::LocalizedText`, to resolve every 0.8 name, description and equipment requirement.

### R4. Extraction and reconstruction of the Nanoprinter interface
Extract the native 0.8-era UI tree from the client assets (or patch manifests):
- Folders `system/gui/`, `components/MainUI/Sinvironment/Hub/`, components `MPU`, `FabTest` or `Nanoprinter`.
- Extract the original Lua scripts, the XML widget/blueprint definitions and their textures.
- Put the exact interface data and specifications into `research/CLASSIC_NANOPRINTER_UI_REFERENCE.md` and into the client component `Documents\Firefall\Addons\MPU\` / `client/Addons/PIN_Nanoprinter/`.

## Acceptance Criteria

### Tracing and provenance
- [ ] A complete map of the URLs, mirrors, magnets/torrents and verified hashes for the 0.7.1725 to 0.8.1750 range is recorded in `research/firefall/0.8/SOURCES.md`.
- [ ] Every downloaded file is audited, with its PE timestamp and SHA-256 hash documented.

### Unpacking and data
- [ ] Extracted files are organised under `research/firefall/0.8/extracted/`.
- [ ] The 0.8 `clientdb.sd2` database (or its extracted content) can be inspected and the real 0.8 blueprints are identified.
- [ ] The native Lua / XML scripts of the Nanoprinter (MPU) interface are extracted and documented.
- [ ] `research/CLASSIC_NANOPRINTER_UI_REFERENCE.md` is updated with the exact findings (authentic layouts, variables, textures and scripts).
