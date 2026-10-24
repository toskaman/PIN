-- Offline harness for client_testdrive/system/gui/lib/lib_PINTestDrive.lua (Lua 5.1).
-- Simulates the Firefall UI sandbox (callback scheduler, HTTP.IssueRequest, Player/Game/System stubs) and a
-- TestDrive hub, then checks the agent's protocol end to end. Run:  lua5.1 Tests/ClientPanel/testdrive_agent_harness.lua
-- Pass "nopcall" as first argument to run the agent with pcall/loadstring hidden (UI sandbox fallback path).

local REAL_PCALL = pcall
local REAL_LOADSTRING = loadstring
local MODE = arg and arg[1] or "pcall"
local LIB = (arg and arg[2]) or "client_testdrive/system/gui/lib/lib_PINTestDrive.lua"
-- Native modules are loaded explicitly by components, unlike stock Lua's globals.
package.preload.network = function() return HTTP end
package.preload.unicode = function() unicode = string; return unicode end

local failures, checks = 0, 0
local function check(cond, msg)
	checks = checks + 1
	if not cond then failures = failures + 1; print("FAIL: "..msg) else print("ok   "..msg) end
end

-- ---------------------------------------------------------------- sandbox stubs
local clock = 0            -- ms
local timers = {}          -- {at, fn, arg, id}
local timerId = 0
function callback(fn, a, delay)
	timerId = timerId + 1
	table.insert(timers, {at = clock + (delay or 0) * 1000, fn = fn, arg = a, id = timerId})
	return timerId
end
function cancel_callback(id) for i, t in ipairs(timers) do if t.id == id then table.remove(timers, i) return end end end
local engineErrors = {}
local function run_until(ms)
	while true do
		table.sort(timers, function(x, y) if x.at == y.at then return x.id < y.id end return x.at < y.at end)
		local t = timers[1]
		if not t or t.at > ms then break end
		table.remove(timers, 1)
		if t.at > clock then clock = t.at end
		local ok, err = REAL_PCALL(t.fn, t.arg)   -- the engine logs callback errors and keeps running
		if not ok then table.insert(engineErrors, err) end
	end
	clock = math.max(clock, ms)
end
local logs = {}
function log(s) table.insert(logs, s) end
function warn(s) table.insert(logs, "WARN "..tostring(s)) end

local cvars = {}
local cmdline = {testdrive = "127.0.0.1:4499", testdrive_token = "tok123"}
System = {
	GetArg = function(k) return cmdline[k] end,
	GetCvar = function(k) return cvars[k] end,
	SetCvar = function(k, v) cvars[k] = v end,
	GetClientTime = function() return clock end,
	GetBuildInfo = function() return {build = "prod-1962"} end,
	GetLocale = function() return "en" end,
	IsDevMode = function() return false end,
	GetProtocolVersion = function() return 74 end,
	BufferCommand = function(c) System._buffered = c end,
	TakeScreenshot = function() System._shots = (System._shots or 0) + 1 end,
	GetKeyBindings = function(cat) return {Jump = {{keycode = 32, alt = false}}} end,
	GetModifierKey = function() return "alt" end,
	BindKey = function(...) System._bound = {...} end,
	ApplyKeyBindings = function() end,
}
local Vec = {}
Vec.__index = function(t, k) return rawget(t, "_"..k) end
local function vec(x, y, z) return setmetatable({_x = x, _y = y, _z = z}, Vec) end
Player = {
	GetInfo = function() return "Tester", "accord", "human", "male", "4609535033429053512" end,
	GetCharacterId = function() return "4609535033429053512" end,
	GetCharacterState = function() return {state = "Living"} end,
	IsReady = function() return true end,
	GetLevel = function() return 12 end,
	GetPosition = function() return {x = 1.5, y = -2, z = 300} end,
	GetAim = function() return {x = 0, y = 1, z = 0} end,
	GetLifeInfo = function() return {health = 900, max = 1000} end,
	GetEnergy = function() return 0/0 end, -- NaN must be sanitized
	GetAbilities = function() return {slotted = {{abilityId = 34668}, {abilityId = 212}}, action1 = {abilityId = 999}} end,
	GetAbilityState = function(id) return {ready = id ~= 212, cooldown = id == 212 and 3.5 or 0} end,
	GetAbilityInfo = function(id) return {name = "A"..id} end,
	GetMissionIds = function() return {470} end,
	GetMissionInfo = function(id)
		assert(type(id) == "number", "Usage: Player.GetMissionInfo(missionId);")
		return {id = id, status = "active", f = function() end}
	end,
	GetStatusEffects = function() local t = {}; t.self = t; return t end, -- cycle
	GetTargetId = function() return nil end,
}
Game = {
	GetZoneId = function() return 448 end,
	GetZoneInfo = function(z) return {name = "New Eden", id = z} end,
	GetSubzoneNameAt = function(x, y)
		assert(type(x) == "number" and type(y) == "number", "Usage: Game.GetSubzoneNameAt(x,y);")
		assert(x == 1.5 and y == -2, "subzone lookup must use the player's coordinates")
		return "Test Subzone"
	end,
	SlashCommand = function(t) Game._slash = t end,
}
Chat = {SendChannelText = function(c, t) Chat._sent = {c, t} end}
Component = {GenerateEvent = function(n, a) Component._generated = n end, GetInputMode = function() return "cursor" end}

