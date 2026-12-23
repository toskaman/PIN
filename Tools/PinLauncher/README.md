# PIN-Launcher — client launcher for players

One `PIN-Launcher.exe` (WPF on .NET Framework 4.8, which ships with Windows 10/11: nothing to install) that:

- **patches** a player's Firefall prod-1962 install: backs up every file it will replace into
  `<Firefall>\_PIN_Backup\` (manifest `manifest.tsv` + `originals\` + `addons\`), copies the client patch,
  installs the CraftPin/MPU addons into `Documents\Firefall\Addons`, and byte-patches `FirefallClient.exe`
  in place (8 bytes, SHA-256 checked before and after — Red 5's exe is never redistributed);
- **restores** the original game: originals copied back and SHA-256 verified, files/addons added by the patch
  deleted, exe reverse-patched to its original SHA-256;
- **launches** the game against the chosen server (the two `firefall.ini` are re-rendered when the address
  changes), after a TCP check of the Operator port 4400.

States shown: original, installed, update available (newer patch embedded), damaged (e.g. Steam "verify
integrity" restored files → one click repairs), patched by the old `Install-ClientPatch.ps1` (taken over on
install; those files' originals are unknown and are left in place on restore), unknown exe (refused, nothing
modified).

## Build the player package

```powershell
Tools\PinLauncher\Build-ClientPackage.ps1 -ServerHost play.example.org -ServerName "PIN"
```

Output: `dist\PIN-Client\PIN-Launcher.exe` + `README.txt` + font licences, and `dist\PIN-Client.zip` (SHA-256 printed).
The payload is taken from `client_patch\` at build time: rebuild after every client patch change. A
`PinLauncher.ini` next to the exe (`ServerName=`, `ServerTagline=`, `ServerLede=`, `DefaultServer=`) overrides the
compiled defaults.

## Test

```powershell
Tools\PinLauncher\Test-Launcher.ps1 -OriginalExe <original prod-1962 FirefallClient.exe>
```

21 checks on a throw-away folder (install, idempotence, host change, byte-identical restore, Steam-verify
repair, update detection, legacy exe, unknown exe). `Tests\ReleaseScripts\test_pin_launcher.py` runs the static
guards and, with `PIN_ORIGINAL_CLIENT_EXE` set, this cycle.

Headless mode (support/tests): `PIN-Launcher.exe --status|--install|--restore|--set-host --game=DIR
[--host=ADDR] [--addons=DIR] [--out=FILE]`; `--screenshot=FILE.png [--view=main|busy|dialog|log|toast]` renders
the window off-screen.
Log: `%LOCALAPPDATA%\PIN Launcher\launcher.log`.

## Design

Night sky of New Eden (indigo `#0F0B1E`), the Melding storm (violet `#9B5CFF`, rift magenta `#FF4FA3`), crystite
cyan `#5EF0E0` for healthy states and flare amber `#FFB547` for the single primary action. The server name is
set in Unbounded Black and filled with the drifting Melding; the rest of the interface uses Geist. Ambient
motion is limited to the storm drift and an occasional meteor, and stops when Windows animations are off.
Fonts: SIL Open Font License 1.1 (`Fonts/OFL-*.txt`).
