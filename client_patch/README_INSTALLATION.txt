# FIREFALL CLIENT PATCH (prod-1962) — PIN SERVER

This folder contains the PIN patch for a Firefall prod-1962 installation that is already on the PC. **It does not contain the base game or its data**: you need a compatible Firefall client folder before installing the patch. The patch then configures the client to reach a local or remote **PIN (Pirate Intelligence Network)** server.

> **Recommended for players: the PIN Launcher** (`PIN-Client.zip` on the [releases page](https://github.com/toskaman/PIN/releases)). It installs the same files with a verified backup and restores the original game in one click. The options below are the manual way.

---

## 🚀 QUICK INSTALL

### Option 1: automatic install
1. Unzip the patch and check that a compatible prod-1962 Firefall installation is on the PC.
2. Double-click `Install-ClientPatch.bat` (or right-click `Install-ClientPatch.ps1` -> *Run with PowerShell*).
3. The script:
   - finds your Firefall folder (`E:\SteamLibrary\...`, `D:\...`, `C:\...`),
   - backs up your original files into `_backups\`,
   - copies all patched game files,
   - installs the required addons (`CraftPin` and `MPU`) into `Documents\Firefall\Addons\`,
   - cleans the corrupted icon cache.
4. Start your PIN servers (`ServerManager.bat` or `ServerManager.ps1` in the PIN project).
5. Start the game with `LaunchClient.bat` in the root of your Firefall folder.

---

### Option 2: manual install (copy and paste)
If you prefer not to run a script:
1. Open the `Firefall_Game_Files/` folder.
2. Copy all of its content into the root of your Steam Firefall installation (e.g. `E:\SteamLibrary\steamapps\common\Firefall`) and accept replacing existing files.
3. Copy the content of `Addons/` (`CraftPin` and `MPU`) into
   `%USERPROFILE%\Documents\Firefall\Addons\` (create the folder if it does not exist).
4. Patch `system\bin\FirefallClient.exe` (see below), then start the game with `LaunchClient.bat`.

---

## 📦 FILES IN THE PATCH

### 1. Game root (`Firefall/`)
| File | Purpose |
|---|---|
| `firefall.ini` | Points `OperatorHost`, `AssetStreamPath` and `VTRemotePath` to the PIN services on `localhost`; a remote install rewrites these three addresses. |
| `dxvk.conf` | DXVK settings for stable DirectX 9 -> Vulkan rendering on Windows 10/11. |
| `steam_appid.txt` | Sets the Steam AppID 227700 to avoid Steam start-up errors. |
| `LaunchClient.bat` | Quick batch launcher: runs `FirefallClient.exe --host 127.0.0.1` and cleans the icon cache first. |
| `LaunchClient.ps1` | PowerShell launcher that accepts custom arguments and the server address. |

### 2. Executables and runtimes (`system\bin\`)
| File | Purpose |
|---|---|
| `FirefallClient.exe` | **Patched client binary (40 MB)**, not stored in git: get it from the [release](https://github.com/toskaman/PIN/releases), or patch your own with `Patch-FirefallClientBinary.ps1` or the launcher. It contains the 5 required patches (8 bytes): SteamAPI initialisation bypass, RedHanded anti-cheat bypass, Matrix redirection unlock and Operator endpoint string. Details: [BINARY_PATCH.md](BINARY_PATCH.md). |
| `FirefallClient.exe.manifest` | Windows 10/11 manifest: OS compatibility, DPI awareness (PerMonitorV2) and long paths. |
| `autoexec.con` | Engine settings: video resolution, fixed mouse sensitivity (`aim.sensitivity_pow 10.0`), 16x anisotropic filtering, no FPS cap when the window is out of focus. |
| `d3d9.dll` | **Custom DirectX 9 proxy**: switches between native DirectX 9 and Vulkan (DXVK) and applies a CPU affinity mask (performance cores) on hybrid Intel/AMD processors. |
| `d3d9_dxvk.dll` | 32-bit DXVK library (Vulkan) for smooth rendering without D3D9 crashes. |
| `dxvk.conf` | Copy of the DXVK settings, read by the binary from `system\bin\`. |
| `firefall.ini` | Local copy of the client configuration. |
| `renderer_backend.txt` | Active renderer (`vulkan` or `native`). |
| `Patch-FirefallClientBinary.ps1` | Standalone script that patches the original Steam binary byte by byte. |

### 3. Interface fixes, Lua/XML (`system\gui\`)
Every interface fix needed to play on a PIN server:
| File | Fix |
|---|---|
| `components\LoginUI\AccountLogin\AccountLogin.lua` | PIN login flow and pre-filled credentials. |
| `components\LoginUI\ZoneSelection\ZoneSelection.lua` | Character selection: plate placement and centring, created characters shown correctly, slot creation fixed, direct auto-enter hack removed. |
| `components\MainUI\Backend\UnlocksManager\UnlocksManager.lua` | Head accessories and beards catalogued correctly (`head_accessory`). |
| `components\MainUI\Encounters\EncounterManager.lua` | Dynamic map markers and ping events. |
| `components\MainUI\HUD\InfoPane\InfoPane.lua` | Reliable refresh and rendering of the HUD information pane. |
| `components\MainUI\HUD\MissionManager\MissionManager.lua` | SIN trail (`ShowSINTrail`) and objective progress kept in sync. |
| `components\MainUI\HUD\Radio\Radio.xml` | Radio HUD component (PIN fix). |
| `components\MainUI\Panels\Dashboard\Activities\Activities.lua` | Activity trackers on the player dashboard. |
| `components\MainUI\Panels\EndOfMatch\EOMStats.lua` | End-of-match statistics computed and shown. |
| `components\MainUI\Panels\Garage\Garage.lua` | Garage terminal: terminal id recognised, Repair button enabled. |
| `components\MainUI\Panels\Garage\PaperdollSlotting.lua` + `.xml` | Character Overview: slots refreshed on open; 3D preview and Power Rating shown from the first opening, even with a large inventory. |
| `components\MainUI\Panels\Garage\RepairShop.lua` | Item grouping and cost for equipment repairs. |
| `components\MainUI\Panels\GroupLoot\GroupLoot.lua` | Group loot icon sizing fixed. |
| `components\MainUI\Panels\Options\OptionSection.lua` | Robust initialisation of default option values. |
| `components\MainUI\Panels\Options\Tabs\Gameplay.lua` | Gameplay and sensitivity settings. |
| `components\MainUI\Panels\Options\Tabs\Video.lua` | Renderer selector (DirectX 9 / Vulkan) inside the game's Graphics options. |
| `components\MainUI\Panels\RewardScreen\RewardScreen.lua` | Reward header geometry and default title fixed. |
| `components\MainUI\Panels\RewardScreen\RewardScreen.xml` | Header height fixed (`header-height:0;`) so the reward window is not shifted. |
| `components\MainUI\Panels\WorldMap\MapMarker_Handler.lua` | Ping pulse animations on the world map. |
| `components\MainUI\Sinvironment\Hub\Sinvironment.lua` | Crafting terminal wired directly to the MPU interface. |

### 4. Required addons (`Documents\Firefall\Addons\`)
| Addon | Description |
|---|---|
| `CraftPin/` | Helper addon for PIN recipes and crafting. |
| `MPU/` | **Molecular Printing Unit (Nanoprinter)**: full restoration of the classic 2013-2014 Firefall crafting and refining interface, opened from the in-game terminals. |

---

## 🌐 CONNECTING TO A REMOTE SERVER (LAN OR INTERNET)

By default the patch connects to a local server (`127.0.0.1`).

**Recommended**: give the server address at install time; it is written into both `firefall.ini` files and the launch scripts:
```powershell
.\Install-ClientPatch.ps1 -ServerHost "server.address"
```

Manual way, to join a server hosted on another machine:
1. Open `firefall.ini` (in the root and in `system\bin\`) and replace `localhost` with your server's address:
   ```ini
   [Config]
   OperatorHost = "http://YOUR_SERVER_ADDRESS:4400"

   [FilePaths]
   AssetStreamPath = "http://YOUR_SERVER_ADDRESS:4401/AssetStream/%ENVMNEMONIC%-%BUILDNUM%/"
   VTRemotePath = "http://YOUR_SERVER_ADDRESS:4401/vtex/%ENVMNEMONIC%-%BUILDNUM%/static.vtex"

   [AutoLogin]
   DevMatrixAddress = "YOUR_SERVER_ADDRESS:25000"

   [Development]
   MatrixOverride = "YOUR_SERVER_ADDRESS:25000"
   ```
2. Start the client with the server address:
   - from a console or batch file: `LaunchClient.bat YOUR_SERVER_ADDRESS`
   - from PowerShell: `.\LaunchClient.ps1 -HostAddress "YOUR_SERVER_ADDRESS"`

---

## 🛠️ TROUBLESHOOTING

- **The login screen says the server is unavailable**:
  check that your PIN servers (`WebHostManager`, `MatrixServer`, `GameServer`) are running before starting the client.
- **The game crashes while loading item icons**:
  the launchers clean the corrupted cache automatically. If needed, delete `%LOCALAPPDATA%\Red 5 Studios\Firefall\cache\web-icons` by hand.
- **I want native DirectX 9 instead of Vulkan**:
  write `native` instead of `vulkan` in `system\bin\renderer_backend.txt`, or change the option in the game's Graphics menu.