-- Hub simulator: captures each sync request; tests answer them explicitly.
local requests = {}
HTTP = {
	IssueRequest = function(url, method, body, cb)
		table.insert(requests, {url = url, method = method, body = body, cb = cb})
		return true
	end,
}

-- Strict JSON encoder: proves request bodies only contain encodable values.
local function encode(v, seen)
	seen = seen or {}
	local t = type(v)
	if t == "nil" then return "null" end
	if t == "boolean" then return tostring(v) end
	if t == "number" then
		if v ~= v or v == math.huge or v == -math.huge then error("non-finite number in body") end
		return tostring(v)
	end
	if t == "string" then return string.format("%q", v) end
	if t == "table" then
		if seen[v] then error("cycle in body") end
		seen[v] = true
		local parts = {}
		for k, val in pairs(v) do table.insert(parts, tostring(k)..":"..encode(val, seen)) end
		seen[v] = nil
		return "{"..table.concat(parts, ",").."}"
	end
	error("unencodable "..t.." in body")
end

local function last_request() return requests[#requests] end
local function respond(req, resp, err)
	req.answered = true
	req.cb(resp, err)
end
local function find_result(body, id)
	for _, r in ipairs(body.results or {}) do if r.id == id then return r end end
end
local function find_event(body, name)
	for _, e in ipairs(body.events or {}) do if e.name == name then return e end end
end

-- ---------------------------------------------------------------- load the agent
if MODE == "nopcall" then pcall = nil; loadstring = nil end
dofile(LIB)
pcall = REAL_PCALL; loadstring = REAL_LOADSTRING

check(PINTestDrive.Init("MainUI") == true, "agent activates with --testdrive")
run_until(10)
check(#requests == 1, "first sync issued immediately")
local r1 = last_request()
check(r1.method == "POST", "sync uses POST")
check(string.find(r1.url, "^http://127.0.0.1:4499/testdrive/v1/agent/sync%?token=tok123&agent=") ~= nil, "sync url built from --testdrive/--testdrive_token: "..r1.url)
check(r1.body.agent.char_guid == "4609535033429053512", "agent reports character guid as string")
check(r1.body.agent.char_name == "Tester", "agent reports character name")
check(r1.body.wait_ms == 1000, "idle sync asks the hub to long-poll")
check(REAL_PCALL(encode, r1.body), "first body is JSON-encodable")

-- Hub delivers a batch of commands (as decoded JSON: arrays are Lua sequences).
respond(r1, {commands = {
	{id = "c1", op = "ping", args = {echo = "x"}},
	{id = "c2", op = "call", args = {fn = "Player.GetInfo", args = {}}},
	{id = "c3", op = "calls", args = {calls = {{fn = "Game.GetZoneId"}, {fn = "Player.NoSuchFunction"}}}},
	{id = "c4", op = "snapshot", args = {}},
	{id = "c5", op = "nope", args = {}},
	{id = "c6", op = "call", args = {fn = "os.execute", args = {"calc"}}},
	{id = "c7", op = "wait_event", args = {name = "ON_PLAYER_READY", timeout_s = 5}},
	{id = "c8", op = "sleep", args = {seconds = 0.5}},
	{id = "c9", op = "eval", args = {code = "return 1 + 1, 'two'"}},
	{id = "c10", op = "slash", args = {text = "/stuck"}},
	{id = "c11", op = "keybindings", args = {categories = {"Movement"}}},
	{id = "c12", op = "call", args = {fn = "Player.GetAbilityState", args = {["1"] = 212}}},
}})
run_until(clock + 5)
check(#requests == 2, "agent syncs again right after executing commands")
local b2 = last_request().body
-- Async commands (snapshot/calls, and everything in no-pcall mode) report over the next syncs: collect 300 ms.
local collected, allEncodable = {}, true
local collectFrom = 2
local function collect(ms)
	local deadline = clock + ms
	while clock < deadline do
		for i = collectFrom, #requests do
			local rq = requests[i]
			if not REAL_PCALL(encode, rq.body) then allEncodable = false end
			for _, r in ipairs(rq.body.results or {}) do collected[r.id] = r end
			if not rq.answered then respond(rq, {commands = {}}) end
		end
		collectFrom = #requests + 1
		run_until(clock + 10)
	end
end
collect(300)
check(allEncodable, "result bodies are JSON-encodable (NaN, cycles, functions sanitized)")
local res = function(id) return collected[id] or {} end
check(res("c1").ok == true and res("c1").value.pong == true and res("c1").value.echo == "x", "ping")
local info = res("c2").value or {}
check(res("c2").ok and info[1] == "Tester" and info[5] == "4609535033429053512", "call returns every return value")
local calls = res("c3").value or {}
check(calls[1] and calls[1].ok and calls[1].value[1] == 448 and calls[2] and calls[2].ok == false, "calls isolates a failing call ("..MODE..")")
local snap = res("c4").value or {}
check(res("c4").ok and snap.identity and snap.identity.level == 12, "snapshot identity section")
check(snap.zone and snap.zone.zone_id == 448, "snapshot zone section")
check(snap.position and snap.position.subzone == "Test Subzone", "snapshot subzone uses native numeric x/y signature")
check(snap.abilities and snap.abilities.states and snap.abilities.states["212"] and snap.abilities.states["212"].state.cooldown == 3.5, "snapshot ability states by id")
check(snap.vitals and snap.vitals.energy == "NaN", "NaN sanitized")
check(snap.missions and snap.missions.missions[1] and snap.missions.missions[1].f == "<function>", "functions sanitized (mission infos as a list)")
check(res("c5").ok == false and string.find(res("c5").error, "unknown op"), "unknown op rejected")
check(res("c6").ok == false and string.find(res("c6").error or "", "not allowed") ~= nil, "namespace whitelist enforced")
check(collected["c7"] == nil, "wait_event stays pending")
check(collected["c8"] == nil, "sleep (0.5 s) still pending after 300 ms")
if MODE == "pcall" then
	check(res("c9").ok and res("c9").value[1] == 2 and res("c9").value[2] == "two", "eval with loadstring")
else
	check(res("c9").ok == false and string.find(res("c9").error, "loadstring"), "eval reports missing loadstring")
end
check(res("c10").ok and Game._slash == "/stuck", "slash command")
check(res("c11").ok and res("c11").value.Movement.Jump[1].keycode == 32, "keybindings")
check(res("c12").ok and res("c12").value[1].cooldown == 3.5, "JSON object args {\"1\":x} become positional")
check(b2.wait_ms == 0, "no long-poll while results are being reported")

-- Events: forwarded, wait_event resolved, high-rate coalesced, doorbell kicks a sync.
for _, rq in ipairs(requests) do if not rq.answered then respond(rq, {commands = {}}) end end
PINTestDrive.OnEvent({event = "ON_PLAYER_READY"})
for i = 1, 5 do PINTestDrive.OnEvent({event = "ON_ENERGY_CHANGED", energy = i}) end
PINTestDrive.OnEvent({event = "ON_CURSOR_ENTER_AREA_MARKER"})
run_until(clock + 600)
local found3
for i = 3, #requests do
	if find_result(requests[i].body, "c7") then found3 = requests[i].body end
end
check(found3 ~= nil, "wait_event resolved by ON_PLAYER_READY")
local evBody
for i = 3, #requests do if find_event(requests[i].body, "ON_PLAYER_READY") then evBody = requests[i].body end end
check(evBody ~= nil, "event forwarded")
local energy = evBody and find_event(evBody, "ON_ENERGY_CHANGED")
check(energy and energy.n == 5 and energy.args.energy == 5, "high-rate event coalesced to latest with count")
check(evBody and find_event(evBody, "ON_CURSOR_ENTER_AREA_MARKER") == nil, "UI noise event off by default")
for _, rq in ipairs(requests) do if not rq.answered then respond(rq, {commands = {}}) end end
run_until(clock + 1000)
local slept
for i = 1, #requests do if find_result(requests[i].body, "c8") then slept = true end end
check(slept, "async sleep completes later")

-- Helper: answer everything outstanding, let the agent run, and return its next (unanswered) request.
local function settle()
	for _, rq in ipairs(requests) do if not rq.answered then respond(rq, {commands = {}}) end end
end
local function next_request(budget)
	local deadline = clock + (budget or 3000)
	while clock < deadline do
		local rq = requests[#requests]
		if rq and not rq.answered then return rq end
		run_until(clock + 10)
	end
	return nil
end

-- Failure path: the hub is unreachable -> results re-sent on the next successful sync.
settle()
local pending = next_request()
respond(pending, {commands = {{id = "c20", op = "ping", args = {}}}})
local failing = next_request()
check(failing and find_result(failing.body, "c20") ~= nil, "result carried by next sync")
respond(failing, nil, {message = "connection refused"})
local retry = next_request()
check(retry and retry ~= failing and find_result(retry.body, "c20") ~= nil, "result re-sent after a failed sync")
respond(retry, {commands = {}})

-- Doorbell from the server ("eval pintd_wake" -> ON_DEBUG_EVAL) pulls the next sync forward.
PINTestDrive._TD.pollDelay = 2.0   -- idle agent waiting 2 s between syncs (degraded/short-poll mode)
local idle = next_request()
respond(idle, {commands = {}})
run_until(clock + 5)
local count = #requests
PINTestDrive.OnEvent({event = "ON_DEBUG_EVAL", value = "pintd_wake"})
run_until(clock + 5)
check(#requests > count, "doorbell triggers an immediate sync")
PINTestDrive._TD.pollDelay = 0.05

if MODE == "nopcall" then
	-- A command whose Lua errors without pcall must still be reported (watchdog), and the agent keeps working.
	settle()
	local errorsBefore = #engineErrors
	respond(next_request(), {commands = {{id = "c30", op = "call", args = {fn = "Player.GetMissionInfo"}}, {id = "c31", op = "call", args = {fn = "Game.NoSuch"}}}})
	collect(3000) -- Answer syncs so the watchdog can run after the failing engine callback.
	local c30, c31
	for i = 1, #requests do
		c30 = c30 or find_result(requests[i].body, "c30")
		c31 = c31 or find_result(requests[i].body, "c31")
	end
	check(c30 and c30.ok == false, "native signature error reported without pcall")
	check(c31 and c31.ok == false, "erroring command reported without pcall: "..tostring(c31 and c31.error))
	check(#engineErrors > errorsBefore, "native signature error surfaced to the engine log, not swallowed")
end

-- Inactive without --testdrive.
settle()
respond(next_request(), {commands = {
	{id = "c40", op = "info", args = {}},
	{id = "c41", op = "screenshot", args = {width = 1280, height = 720}},
	{id = "c42", op = "screenshot", args = {}},
}})
collect(300)
local available = res("c40").value or {}
check(available.runtime_apis and available.runtime_apis.console == true and available.runtime_apis.support_screenshot == true, "info exposes current API availability")
local shot = res("c41").value or {}
check(res("c41").ok and shot.request_submitted == true and shot.output == "ON_SUPPORT_SCREENSHOT" and shot.file_output_guaranteed == false, "support screenshot acknowledges event request, never file evidence")
check(res("c42").ok == false and string.find(res("c42").error or "", "dimensions"), "support screenshot rejects missing native dimensions")
local consoleApi, screenshotApi = System.BufferCommand, System.TakeScreenshot
System.BufferCommand, System.TakeScreenshot = nil, nil
settle()
respond(next_request(), {commands = {
	{id = "c43", op = "console", args = {command = "screenshot"}},
	{id = "c44", op = "info", args = {}},
	{id = "c45", op = "screenshot", args = {width = 1280, height = 720}},
}})
local errorsBeforeMissing = #engineErrors
collect(300)
check(res("c43").ok == false and string.find(res("c43").error or "", "not available"), "missing console reports unsupported sandbox explicitly")
check(res("c44").value and res("c44").value.runtime_apis.console == false and res("c44").value.runtime_apis.support_screenshot == false, "runtime API report updates when APIs disappear")
check(last_request().body.agent.runtime_apis and last_request().body.agent.runtime_apis.console == false, "sync agent info exposes runtime API availability")
check(res("c45").ok == false and string.find(res("c45").error or "", "not available"), "missing support screenshot reports unsupported sandbox explicitly")
check(#engineErrors == errorsBeforeMissing, "missing API checks do not crash the native callback")
System.BufferCommand, System.TakeScreenshot = consoleApi, screenshotApi
cmdline = {}
check(PINTestDrive.ResolveConfig() == nil, "inert without --testdrive")

-- Raw engine SDB identifiers can stringify to the same placeholder; a nested
-- identity oracle must compare the original userdata before serialization.
local nativeChassis = newproxy(true)
getmetatable(nativeChassis).__tostring = function() return "<{entity}>" end
local identityExecutions = 0
local nativeEngineChassis = newproxy(true)
getmetatable(nativeEngineChassis).__tostring = function() return "<{entity}>" end
local luaType = type
function type(value)
	if value == nativeEngineChassis then return "{entity}" end
	return luaType(value)
end
Player.GetCurrentLoadout = function() return {item_types = {chassis = nativeChassis}, native_engine_chassis = nativeEngineChassis, callback = function() identityExecutions = identityExecutions + 1 end} end
Player.GetCurrentLoadoutId = function() return 26331 end
local rawComparisons = 0
function isequal(value, expected)
	if value == nativeChassis or value == nativeEngineChassis then
		rawComparisons = rawComparisons + 1
		return tostring(expected) == "76331"
	end
	return value == expected
end
respond(next_request(), {commands = {
	{id = "identity1", op = "equals", args = {fn = "Player.GetCurrentLoadout", path = "item_types.chassis", expected = {76331}}},
	{id = "identity2", op = "equals", args = {fn = "Player.GetCurrentLoadout", path = "item_types.chassis", expected = {75772}}},
	{id = "identity3", op = "equals", args = {fn = "Player.GetCurrentLoadoutId", expected = {26331}}},
	{id = "identity4", op = "equals", args = {fn = "Player.GetCurrentLoadout", path = "item_types.missing", expected = {76331}}},
	{id = "identity5", op = "equals", args = {fn = "Player.GetCurrentLoadout", path = "item_types..chassis", expected = {76331}}},
	{id = "identity6", op = "equals", args = {fn = "Player.GetCurrentLoadout", path = "item_types.chassis()", expected = {76331}}},
	{id = "identity7", op = "equals", args = {fn = "Player.GetCurrentLoadout", path = 9, expected = {76331}}},
	{id = "identity8", op = "equals", args = {fn = "Player.GetCurrentLoadout", path = "item_types.chassis.value", expected = {76331}}},
	{id = "identity9", op = "equals", args = {fn = "Player.GetCurrentLoadout", path = "callback", expected = {76331}}},
	{id = "identity10", op = "equals", args = {fn = "Player.GetCurrentLoadoutId", expected = {25772}}},
	{id = "identity11", op = "equals", args = {fn = "Player.GetCurrentLoadout", path = "native_engine_chassis", expected = {76331, 75772}}},
	{id = "identity12", op = "equals", args = {fn = "Player.GetCurrentLoadout", path = "item_types", expected = {76331}}},
}})
collect(300)
local identity = res("identity1")
check(identity.ok and identity.value.match == 76331 and identity.value.value == "<{entity}>", "equals path compares raw native userdata before sanitize")
check(rawComparisons > 0, "equals path reaches engine isequal with original chassis object")
check(res("identity2").ok and res("identity2").value.match == nil and not res("identity2").value.matches[1].equal, "wrong current chassis never matches shared placeholder")
check(res("identity3").ok and res("identity3").value.match == 26331, "equals without path preserves existing current loadout identity")
for i = 4, 8 do
	check(res("identity"..i).ok == false and type(res("identity"..i).error) == "string", "missing or malformed identity path "..i.." fails without crashing")
end
check(res("identity9").ok == false and identityExecutions == 0, "function-valued identity field is rejected without execution")
check(res("identity10").ok and res("identity10").value.match == nil and not res("identity10").value.matches[1].equal, "wrong current loadout ID never matches")
check(res("identity11").ok and res("identity11").value.match == 76331 and res("identity11").value.matches[1].equal and not res("identity11").value.matches[2].equal, "native custom {entity} type compares raw identity and rejects wrong chassis")
check(res("identity12").ok == false, "table-valued identity field is rejected")
check(#engineErrors == (MODE == "nopcall" and 1 or 0), "invalid identity paths add no engine error")

check(identity.value.matches[1].method == "engine" and identity.value.matches[1].engine_attempted and identity.value.matches[1].engine_result and not identity.value.matches[1].engine_error, "equality reports native engine comparison")
local originalEqual = isequal
Player.GetExactGuidText = function() return "2248576814391913725" end
isequal = nil
respond(next_request(), {commands = {{id = "method1", op = "equals", args = {fn = "Player.GetExactGuidText", expected = {"2248576814391913725", "2248576814391913726"}}}}})
collect(300)
check(res("method1").value.matches[1].method == "textual" and not res("method1").value.matches[1].engine_attempted and res("method1").value.matches[1].equal and not res("method1").value.matches[2].equal, "absent engine reports exact string fallback without numeric conversion")
isequal = function() return false end
respond(next_request(), {commands = {{id = "method2", op = "equals", args = {fn = "Player.GetExactGuidText", expected = {"2248576814391913725"}}}}})
collect(300)
check(res("method2").value.matches[1].method == "textual" and res("method2").value.matches[1].engine_attempted and not res("method2").value.matches[1].engine_result and not res("method2").value.matches[1].engine_error, "engine mismatch followed by textual equality is labelled fallback")
if MODE == "pcall" then
    isequal = function() error("expected comparison failure") end
    respond(next_request(), {commands = {{id = "method3", op = "equals", args = {fn = "Player.GetExactGuidText", expected = {"2248576814391913725"}}}}})
    collect(300)
    check(res("method3").value.matches[1].method == "textual" and res("method3").value.matches[1].engine_error and not res("method3").value.matches[1].engine_result, "engine exception fallback never labelled native equality")
end
isequal = originalEqual

print(string.format("\n%d checks, %d failures (%s)", checks, failures, MODE))
os.exit(failures == 0 and 0 or 1)
