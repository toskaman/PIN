<h1 align="center">PIN — Pirate Intelligence Network</h1>

<p align="center">
  A community server for <b>Firefall 1.7</b> (client build <code>prod-1962</code>), with a one-click launcher for players.<br>
  Fork of <a href="https://github.com/themeldingwars/PIN">themeldingwars/PIN</a>, rebuilt from a movement sandbox into a playable game server.
</p>

<p align="center">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4">
  <img alt="Client prod-1962" src="https://img.shields.io/badge/client-prod--1962%20(1.7.0.0)-orange">
  <img alt="Status" src="https://img.shields.io/badge/status-release%20candidate-yellow">
  <img alt="Tests" src="https://img.shields.io/badge/tests-1779%20.NET%20%2B%20399%20pytest-brightgreen">
</p>

<p align="center"><img src="Docs/launcher.png" alt="PIN Launcher" width="760"></p>

| | |
|---|---|
| **What it is** | Firefall's servers (login, matrix, game world, web services) re-implemented in C#, plus a patch that points the original client at them |
| **State** | Release candidate. Played and tested on one machine with up to 6 clients. **Never yet opened to the Internet.** |
| **You need** | Windows 10/11 and your own Firefall `prod-1962` client (the last Steam build). No game files are in this repository. |

**Jump to:** [Play](#-play-on-a-pin-server) · [Host a server](#-host-a-server) · [What works](#-what-works) · [Not tested yet](#-not-tested-yet-and-known-limits) · [Changes vs upstream](#-changes-compared-to-themeldingwarspin) · [Documentation](#-documentation) · [Development](#-development)

---

## 🎮 Play on a PIN server

1. Download **`PIN-Client.zip`** from the [latest release](https://github.com/toskaman/PIN/releases) and unzip it anywhere.
2. Run **`PIN-Launcher.exe`**. Nothing to install (it uses .NET Framework 4.8, part of Windows).
3. Type the server address you were given. The launcher finds your Firefall folder (or click the folder icon).
4. Click **Install and play**. The first time, the launcher:
   - backs up every file it replaces into `<Firefall>\_PIN_Backup\`,
   - copies the client patch and the CraftPin / MPU addons,
   - changes 8 bytes of `FirefallClient.exe` ([what and why](client_patch/BINARY_PATCH.md)).
5. Create your account on the game's login screen.

**Back to the original game:** click **Restore original game**. Every file is put back and checked (SHA-256),
and the files added by the patch are removed. Details: [Tools/PinLauncher/README.md](Tools/PinLauncher/README.md).

> Logins travel over plain HTTP (a limit of the 2015 client). Do not reuse a password you use elsewhere.

<details>
<summary>Manual install, without the launcher</summary>

- Patched exe: attached to the [release](https://github.com/toskaman/PIN/releases) (fingerprints in [BINARY_PATCH.md](client_patch/BINARY_PATCH.md)).
- Patch files and script: [`client_patch/`](client_patch/README_INSTALLATION.md) — `Install-ClientPatch.ps1 -ServerHost <address>` (no automatic restore).
</details>

---

## 🖥️ Host a server

### Requirements

- Windows 10/11 (Linux/macOS builds exist for the servers but are not tested)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) to build, or the .NET 10 + ASP.NET Core 10 runtimes to run a package
- A Firefall `prod-1962` installation on the server machine: the server reads `system\db\clientdb.sd2`, `system\assetdb` and `system\maps`
- Python 3 only for the test tools (optional)

### Quick start (local, from source)

```powershell
git clone --recurse-submodules https://github.com/toskaman/PIN.git
cd PIN
dotnet build PIN.sln -c Release
```

1. Tell the GameServer where Firefall is: edit `UdpHosts\GameServer\bin\Release\net10.0\GameServer.dll.config`
   (`StaticDBPath`, `AssetDBPath`, `MapsPath`). The defaults point to `E:\SteamLibrary\steamapps\common\Firefall`.
2. Start the three servers: **`StartServers.bat`** (or run `WebHostManager`, `MatrixServer`, `GameServer` from your IDE).
3. Build the player launcher and play locally:
   ```powershell
   Tools\PinLauncher\Build-ClientPackage.ps1 -ServerHost 127.0.0.1
   dist\PIN-Client\PIN-Launcher.exe
   ```

The first start of a zone builds its collision cache (several minutes, then cached).

### Public server

Full guide: [Tools/release/RELEASE.md](Tools/release/RELEASE.md). In short:

```powershell
Tools\package-release.ps1 -Output C:\PIN-Server              # framework-dependent package, empty account storage
cd C:\PIN-Server
.\Initialize-Release.ps1 -FirefallDirectory 'D:\Games\Firefall' -WebBindAddress 0.0.0.0
.\Configure-PublicFirewall.ps1                              # elevated PowerShell
.\Start-Release.ps1 -CheckOnly; .\Start.cmd
```

Then forward these ports on your router and build the launcher with your public address
(`Build-ClientPackage.ps1 -ServerHost play.example.org`):

| Protocol | Port(s) | Service |
|---|---|---|
| TCP | 4400, 4401, 4402, 4403, 4406, 4408, 4410 | Operator, assets, client API, in-game API, store, replay, market |
| UDP | 25000 | Matrix (login handshake) |
| UDP | 25001 | Game server |

Keep 4404, 4405, 4407 (chat relay), 4409, 4411, 4499 (test hub) and 5201 (internal RPC) closed.
Before opening: set `Firefall:OperatorName`, `Firefall:OperatorContact` and `Firefall:HostingLocation` in
`WebHostManager/config/appsettings.json` (GDPR pages are served at `http://<host>:4402/legal/privacy` and `/legal/terms`),
and list your admin account UIDs in `AdminAccountUids`.

---

## ✅ What works

Verified with the real client, unless marked *unit* (automated tests only).

| Area | State | Evidence |
|---|---|---|
| Accounts, login, character creation and selection | ✅ | strict account mode, bans, kick, rate limits; login ticket bound to the client address |
| Movement, jetpack, gliders, vehicles | ✅ | server-side collision for all 281 map chunks, streamed around players |
| Combat, abilities, deployables, calldowns | ✅ | ability/deployable sweeps PASS; status effects, camera locks fixed |
| NPCs and AI | ✅ | factions, spawners, ambient camps; 23 of 77 spawn tables rebuilt (see limits) |
| Missions | ✅ mostly | 278 playable missions; **210 completed end to end** by the automated natural audit |
| Story dungeons | ✅ | 21 / 21 instances run live (786 automated cases, 0 real failure) |
| Items | ✅ | 60,125 / 60,125 items granted and checked |
| Inventory, garage, loadout, repair | ✅ | 700+ item inventories, drag and drop, power rating, repair shop |
| Vendors, Red Bean store, rewards | ✅ | purchases, daily login calendar, login streak, playtime reward |
| Crafting (MPU / nanoprinter) | ✅ | classic 2013-style interface restored as an addon |
| Persistence and reconnection | ✅ | restart and reconnect inside dungeons and missions |
| Several players | ✅ | 6 clients in 3 zones, simulated lag, 1-hour endurance — **on one machine** |
| Player launcher | ✅ | patch, byte-identical restore and Play tested on a real install (21 / 21 checks) |

Round-by-round details: [RELEASE_TODO.md](RELEASE_TODO.md) and [VALIDATION_REGISTRY.md](VALIDATION_REGISTRY.md) (French).

---

## ⚠️ Not tested yet and known limits

**Never tested**

- **Internet play**: router forwarding, firewall, a player connecting from another connection.
- **Several real PCs** at once: simultaneous fire and abilities between machines (all multi-client tests ran on one PC).
- **Load**: dozens of players, HTTP and UDP limits under pressure.
- **HTTPS**: a TLS proxy in front of the web services was never validated with the 2015 client.
- Using every item (`all_items_used`); only granting them was tested.
- **68 missions** not completed by the automated audit: story instances (covered by assisted runs), 4 tutorials
  needing manual clicks (399, 425, 867, 1025), and missions the game never offers or that are seasonal.
- Line-by-line dialogue check of 10 story instances (838, 862, 863, 497, 491, 506, 502, 1010, 507, 1045).
- Claiming reward package 143125 by clicking (the reward screen does not render its button).
- Servers on Linux / macOS (the package script builds them, nobody ran them).

**Known limits**

- Passwords are sent over plain HTTP, and `ServerData/accounts.json` holds password-equivalent keys: protect that folder.
- Not built for a large population yet: all characters live in one `characters.json` rewritten on save, purchases go through a
  file-based bridge (one at a time), and there is no automatic backup of `ServerData`.
- Missing game data (not in the client, not invented): 54 spawn tables, retail scripts of missions M01–M22, S.O.S., ARES,
  the Nian formula and event dates.
- `PIN-Launcher.exe` is not code-signed: Windows SmartScreen will warn on first run.

Open actions with priorities: [NEXT_ACTION_QUEUE.md](NEXT_ACTION_QUEUE.md).

---

## 🔀 Changes compared to themeldingwars/PIN

Base: upstream `master` at [`616779e`](https://github.com/themeldingwars/PIN/commit/616779ed) (7 September 2026).
Since then: **113 commits**, 2,440 files changed (+344,000 / −132,000 lines). Upstream had no automated test suite;
this fork has 249 test files.

| Upstream said | Now |
|---|---|
| "No combat, projectile or damage simulation" | Weapons, projectiles, damage, death and revive on the server |
| "No AI", "No Encounters" | NPC AI with factions, spawners, thumper encounters, world events, ARES jobs |
| "Most abilities are not fully working" | Aptitude system rebuilt: commands, effects, energy, cooldowns |
| "Most of the UI doesn't work properly" | 21 client UI files fixed through the patch (login, character select, garage, map, missions…) |
| Replace `FirefallClient.exe` by hand, keep your own backup | Launcher: in-place patch with automatic backup and one-click restore |

**Server**
- Missions: SDB-driven mission service, objectives, NPE chain, campaign, story instances with original dialogue, dungeon instancing.
- Economy: vendors and token machines, Red Bean store, rewards, loot tables, crafting (fabrication + classic MPU), tinkering, repair.
- World: ambient spawns and retail camps, spawn tables, server collision streaming (Bepu), zone transfers.
- Inventory: full inventory delivery for large inventories, equipped flags, resources stored as resources.
- Player life cycle: login, spawn, reconnect, persistence of missions and loadouts, multi-zone shards.
- Network: configurable public ports (NAT), session limits per address, ghost-session cleanup.

**Accounts, security, legal**
- Strict account mode, admin commands limited to listed account UIDs, bans, `kick`, rate limits, trusted proxies.
- GDPR: privacy policy and terms pages, account erasure script, 30-day log retention.

**Client** (all through the patch, nothing redistributed from Red 5)
- 8-byte patch of the client binary ([BINARY_PATCH.md](client_patch/BINARY_PATCH.md)).
- Interface fixes, Vulkan rendering through DXVK, the CraftPin and MPU addons.
- PIN Launcher: patch, restore, update detection, server switch, server status.

**Tools and tests**
- .NET test suite (1,779 tests) and Python tests (399 passed).
- TestDrive: drives a real client together with the server and records both sides in one timeline (development only).
- Release packaging, preflight checks (blocks a release with test tooling enabled), firewall helper.

**Runtime and dependencies**
- .NET 9 → .NET 10 (LTS).
- Submodules `Lib/AeroMessages` and `Lib/BepuPhysics2` carry small protocol and physics changes; they point to the forks
  [toskaman/AeroMessages](https://github.com/toskaman/AeroMessages) and [toskaman/bepuphysics2](https://github.com/toskaman/bepuphysics2)
  (branch `pin/release-2026-10-14`).

Full commit list: [compare with upstream](https://github.com/themeldingwars/PIN/compare/master...toskaman:PIN:release/2026-10-14).

---

## 📚 Documentation

| Read this | For |
|---|---|
| [Tools/release/RELEASE.md](Tools/release/RELEASE.md) | Running a public server: package, ports, security checklist, GDPR |
| [Tools/PinLauncher/README.md](Tools/PinLauncher/README.md) | The player launcher: build, test, design, command line |
| [client_patch/BINARY_PATCH.md](client_patch/BINARY_PATCH.md) | Patched exe: fingerprints, the 8 bytes, third-party files |
| [client_patch/README_INSTALLATION.md](client_patch/README_INSTALLATION.md) | Every patched client file and what it fixes |
| [Docs/README.md](Docs/README.md), [architecture](Docs/architecture.md), [protocol](Docs/protocol.md), [database](Docs/database.md), [gameplay](Docs/gameplay.md) | How the servers work |
| [Docs/TESTDRIVE.md](Docs/TESTDRIVE.md) | Automated tests with the real client |
| [RELEASE_TODO.md](RELEASE_TODO.md) · [VALIDATION_REGISTRY.md](VALIDATION_REGISTRY.md) · [NEXT_ACTION_QUEUE.md](NEXT_ACTION_QUEUE.md) | Work log, what was verified, what is left (French) |
| [MISSION_COMPATIBILITY_MATRIX.md](MISSION_COMPATIBILITY_MATRIX.md), [ABILITY_…](ABILITY_COMPATIBILITY_MATRIX.md), [BATTLEFRAME_…](BATTLEFRAME_COMPATIBILITY_MATRIX.md) | Per-mission, per-ability, per-frame status |

`PRODUCTION_CERTIFICATION.md` and `REVALIDATION_QUEUE.md` are September snapshots, superseded by the files above.

---

## 🛠️ Development

```powershell
dotnet build PIN.sln -c Release
dotnet test Tests\PIN.Tests\PIN.Tests.csproj
python -m pytest Tests -q --basetemp _scratch\pytest_tmp
Tools\release-preflight.ps1                                  # release blockers (accounts, admin, test hub)
```

Last full pass (24 December 2026): build OK, **1,779 / 1,779** .NET tests, **399** pytest passed (2 skipped), preflight without blockers.

> About 175 .NET tests and 2 pytest tests read recorded test runs under `research/`, which is not published
> (research data and captures stay out of git). On a fresh clone they fail with "file not found"; everything else runs.

<details>
<summary>Repository layout</summary>

```
UdpHosts/GameServer      game world (GSS protocol, shards, systems: combat, aptitude, missions, AI…)
UdpHosts/MatrixServer    login handshake and redirection to the game server
WebHosts/                operator, client API, in-game API, store, market, chat, replay…
Lib/                     shared code, protocol messages (AeroMessages), physics (BepuPhysics2), collision
client_patch/            files the launcher installs into the Firefall folder
client/                  addon sources (CraftPin, MPU)
Tools/PinLauncher        player launcher (WPF, .NET Framework 4.8)
Tools/release            public server package scripts
Tools/testdrive          real-client test orchestrator (development only)
Tests/                   .NET and Python tests
Docs/                    architecture and protocol documentation
```
</details>

| Service | HTTP | HTTPS |
|---|---|---|
| Operator | 4400 | 44300 |
| Web assets | 4401 | 44301 |
| Client API | 4402 | 44302 |
| In-game API | 4403 | 44303 |
| Store | 4406 | 44306 |
| Chat (local relay) | 4407 | 44307 |
| Replay | 4408 | 44308 |
| Market | 4410 | 44310 |
| Matrix / Game (UDP) | 25000 / 25001 | — |

TestDrive (the real-client test hub) is for development only: keep `EnableTestDrive=false` on a public server and never ship
`client_testdrive/` to players. Contribution rules for agents and people: [AGENTS.md](AGENTS.md).

---

## Credits and legal

- Upstream PIN by [The Melding Wars](https://github.com/themeldingwars) and its contributors (Xsear, eXpl0it3r, Amy Zala,
  Leon Scharfenort, Szymon Kaminski, Sleepwalker and others). This fork: MSDOS10.
- Third party: [BepuPhysics2](https://github.com/bepu/bepuphysics2), [DXVK](https://github.com/doitsujin/dxvk) (zlib),
  fonts Unbounded and Geist (SIL Open Font License 1.1).
- Firefall is © Red 5 Studios. This project is not affiliated with Red 5 Studios. It contains no game assets: you need your own client.
- No licence file is included, as in the upstream repository.
