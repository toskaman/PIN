# TestDrive — driving the real client in tandem with the server

TestDrive lets a test script drive the real `FirefallClient.exe` and the PIN GameServer at the same time, and check
that both sides agree: what the client shows, what the server holds, and in which order things happened on each
side. It is a **development and test tool**. It is off by default, binds to loopback, needs a token, and the release
preflight refuses to ship it (see [Safety](#safety)).

```
 orchestrator (python -m Tools.testdrive)
        │  HTTP + token, loopback
        ▼
 GameServer ── TestDrive hub ──────────── unified timeline (one sequence for both sides)
   │  shard thread: snapshots, admin fixtures     ▲  server: EventBus events, player status
   │  wire tap: every c2s / s2c message ──────────┤  wire:   c2s:<Typecode>.<Method>, s2c:<Message>
   │                                              │  client: event:ON_*, result:<op>, log
   │  "eval pintd_wake" console ring              │
   ▼                                              │
 FirefallClient.exe ── PINTestDrive Lua agent ────┘  long-polls /agent/sync, runs commands against
                       (MainUI and LoginUI)          Player/Game/System/... and forwards ON_* events
```

| Part | Where |
|---|---|
| Hub (HTTP API, timeline, command queue, snapshots, wire tap) | `UdpHosts/GameServer/Systems/TestDrive/` |
| In-client agent | `client_testdrive/system/gui/lib/lib_PINTestDrive.lua` + generated `PINTestDrive` / `PINTestDriveLogin` components |
| Agent installer | `client_testdrive/Install-TestDrive.ps1` |
| Orchestrator, scenarios, coverage | `Tools/testdrive/` |
| Tests | `Tests/PIN.Tests/TestDrive/` (hub), `Tests/ClientPanel/testdrive_agent_harness.lua` (agent), `Tests/TestDrive/` (orchestrator), `Tests/ReleaseScripts/` (installer and release guard) |

## Quick start

Requirements: Windows, a built server (`dotnet build PIN.sln -c Release`), a Firefall prod-1962 test installation
with the PIN client patch, Python 3.10+ (standard library only).

1. Install the agent in the **test** installation (inert unless the client is started with `--testdrive`):

   ```powershell
   ./client_testdrive/Install-TestDrive.ps1 -FirefallPath 'E:\SteamLibrary\steamapps\common\Firefall'
   ./client_testdrive/Install-TestDrive.ps1 -CheckOnly      # exit 0 = installed and current
   ```

2. Let the orchestrator start everything, run the scenarios and stop what it started:

   ```powershell
   python -m Tools.testdrive run --launch --coverage
   ```

   This starts WebHostManager, MatrixServer and GameServer with `PIN_TESTDRIVE_ENABLE=1` and a fresh random token,
   then `FirefallClient.exe --host=127.0.0.1 "--queue=Open World" --testdrive=http://127.0.0.1:4499 --testdrive_token=<token>`
   (the `--queue=Open World` argument enters the world automatically), waits until the in-world agent is paired with a playing
   character, runs the scenarios and writes `Tools/testdrive/runs/<timestamp>/`.

3. Or attach to servers and a client you started yourself:

   ```powershell
   $env:PIN_TESTDRIVE_ENABLE = '1'; $env:PIN_TESTDRIVE_TOKEN = 'dev-secret'   # before starting GameServer
   # client: FirefallClient.exe --host=127.0.0.1 "--queue=Open World" --testdrive=1 --testdrive_token=dev-secret
   python -m Tools.testdrive status
   python -m Tools.testdrive run
   ```

   Without `--url/--token` the orchestrator reads `PIN_TESTDRIVE_URL`/`PIN_TESTDRIVE_TOKEN`, then the discovery file
   the GameServer writes at start (`%TEMP%\pin_testdrive_hub.json`, holds the URL and the token). `--testdrive=1` on
   the client means `http://127.0.0.1:4499`.

4. Remove the agent when you are done: `./client_testdrive/Install-TestDrive.ps1 -Uninstall` (removes exactly what
   was installed and restores files it replaced; files edited since are kept).

## Server configuration

`UdpHosts/GameServer/App.config` (defaults in `App.Default.config`), each overridable by an environment variable:

| Key | Default | Environment | Meaning |
|---|---|---|---|
| `EnableTestDrive` | `false` | `PIN_TESTDRIVE_ENABLE=1` | start the hub |
| `TestDrivePort` | `4499` | `PIN_TESTDRIVE_PORT` | TCP port |
| `TestDriveToken` | empty = random per run | `PIN_TESTDRIVE_TOKEN` | shared secret (`X-TestDrive-Token` header) |
| `TestDriveBindAddress` | `127.0.0.1` | `PIN_TESTDRIVE_BIND` | keep loopback |
| `TestDriveWireTap` | `true` | `PIN_TESTDRIVE_WIRETAP` | record protocol messages in the timeline |
| `TestDriveWireDetail` | `1` | — | 0 names, 1 message fields, 2 view/controller fields too |

The wire tap hides high-rate traffic by default (`Movement`, `TimeSync`, `Ack`, `Pose`, `ObserverView.Keyframe`,
`Heartbeat`, `Ping`); change it at run time with `POST /testdrive/v1/wiretap`.

## Command line

Run from the repository root.

| Command | What it does |
|---|---|
| `status [--json]` | hub, shards, players, connected agents |
| `list [patterns] [--tag t]` | scenarios with their tags and prerequisites |
| `run [patterns] [options]` | run scenarios, write a run directory; exit 0 PASS, 1 FAIL/PARTIAL, 3 hub/launch error, 4 BLOCKED, 5 ERROR |
| `coverage <run dirs or runs folder> [--min area=pct]` | coverage report (see below); exit 1 under a threshold |
| `tail [--src client,server] [--kind event:,bus:]` | follow the unified timeline live |
| `call Player.GetPosition` | call one client Lua API function |
| `client <op> '<json args>'` | send one agent op (`snapshot`, `slash`, `chat`, `keybindings`, …) |
| `snapshot [--client] [--include missions inventory]` | server (and client) snapshot of the character |
| `admin "tp 100 200 50" "healme 100"` | admin fixtures as the character (no chat permission needed) |

Useful `run` options: `--launch` (`--no-client`, `--keep`, `--firefall <dir>`, `--config Release|Debug`,
`--no-queue`), `--tag smoke`, `--all` (include destructive/slow), `--param key=value` (global) or
`--param <scenario id>.key=value`, `--fail-fast`, `--coverage`, `--out <dir>`, `--target agent:<id>`,
`--player name:<character>`, `--scenarios-from <file or folder>`.

## Scenarios

`python -m Tools.testdrive list` prints the current set. Tags: `smoke` (quick, read-only), `tandem` (compares client
and server), `fixture` (changes state with admin commands and restores it), `audit` (reports server gaps),
`destructive` and `slow` (opt-in: select them by id, by tag, or with `--all`).

| Scenario | Checks |
|---|---|
| `hub.status` | the hub answers, records, and marks land at the returned sequence |
| `agent.handshake` | a command goes queued → delivered → client result in causal order; round trip < 2.5 s; clock offset estimated |
| `agent.async` | an async op (sleep) resolves later without blocking a ping |
| `agent.errors` | unknown functions/ops and disallowed namespaces fail with precise errors; a batch survives one failing call |
| `agent.eval` | `eval` works with `loadstring`, or refuses cleanly without it |
| `agent.events` | `subscribe mode=only` filters forwarded events; `mode=all` forwards them again (1 point of damage, then healed) |
| `agent.reload_ui` (slow) | after `/reloadui` the agent comes back on the same session id |
| `tandem.identity` | character guid (low byte masked), name, zone, ready flag |
| `tandem.progression` | level, archetype, battleframe |
| `tandem.position` | client and server positions agree across three samples (`tolerance`, default 2.5 m) |
| `tandem.teleport` | admin `tp` → server position → s2c traffic → client position at destination; returns to start |
| `tandem.vitals` | client and server health agree |
| `tandem.damage_heal` | `hurtme` → `EntityDamagedEvent` → client health event, in order; client health follows; `healme` restores |
| `tandem.death_respawn` (destructive) | `killme` → `CharacterDiedEvent` → `ON_DEATH`; `respawn` → `PlayerRespawnedEvent` → client spawn |
| `tandem.chat` | a client chat message comes back to the client (and through the server when visible) |
| `tandem.missions` | the server's active mission is in the client's mission list (SKIP without an active mission) |
| `tandem.inventory_grant` | `createitem <item>` appears in both inventories (`--param tandem.inventory_grant.item=<sdb id>`; the item is kept) |
| `protocol.unhandled` (audit) | every client command seen on the wire since the hub started has a server handler |
| `protocol.traffic` | the wire tap records both directions for the character |

### Release pack (`--tag release`)

Gameplay systems end to end, each restoring what it changes: battleframe switch from the client
(`Player.EquipLoadout`), weapon fire and ability activation through the client's own key bindings (console
`+action`), server fire at a hostile (`--param release.server_fire.npc=<characterTypeId>`), the mission flow
(next/advance/complete), the five dynamic world events (tornado, crashed LGV, crashed thumper, Chosen drop pod,
bandit ambush, via the `worldevent` admin command), a titan, a warfront incursion, and a whole-session protocol gap
audit. With `--launch`, the report also counts errors, exceptions and client asserts in every process log. Full
release check from Windows: `_scratch/claude_stage/RUN_RELEASE_TEST.cmd` (build, C# and Python suites, preflight,
every scenario, coverage against the extracted client UI).

### Exhaustive pack (`--tag exhaustive`, hours)

Every record of the server's static DB, one by one, with the real client connected: every ability executed on
the character (`exhaustive.all_abilities`), every item created and taken back and then *used* (`exhaustive.all_items_used`: its ability chain runs, or it is equipped in a matching slot through a temporary override), every vehicle, deployable and NPC
spawned and removed, every thumper beacon called down, every battleframe the character owns equipped from the
client with every skill pressed through the client's keys and executed server-side, every machine / terminal of the
zone opened with the client's own Interact key (`exhaustive.all_machines`), and one full thump observed to completion. The server side runs on the shard thread through
`POST players/<sel>/sweep` (`TestDriveSweep.cs`) and undoes each id (spawned entities and encounters removed,
items taken back, position, health and effects restored). Between batches the orchestrator pings the client, so a
client crash is pinned to the batch that caused it. Each scenario lists every failing id with its outcome or
exception (`scenarios/<id>.json`). `--param exhaustive.all_abilities.limit=200` gives a quick partial pass.

Results: **PASS** (every check held), **FAIL** (a check failed, a requirement failed, or an expected entry never
arrived), **ERROR** (the scenario or the hub broke), **SKIP** (not applicable: missing parameter, client API not
exposed, wire tap off), **BLOCKED** (no agent, or no in-world agent paired with a playing character). A scenario that
records no check is a FAIL: a test that cannot fail proves nothing.

### Writing a scenario

```python
from Tools.testdrive import scenario
from Tools.testdrive.session import vec3

@scenario("mine.glider", "Gliding is reported on both sides", tags=("tandem",), covers=("movement.glider",))
def glider(td):
    before = td.mark("glider:begin")                    # timeline mark; returns its sequence number
    td.admin("tp 1200 -340 900")                        # server fixture, on the character's shard thread
    td.client("slash", text="/glider")                  # any agent op; raises ClientCommandError on failure
    server = td.wait("bus:*", "server", timeout=5, after=before)          # first server event after the mark
    event = td.wait_client_event("ON_GLIDER_STATE", timeout=10, after=before)
    td.check_order("server before client", server, event)                  # causality
    td.agree("position", td.call1("Player.GetPosition"), td.server_snapshot()["position"], tolerance=2.0)
```

Load it with `--scenarios-from path/to/file.py` (or a folder). The `Tandem` API:

- client: `client(op, **args)`, `client_run(...)` (no raise), `call(fn, *args)` (all return values),
  `call1(...)`, `try_call1(...)`, `calls(...)`, `client_snapshot(*sections)`;
- server: `server_snapshot(*include)`, `inspect(path, root=player|character|inventory|shard)`, `admin(*commands)`;
- timeline: `mark(label)`, `wait(kind, src, where, timeout, after)`, `wait_client_event`, `wait_server`,
  `wait_wire`, `find(...)`; kinds accept globs and lists, `where` takes dotted data paths or a predicate;
- assertions: `check` (soft), `require` (stops), `agree` (client vs server; vectors by distance, numbers within a
  tolerance), `check_order` (sequence numbers), `note`, `skip`; `param(name, default)`.

Every scenario has a time budget (`timeout`); waits are cut to what is left of it. Undo fixture changes in a
`finally` block with `td.hub.admin(td.player, ...)`, which is not bound by the budget, so a failed step does not leave
the character moved, hurt or dead for the next scenario (the built-in scenarios do). `admin` reports `ok=false`
when the command is unknown or throws. A registered command may reject bad arguments through chat feedback,
so check the resulting effect as well as the dispatch outcome.

## Run artifacts

`Tools/testdrive/runs/<timestamp>/` (ignored by git):

| File | Content |
|---|---|
| `run.json` | session, parameters, every scenario with its checks, notes and client ops |
| `report.md` | human-readable report |
| `junit.xml` | for CI dashboards |
| `timeline.jsonl` | the whole unified timeline of the run (client + server + wire + fixtures), one entry per line |
| `scenarios/<id>.json`, `scenarios/<id>.timeline.jsonl` | one scenario and its timeline slice (between its start and end marks) |
| `processes/*.stdout.log` | with `--launch`: output of the processes it started |
| `coverage.md`, `coverage.json` | with `--coverage` |

## Coverage

Controller view labels include their namespace, for example `Character.BaseController.PlayerReady` and
`Vehicle.BaseController.AttachDriver`. Old timelines with ambiguous labels remain unknown and cannot certify
all controllers sharing that name. Limited exhaustive runs report `sampled.*` features rather than `all.*`;
unresolved skipped IDs block exhaustive completion, and a truncated catalog cannot certify a full sweep.

`python -m Tools.testdrive coverage Tools/testdrive/runs` (all runs) or one run directory. Universes come from the
sources, observations from the run timelines, so the report follows the code:

| Area | Universe | Observed from |
|---|---|---|
| `client.ops` | `OPS.*` in the agent | `cmd:queued` |
| `client.snapshot` | `SNAPSHOT_SECTIONS.*` | snapshot commands |
| `client.api` | `Namespace.Function(` in the client patch UI Lua (`--client-gui <extracted system/gui>` for the full client) | `call`/`calls` commands |
| `client.events` | `ON_*` forwarded by the generated components | `event:*` |
| `server.bus` | `*Event` types in `UdpHosts/GameServer/Systems` | `bus:*` |
| `server.handlers` | `[MessageID]` controller methods | `c2s:*` with `handled=true` |
| `server.unhandled` | — | `c2s:*` with `handled=false` (each one is a protocol gap) |
| `server.admin` | `[ServerCommand]` commands (aliases folded) | `fixture:admin` |
| `wire.s2c` | — | `s2c:*` |
| `features` | — | `covers=` of passing scenarios |

Names observed but missing from a universe are listed as drift. `--min client.ops=80 --min server.handlers=40`
turns the report into a gate.

## Safety

- Off unless `EnableTestDrive=true` or `PIN_TESTDRIVE_ENABLE=1`; loopback bind by default (a non-loopback bind logs a
  warning); every route except `ping` needs the token (constant-time comparison).
- The hub can run admin commands as any connected character and reach the client's Lua API: never enable it on a
  server reachable by players.
- The agent does nothing unless the client was started with `--testdrive`; `call` only reaches an allow-list of
  client namespaces.
- `Tools/release-preflight.ps1` blocks a release when the hub is enabled in configuration or environment, bound to a
  non-loopback address, or when the agent (`lib_PINTestDrive.lua`, `PINTestDrive*`, `Install-TestDrive.ps1`) appears in
  `client_patch/`, its archive, or a server package. `Tools/package-release.ps1` forces `EnableTestDrive=false`; the
  release launchers drop `PIN_TESTDRIVE_*` variables. Never distribute `client_testdrive/`.

## Tests

```powershell
dotnet test Tests/PIN.Tests/PIN.Tests.csproj --filter "FullyQualifiedName~PIN.Tests.TestDrive"   # hub over real HTTP
python -m pip install pytest lupa
python -m pytest Tests/TestDrive Tests/ReleaseScripts Tests/ClientPanel/test_testdrive_agent_harness.py -q
```

`Tests/TestDrive` runs the orchestrator against `fakehub.py` (a Python mirror of the hub with a simulated character
and agent) and against the real Lua agent under lupa. Each detector is shown to fire on an injected fault
(position desync, lost teleport, client event before the server event, unhandled command, missing mission, zone
mismatch). The CI workflow runs all of these on every push; none needs the game client.

## Troubleshooting

| Symptom | Cause |
|---|---|
| `hub unreachable` | GameServer not started with the hub enabled, or another port (`--url`) |
| `HTTP 401` | wrong token: pass `--token`, or let the discovery file provide it |
| scenarios BLOCKED: "no TestDrive client agent connected" | agent not installed (`Install-TestDrive.ps1 -CheckOnly`), or client started without `--testdrive` |
| BLOCKED: "no in-world client agent paired with a playing character" | still at login/character selection (use `--queue=Open World`), or the client and server characters differ |
| `agent.handshake` round trip slow, `degraded=true` | the client's HTTP stack dropped long-polls; the agent falls back to short polling |
| `protocol.*` SKIP | wire tap disabled |
| client console shows `[PINTestDrive] active` | the agent is running in MainUI (the LoginUI agent only starts with `--testdrive_login 1`) |
| client dies with `assert() failed at: :147` when entering the world | an old agent: the LoginUI agent had an HTTP request in flight while the login UI was torn down. Reinstall the agent (`Install-TestDrive.ps1`) |

## Live debugging by an AI assistant (MCP)

`Tools/testdrive/mcp_server.py` exposes the hub as MCP tools so an AI assistant (Claude Code, Antigravity, any MCP
client) can drive and debug the running client and server at the same time: `status`, `client_call`, `client_op`,
`client_eval`, `snapshot` (server and client side by side), `inspect` (live server objects), `admin`, `timeline`
(continues where it stopped, long-polls), `mark`, `watch` (client snapshot pushed every N seconds into the timeline),
`press` (press a bound action: abilities, fire), `keybindings`, `nearby`, `interactables`, `interact`, `use_skill`, `fire`,
`move`, `teleport`, `observe` (one action, everything both sides did meanwhile), `consistency`, `screenshot`,
`ui_state`, `sweep`, `catalog`, `wiretap`, `logs` (server, matrix or client log
tail) and `run_scenarios`. Register it from the PIN folder with the real Python interpreter, e.g.

```
claude mcp add pin-testdrive -- C:\Users\<you>\AppData\Local\Python\bin\python.exe -m Tools.testdrive.mcp_server
```

then start the stack (`python -m Tools.testdrive run --launch --keep --no-queue` or your own launch with
`PIN_TESTDRIVE_ENABLE=1` and the client's `--testdrive` arguments). The server reads `PIN_TESTDRIVE_URL` /
`PIN_TESTDRIVE_TOKEN` or the hub discovery file.

## Using the MCP server from ChatGPT (remote HTTP/SSE)

ChatGPT cannot launch a local stdio process; it needs a remote MCP URL over HTTPS.

1. Start the stack (hub running), then `_scratch/claude_stage/RUN_MCP_HTTP.cmd`
   (or `python -m Tools.testdrive.mcp_server --http --port 8765`). It listens on 127.0.0.1 only and prints
   `http://127.0.0.1:8765/<secret>/mcp` (Streamable HTTP) and `/<secret>/sse` (legacy SSE).
   Set `PIN_MCP_SECRET` to keep the same secret between runs.
2. Expose it over HTTPS: `ngrok http 8765` or `cloudflared tunnel --url http://127.0.0.1:8765`.
3. ChatGPT → Settings → Apps → Advanced → Developer Mode on → Create: URL
   `https://<tunnel host>/<secret>/sse` (or `/<secret>/mcp`), authentication "None" (the secret path is the key).

**Security:** anyone holding that URL controls your game server and client. Use a long random secret, stop the
tunnel when you are done, and never do this against a public/production server.
