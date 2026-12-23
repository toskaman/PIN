# Portable server installation

This package contains three independent published server applications. It does not contain
the Firefall client, player data, development tools or desktop manager.

1. Install current servicing releases of the .NET 10 (LTS) and ASP.NET Core 10 runtimes for your platform.
2. Extract into a writable new directory outside the source checkout. Keep backups of
   `ServerData` and configuration when upgrading; never replace existing account storage.
3. Use a legally obtained compatible prod-1962 Firefall installation. Configure paths:
   `./Initialize-Release.ps1 -FirefallDirectory 'C:/Games/Firefall'` (PowerShell 7 on Unix).
   Before changing asset paths or listener addresses, the initializer creates a delta ZIP of
   `GameServer/GameServer.dll.config`, `WebHostManager/config/appsettings.json`, and
   `release-manifest.json` when that manifest exists. After configuration succeeds, the manifest records
   `Initialized`, `InitializedAtUtc`, and `WebBindAddress`.
   On Windows it defaults to `%LOCALAPPDATA%/PIN/FirefallReleaseBackups`; elsewhere it uses the package's
   `backups` directory. Pass `-BackupDirectory <path>` to choose another location. The 90-day archive cleanup
   is limited to that backup directory. Player `ServerData` is not included or changed by initialization.
4. Run `./Start-Release.ps1 -CheckOnly`, then `./Start-Release.ps1`, or `Start.cmd` on Windows.
   Individual foreground services: `-Component WebHostManager`, `MatrixServer`, `GameServer`.

Launchers resolve their own directory, set `PIN_ROOT` for all services and run each service
from its application directory so custom static data and configuration can be found.
Fresh storage contains zero accounts and characters, strict authentication and disabled
automatic claiming. Create accounts through the existing client account flow. Migrate old
character ownership explicitly; do not enable automatic ownership claiming for public use.

Web listeners default to loopback. Before remote deployment configure a TLS terminating
proxy or protected network compatible with the legacy client and review listener bindings,
UDP ports 25000/25001 and gRPC connectivity. Plain HTTP account creation carries passwords.
Admin commands are restricted and the local command bridge is disabled.

## Public deployment checklist (2026-10-03)

- Reverse proxy: forward `Host` unchanged (request signatures cover it) and set `X-Forwarded-For`. Loopback
  proxies are trusted automatically; list any other proxy address in `Firefall:TrustedProxies`
  (`WebHostManager/config/appsettings.json`). Login tickets are bound to the client address seen here and
  the UDP Login is refused if it differs, so the forwarded address must be correct.
- Never forward `/chat/send` or `/chat/messages` (port 4407): the relay only answers loopback callers.
- Rate limits: `Firefall:RateLimit:RequestsPerMinute` (default 600 per address) and
  `AccountCreationsPerHour` (default 5 per address). Loopback and asset streaming are exempt.
- Swagger and 404 body logging are off unless `Firefall:EnableSwagger` / `Firefall:LogNotFoundBodies` are set.
- Admins: in strict account mode only `AdminAccountUids` (GameServer config) grants admin commands. Copy the
  `Uid` value of the admin's account from `ServerData/accounts.json`. `AdminCharacterNames` only applies in
  open (development) mode.
- Moderation: set `"Banned": true` on an account in `ServerData/accounts.json` (applies to the next web request
  and the next UDP Login), then use the admin command `kick <character name>` to disconnect it immediately.
- UDP limits (GameServer config): `MaxClients`, `MaxSessionsPerAddress`, `MaxPendingSessions`,
  `PendingSessionTimeoutSeconds`. A session is bound to the address and port that opened it; a client whose
  NAT changes its port must reconnect.
- Players use the client launcher: build it with `Tools/PinLauncher/Build-ClientPackage.ps1 -ServerHost <public address>`
  and distribute `dist/PIN-Client.zip` (`PIN-Launcher.exe`: patch with backup, one-click restore of the original game,
  Play button). `Install-ClientPatch.ps1 -ServerHost <public address>` remains as the manual fallback (no restore).
- Seq (docker/compose.yaml) listens on loopback only and needs `SEQ_FIRSTRUN_ADMINPASSWORD`.
- TestDrive (the development test hub that drives a test client in tandem with the server) stays off:
  `EnableTestDrive=false` in `GameServer/GameServer.dll.config`. The launchers ignore `PIN_TESTDRIVE_*` variables, and
  the package check blocks startup if the hub is enabled or if the in-client test agent (`lib_PINTestDrive.lua`,
  `PINTestDrive*`) is found in the package. Never distribute the source tree's `client_testdrive/` folder to players.

The package check is a startup prerequisite, not a certification of gameplay completeness.
No launcher starts `FirefallClient.exe`. Real-client parity, reconnect and load testing remain
separate release gates. Keep prior binaries/configuration and tested storage backups for rollback.

## Direct-IP test deployment

The portable package binds its web services to `127.0.0.1` by default. To prepare a direct-IP test host,
initialize it with the Firefall asset path and an explicit public web binding:

```powershell
.\Initialize-Release.ps1 -FirefallDirectory 'E:\Games\Firefall' -WebBindAddress 0.0.0.0
```

This updates the web listener addresses and backs up the server config, web config, and release manifest before writing.
Only the documented public web ports bind to `0.0.0.0`; chat relay, catch-all/test tooling, and unserved web ports stay on
`127.0.0.1`. Then run
`Configure-PublicFirewall.ps1` from an elevated PowerShell window in the package folder. It targets the package
executables actually started by `Start-Release.ps1`.

Forward these ports from the router to the server computer:

| Protocol | Ports | Purpose |
|---|---|---|
| TCP | 4400, 4401, 4402, 4403, 4406, 4408, 4410 | Account, assets, client, operator, store, replay and market services |
| UDP | 25000 | Matrix login/session handshake |
| UDP | 25001 | Game server |

Keep TCP 4407 (local chat relay), 4499 (catch-all/test tooling), 5201 (internal RPC), 4404–4405, 4409 and 4411
closed. The legacy client uses HTTP for account and asset services, so direct public HTTP exposes credentials in
transit. Use test-only credentials and a trusted test network, or validate a compatible TLS/protected-network
configuration before inviting testers. Confirm access from a separate internet connection after router setup.

## Legal pages (RGPD)
`legal/PRIVACY.md` and `legal/TERMS.md` are served publicly at `http://<host>:4402/legal/privacy` and `/legal/terms`.
Set `Firefall:OperatorName`, `Firefall:OperatorContact` (a contact e-mail is required by the GDPR) and
`Firefall:HostingLocation` in `WebHostManager/config/appsettings.json` before opening the server. Account erasure:
`Remove-Account.ps1 -Email <address>` with the servers stopped. Server logs are kept 30 days.

## Public ports (NAT / port forwarding)
If clients must reach Matrix or the GameServer on ports different from the bound ones (25000/25001), create
`ServerData/public_ports.json` with `{ "Matrix": <port>, "GameServer": <port> }` (or set `PIN_PUBLIC_MATRIX_PORT` /
`PIN_PUBLIC_GAMESERVER_PORT`). The login oracle and the Matrix handshake advertise these ports; no restart is needed.
