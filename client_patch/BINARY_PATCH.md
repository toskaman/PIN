# Patched `FirefallClient.exe`

The stock Firefall client refuses to talk to anything but Red 5's servers. PIN needs 8 bytes of
`system\bin\FirefallClient.exe` changed. There are three ways to get there; all give the same file.

| Way | What it does | Reversible |
|---|---|---|
| **PIN Launcher** (recommended) | Patches your own exe in place, after checking its SHA-256 | Yes, one click ("Restore original game") |
| `client_patch/Firefall_Game_Files/system/bin/Patch-FirefallClientBinary.ps1` | Same 8 bytes from PowerShell, keeps `FirefallClient.exe.original` | Yes, put the `.original` back |
| Download the patched exe from the [GitHub release](https://github.com/toskaman/PIN/releases) | Replace `system\bin\FirefallClient.exe` by hand | Only if you kept a copy of yours |

The patched exe is **not** stored in git (it is a modified Red 5 binary, 40 MB); it is attached to the release.

## Fingerprints

| | Size | SHA-256 |
|---|---|---|
| Original (Steam build prod-1962, FileVersion 1.7.0.0, InternalName `Fury`) | 40,197,848 bytes | `B04C7CB98868FD0DD09FBB1BFE10C879F88748CB89142A977B33AEBBE3DCD10A` |
| Patched | 40,197,848 bytes | `9EB5EAE9A2ED14D16B8C92D5BCD65C716CBF021C5F9635DBBD8FCB1FFC2627E9` |

Check yours in PowerShell:

```powershell
Get-FileHash "<Firefall>\system\bin\FirefallClient.exe" -Algorithm SHA256
```

Any other hash means a different client build: the launcher and the script refuse to touch it.

## The 8 bytes

| File offset | Original | Patched | Why |
|---|---|---|---|
| `0x002BB8D5` | `60` | `70` | Skip the SteamAPI initialisation check |
| `0x002BB8D6` | `40` | `41` | (same check, second byte) |
| `0x002EAD58` | `74` | `90` | RedHanded anti-cheat check 1 (conditional jump → `NOP`) |
| `0x002EAD59` | `13` | `90` | (same check, second byte) |
| `0x002FB508` | `32` | `B0` | RedHanded anti-cheat check 2 (forced success: `MOV AL, 1`) |
| `0x002FB509` | `C0` | `01` | (same check, second byte) |
| `0x0030682D` | `74` | `EB` | Accept a Matrix server other than Red 5's (`JZ` → `JMP`) |
| `0x0188072E` | `33` | `53` | Operator endpoint string |

Nothing else in the binary changes. The same table lives in `Tools/PinLauncher/PatchEngine.cs` (`ExePatcher`),
and `Tests/ReleaseScripts/test_pin_launcher.py` checks that the launcher and the script agree.

## Other client files

| File (in `system\bin\`) | Origin | Purpose |
|---|---|---|
| `d3d9.dll` | PIN (small proxy, source not in this repository) | Loads DXVK (Vulkan) or native Direct3D 9 according to `renderer_backend.txt` |
| `d3d9_dxvk.dll` | [DXVK](https://github.com/doitsujin/dxvk) v2.7.1, zlib licence | Direct3D 9 over Vulkan, fixes stutter/crashes on modern GPUs |
| `dxvk.conf`, `renderer_backend.txt` | PIN | DXVK settings; `vulkan` or `native` |
| `firefall.ini` | PIN | Points the client to the server (`localhost` by default; the launcher rewrites it) |
| `autoexec.con`, `FirefallClient.exe.manifest` | PIN | Window/mouse defaults; Windows 10/11 DPI and long paths |

The interface fixes (`system\gui\...`) are listed in [README_INSTALLATION.md](README_INSTALLATION.md).

Firefall and `FirefallClient.exe` are © Red 5 Studios. Use the patch only with a client you obtained legitimately.
