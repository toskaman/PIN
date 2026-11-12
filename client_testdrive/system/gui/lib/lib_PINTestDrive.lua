-- ------------------------------------------
-- lib_PINTestDrive
--   PIN TestDrive in-client agent (2026-10-03)
-- ------------------------------------------
-- Lets the PIN test orchestrator drive the real FirefallClient.exe in tandem with the GameServer:
--   * syncs with the server-side TestDrive hub over HTTP (HTTP.IssueRequest, long-poll),
--   * executes the commands it receives against the client Lua API (Player/Game/System/...),
--   * forwards the client's own game events (ON_*) so the hub can interleave them with server events.
-- The server rings the agent with the console command "eval pintd_wake" (-> ON_DEBUG_EVAL) when work is queued.
--
-- INERT unless the client was started with --testdrive=<hub url|1> (and --testdrive_token=<token>).
-- TEST BUILDS ONLY: installed by client_testdrive/Install-TestDrive.ps1, never part of the public client patch.
--
-- Lua 5.1 / Firefall UI sandbox notes: pcall and loadstring are used only when present; without pcall every
-- command runs in its own engine callback so an API error cannot stop the agent (it is reported as a failure).

if log then log("[PINTestDrive] stage=library_enter") end
require "network"
require "math"
require "unicode"
require "table"
PINTestDrive = {}

local VERSION = "1.0"
local TD = {
	uiset = "?",
	active = false,
	base = nil,              -- "http://127.0.0.1:4499/testdrive/v1"
	token = "",
	id = nil,
	inflight = false,
	inflightSince = 0,
	sent = nil,              -- {results=..., events=...} of the request in flight (re-queued on failure)
	seq = 0,
	failures = 0,
	waitMs = 1000,           -- long-poll hold requested from the hub
	pollDelay = 0.05,        -- delay between syncs when idle (seconds)
	degraded = false,        -- long-poll failed once: short polling from then on
	results = {},
	events = {},
	logs = {},
	coalesced = {},          -- event name -> index in TD.events (pending)
	eventSeq = 0,
	droppedEvents = 0,
	maxEvents = 400,
	running = {},            -- cmd id -> {op, t0, async}
	waiters = {},            -- wait_event waiters
	kickHandle = nil,
	lastSyncOk = 0,
	syncs = 0,
	eventMode = "all",       -- "all" | "only" (forward only names in eventOnly)
	eventOnly = {},
	eventOff = {},
	coalesce = {},
}

-- string helpers: the UI sandbox ships the unicode library everywhere; fall back to it if string.* is trimmed.
local S = {}
for _, k in ipairs({"match", "gmatch", "find", "gsub", "sub", "len"}) do
	S[k] = (string and string[k]) or (unicode and unicode[k])
end

-- Upper-cases ASCII without relying on string.upper (absent from some UI sandboxes).
local UPPER = {}
for i, c in ipairs({"a","b","c","d","e","f","g","h","i","j","k","l","m","n","o","p","q","r","s","t","u","v","w","x","y","z"}) do
	UPPER[c] = ({"A","B","C","D","E","F","G","H","I","J","K","L","M","N","O","P","Q","R","S","T","U","V","W","X","Y","Z"})[i]
end
local function to_upper(text)
	if string and string.upper then return string.upper(text) end
	if unicode and unicode.upper then return unicode.upper(text) end
	if S.gsub then return (S.gsub(text, "%l", UPPER)) end
	return text
end

local HAS_PCALL = (type(pcall) == "function")
local HAS_LOADSTRING = (type(loadstring) == "function")
local MAX_DEPTH = 6
local MAX_ITEMS = 500
local ASYNC = {}

-- Handlers return fail("message") for expected failures instead of raising, so they are reported precisely
-- even in a sandbox without pcall.
local function fail(msg) return {__fail = tostring(msg)} end
local function is_fail(v) return type(v) == "table" and v.__fail ~= nil end

-- High-rate events: only the latest occurrence per sync window is sent (with a count).
local DEFAULT_COALESCE = {
	"ON_ENERGY_CHANGED", "ON_CHARACTER_VITALS_CHANGED", "ON_HEALTH_CHANGED", "ON_WEAPON_STATE_CHANGED",
	"ON_RETICLE_STATUS_CHANGED", "ON_HIT_TARGET_PREDICT", "ON_SQUAD_VITALS_UPDATE", "ON_VEHICLE_VITALS_CHANGED",
	"ON_RESOURCENODE_VITALS_CHANGED", "ON_DEPLOYABLE_VITALS_CHANGED", "ON_CARRYABLE_OBJECT_VITALS_CHANGED",
	"ON_WEAPON_CHARGEUP_CHANGED", "ON_STREAM_PROGRESS", "ON_SINVIRONMENT_STREAM_PROGRESS", "ON_CAMERA_MOUSE_CHANGED",
	"ON_WORLD_OBJECT_UPDATED", "ON_MAP_MARKER_UPDATE", "ON_ENCOUNTER_UI_UPDATED", "ON_VEHICLE_UPDATE",
	"ON_CHARACTER_STATS_CHANGED", "ON_INVENTORY_WEIGHT_CHANGED", "ON_SUPERCHARGE_CHANGED", "ON_WAYPOINT_UPDATE",
	"ON_OBJECTIVE_WAYPOINT_UPDATE", "ON_ENCOUNTER_WAYPOINT_UPDATE", "ON_SQUAD_WAYPOINT_UPDATE",
}
-- Pure UI noise, off unless subscribed explicitly.
local DEFAULT_OFF = {
	"ON_CURSOR_ENTER_AREA_MARKER", "ON_CURSOR_LEAVE_AREA_MARKER", "ON_SIN_OBJECT_MOUSEOVER", "ON_CHAT_SCROLL",
	"ON_IME_COMPOSITION_CHANGE", "ON_IME_CANDIDATE_LIST_UPDATE", "ON_COMPONENT_GOT_FOCUS", "ON_COMPONENT_LOST_FOCUS",
}
for _, n in ipairs(DEFAULT_COALESCE) do TD.coalesce[n] = true end
for _, n in ipairs(DEFAULT_OFF) do TD.eventOff[n] = true end

-- Namespaces reachable through the generic "call"/"calls" commands.
local CALL_ROOTS = {
	Player=true, Game=true, System=true, Chat=true, Squad=true, Vehicle=true, Sinvironment=true, Component=true,
	Friends=true, Platoon=true, Unlocks=true, Market=true, Mail=true, Paperdoll=true, Replay=true, Radar=true,
	Inventory=true, Tooltip=true, Debug=true, UI=true, Input=true, Engine=true, Callback2=true,
}

-- ------------------------------------------
-- helpers
-- ------------------------------------------
local function now_ms()
	local t = nil
	if System and System.GetClientTime then t = tonumber(System.GetClientTime()) end
	return t or 0
end

local function tdlog(msg)
	if log then log("[PINTestDrive] "..tostring(msg)) end
end

local function try(fn, ...)
	if HAS_PCALL then
		return pcall(fn, ...)
	end
	return true, fn(...)
end

local function pack(...)
	return {n = select("#", ...), ...}
end

local function is_array(t)
	local n = 0
	for k, _ in pairs(t) do
		if type(k) ~= "number" or k < 1 or k ~= math.floor(k) then return false end
		n = n + 1
	end
	for i = 1, n do
		if t[i] == nil then return false end
	end
	return true, n
end

-- Converts any Lua value to something the engine's JSON encoder can carry (no functions/userdata/cycles,
-- consistent array vs object shape, no NaN/inf, bounded depth and size).
local function sanitize(v, depth, seen)
	local t = type(v)
	if t == "nil" or t == "boolean" or t == "string" then
		return v
	elseif t == "number" then
		if v ~= v then return "NaN" end
		if v == math.huge then return "inf" end
		if v == -math.huge then return "-inf" end
		return v
	elseif t == "table" then
		if seen[v] then return "<cycle>" end
		if depth <= 0 then return "<table>" end
		seen[v] = true
		local out = {}
		local arr, n = is_array(v)
		if arr then
			for i = 1, math.min(n, MAX_ITEMS) do
				out[i] = sanitize(v[i], depth - 1, seen)
			end
			if n > MAX_ITEMS then out[MAX_ITEMS + 1] = "...truncated "..(n - MAX_ITEMS) end
		else
			local count = 0
			for k, val in pairs(v) do
				count = count + 1
				if count > MAX_ITEMS then out["..."] = "truncated"; break end
				out[tostring(k)] = sanitize(val, depth - 1, seen)
			end
		end
		seen[v] = nil
		return out
	elseif t == "userdata" then
		local s = tostring(v)
		-- Engine ids (entity, item guid, loadout, mission) are userdata whose tostring() can be a placeholder
		-- such as "<{entity}>": try the numeric conversions the engine offers before giving up.
		if HAS_PCALL and S.find(s, "{", 1, true) then
			local conversions = {
				function() return tonumber(v) end,
				function() return v:ToString() end,
				function() return v:GetValue() end,
				function() return Game.ToNumber and Game.ToNumber(v) end,
				function() return string.format("%d", v) end,
			}
			for _, conv in ipairs(conversions) do
				local ok, r = pcall(conv)
				if ok and (type(r) == "number" or (type(r) == "string" and S.find(r, "^%-?%d+$"))) then
					return tostring(r)
				end
			end
		end
		if HAS_PCALL then
			local ok, x = pcall(function() return v.x end)
			if ok and type(x) == "number" then
				local _, y = pcall(function() return v.y end)
				local _, z = pcall(function() return v.z end)
				return {x = sanitize(x, 1, seen), y = sanitize(y, 1, seen), z = sanitize(z, 1, seen), __ud = s}
			end
		end
		return s
	else
		return "<"..t..">"
	end
end
PINTestDrive.Sanitize = function(v, depth) return sanitize(v, depth or MAX_DEPTH, {}) end

local function packed_to_array(p)
	local out = {}
	for i = 1, p.n do
		local v = sanitize(p[i], MAX_DEPTH, {})
		if v == nil then v = "<nil>" end
		out[i] = v
	end
	return out
end

local function resolve_fn(path)
	if type(path) ~= "string" then return nil, "fn must be a string like 'Player.GetInfo'" end
	local root = S.match(path, "^([%a_][%w_]*)")
	if not root or not CALL_ROOTS[root] then return nil, "namespace not allowed: "..tostring(root) end
	local cur = _G and _G[root] or nil
	if cur == nil then
		-- some sandboxes hide _G; fall back to well-known globals
		local known = {Player=Player, Game=Game, System=System, Chat=Chat, Squad=Squad, Vehicle=Vehicle,
			Sinvironment=Sinvironment, Component=Component, Friends=Friends, Platoon=Platoon, Unlocks=Unlocks,
			Market=Market, Mail=Mail, Paperdoll=Paperdoll, Replay=Replay, Radar=Radar, Debug=Debug, UI=UI,
			Input=Input, Engine=Engine, Callback2=Callback2}
		cur = known[root]
	end
	if cur == nil then return nil, "unknown namespace "..root end
	for part in S.gmatch(S.sub(path, S.len(root) + 1), "%.([%w_]+)") do
		if type(cur) ~= "table" and type(cur) ~= "userdata" then return nil, "not indexable before "..part end
		cur = cur[part]
		if cur == nil then return nil, "unknown member "..part.." in "..path end
	end
	if type(cur) ~= "function" then return nil, path.." is not a function" end
	return cur
end

local function args_list(a)
	if a == nil then return {}, 0 end
	if type(a) ~= "table" then return {a}, 1 end
	local arr, n = is_array(a)
	if arr then return a, n end
	-- objects keyed "1","2"... (JSON) -> positional
	local out, max = {}, 0
	for k, v in pairs(a) do
		local i = tonumber(k)
		if i then out[i] = v; if i > max then max = i end end
	end
	return out, max
end

local function call_path(path, args)
	local fn, err = resolve_fn(path)
	if not fn then return fail(err) end
	local list, n = args_list(args)
	return pack(fn(unpack(list, 1, n)))
end

local function safe_get(fn, ...)
	if type(fn) ~= "function" then return {__error = "unavailable"} end
	local ok, a, b, c, d, e = try(fn, ...)
	if not ok then return {__error = tostring(a)} end
	if b == nil and c == nil then return sanitize(a, MAX_DEPTH, {}) end
	return packed_to_array(pack(a, b, c, d, e))
end

-- Runs tasks {key=..., fn=...} so that one failing task cannot lose the others: with pcall they run inline,
-- without pcall each runs in its own engine callback (an error only aborts that callback) and the slot keeps
-- an error marker. done(results) is called once every task has at least started.
local function isolated_batch(tasks, done)
	local results = {}
	if HAS_PCALL then
		for _, t in ipairs(tasks) do
			local ok, v = pcall(t.fn)
			if ok then results[t.key] = v else results[t.key] = {__error = tostring(v)} end
		end
		done(results)
		return
	end
	local started = {}
	for i, t in ipairs(tasks) do
		results[t.key] = {__error = "lua error (see console.log)"}
		callback(function()
			started[i] = true
			local v = t.fn()
			results[t.key] = v
		end, nil, 0.001 * i)
	end
	local function finish()
		for i = 1, #tasks do
			if not started[i] then callback(finish, nil, 0.01) return end
		end
		done(results)
	end
	callback(finish, nil, 0.001 * (#tasks + 1))
end
PINTestDrive.IsolatedBatch = isolated_batch

-- ------------------------------------------
-- client state snapshot (same vocabulary as the server snapshot)
-- ------------------------------------------
local SNAPSHOT_SECTIONS = {}

SNAPSHOT_SECTIONS.identity = function()
	local s = {}
	s.info = safe_get(Player.GetInfo)
	s.character_id = safe_get(function() return tostring(Player.GetCharacterId()) end)
	s.state = safe_get(Player.GetCharacterState)
	s.ready = safe_get(Player.IsReady)
	s.level = safe_get(Player.GetLevel)
	s.effective_level = safe_get(Player.GetEffectiveLevel)
	s.archetype = safe_get(Player.GetCurrentArchtype)
	return s
end
SNAPSHOT_SECTIONS.position = function()
	return {
		position = safe_get(Player.GetPosition),
		aim = safe_get(Player.GetAim),
		aim_position = safe_get(Player.GetAimPosition),
		in_vehicle = safe_get(Player.IsInVehicle),
		driving = safe_get(Player.IsInVehicleDriving),
		seat = safe_get(Player.GetSeat),
		glider = safe_get(Player.GetGliderStatus),
		subzone = safe_get(function() local p = Player.GetPosition(); return Game.GetSubzoneNameAt(p.x, p.y) end),
	}
end
SNAPSHOT_SECTIONS.vitals = function()
	return {
		life = safe_get(Player.GetLifeInfo),
		energy = safe_get(Player.GetEnergy),
		in_combat = safe_get(Player.IsInCombat),
		trauma = safe_get(Player.GetTraumaLevel),
		respawn = safe_get(Player.GetRespawnTimes),
		effects = safe_get(Player.GetStatusEffects),
	}
end
SNAPSHOT_SECTIONS.zone = function()
	local z = {}
	z.zone_id = safe_get(Game.GetZoneId)
	z.zone_info = safe_get(function() return Game.GetZoneInfo(Game.GetZoneId()) end)
	z.network = safe_get(Game.GetNetworkState)
	z.world_type = safe_get(Player.GetWorldType)
	z.outpost = safe_get(Player.GetCurrentOutpostId)
	return z
end
SNAPSHOT_SECTIONS.abilities = function()
	local out = {list = safe_get(Player.GetAbilities), states = {}, selected = safe_get(Player.GetSelectedAbility)}
	local ok, abilities = try(Player.GetAbilities)
	if ok and type(abilities) == "table" then
		local ids = {}
		local function add(entry)
			if type(entry) == "table" and entry.abilityId then ids[tostring(entry.abilityId)] = entry.abilityId end
		end
		if type(abilities.slotted) == "table" then for _, e in pairs(abilities.slotted) do add(e) end end
		for k, e in pairs(abilities) do if k ~= "slotted" then add(e) end end
		for key, id in pairs(ids) do
			out.states[key] = {state = safe_get(Player.GetAbilityState, id), info = safe_get(Player.GetAbilityInfo, id)}
		end
	end
	return out
end
SNAPSHOT_SECTIONS.weapons = function()
	return {
		info = safe_get(Player.GetWeaponInfo),
		state = safe_get(Player.GetWeaponState),
		selected = safe_get(Player.GetSelectedWeapon),
		index = safe_get(Player.GetWeaponIndex),
		mode = safe_get(Player.GetWeaponMode),
		charge = safe_get(Player.GetWeaponCharge),
		reticle = safe_get(Player.GetReticleInfo),
	}
end
SNAPSHOT_SECTIONS.missions = function()
	local out = {ids = safe_get(Player.GetMissionIds), missions = {}, job = safe_get(Player.GetJobStatus)}
	local ok, ids = try(Player.GetMissionIds)
	if ok and type(ids) == "table" then
		-- Mission ids are engine userdata whose tostring() is not the number: keep a list of infos instead
		-- of keying by tostring(id) (which made every key collide).
		for _, id in pairs(ids) do
			table.insert(out.missions, safe_get(Player.GetMissionInfo, id))
		end
	end
	return out
end
SNAPSHOT_SECTIONS.inventory = function()
	return {
		inventory = safe_get(Player.GetInventory),
		weight = safe_get(Player.GetInventoryWeight),
		wallet = safe_get(Player.GetWallet),
		bags = safe_get(Player.GetInventoryBags),
		consumables = safe_get(Player.GetConsumableItems),
	}
end
SNAPSHOT_SECTIONS.loadout = function()
	return {
		current = safe_get(Player.GetCurrentLoadout),
		current_id = safe_get(Player.GetCurrentLoadoutId),
		battleframes = safe_get(Player.GetBattleFrames),
		stats = safe_get(Player.GetAllStats),
		progression = safe_get(Player.GetCurrentProgressionXp),
	}
end
SNAPSHOT_SECTIONS.target = function()
	local t = {id = safe_get(function() return tostring(Player.GetTargetId()) end)}
	local ok, id = try(Player.GetTargetId)
	if ok and id then
		t.info = safe_get(Game.GetTargetInfo, id)
		t.vitals = safe_get(Game.GetTargetVitals, id)
		t.status = safe_get(Game.GetTargetStatus, id)
	end
	t.interactives = safe_get(Player.GetAvailableInteractives)
	t.interactee = safe_get(Player.GetInteracteeInfo)
	return t
end
SNAPSHOT_SECTIONS.ui = function()
	return {
		input_mode = safe_get(Component.GetInputMode),
		cursor = safe_get(Component.GetCursorPos),
		screen = safe_get(Component.GetScreenSize),
		world_map = safe_get(Game.IsWorldMapVisible),
		spectating = safe_get(Player.IsSpectating),
	}
end

local DEFAULT_SNAPSHOT = {"identity", "position", "vitals", "zone", "abilities", "weapons", "missions", "loadout", "target", "ui"}

-- ------------------------------------------
-- commands
-- ------------------------------------------
local OPS = {}

OPS.ping = function(a) return {pong = true, client_ms = now_ms(), uiset = TD.uiset, echo = a and a.echo} end

local function runtime_apis()
	return {console = System and type(System.BufferCommand) == "function" or false,
		support_screenshot = System and type(System.TakeScreenshot) == "function" or false,
		support_screenshot_output = "ON_SUPPORT_SCREENSHOT", screenshot_file_output_guaranteed = false}
end

OPS.info = function()
	return {
		version = VERSION, uiset = TD.uiset, agent = TD.id, has_pcall = HAS_PCALL, has_loadstring = HAS_LOADSTRING,
		runtime_apis = runtime_apis(),
		build = safe_get(System.GetBuildInfo), locale = safe_get(System.GetLocale), dev = safe_get(System.IsDevMode),
		protocol = safe_get(System.GetProtocolVersion), client_ms = now_ms(), syncs = TD.syncs, failures = TD.failures,
		degraded = TD.degraded, dropped_events = TD.droppedEvents, wait_ms = TD.waitMs, loaded_ms = TD.loadedAt,
	}
end

-- {fn="Player.GetInfo", args=[...]} -> array of return values
-- Lists the members of an engine namespace (what this client build really exposes), e.g. {ns="Player"}.
OPS.api = function(a)
	local root = a and a.ns or "Player"
	local ok, tbl = try(function() return (_G and _G[root]) or ({Player=Player, Game=Game, System=System, Component=Component, Chat=Chat})[root] end)
	if not ok or type(tbl) ~= "table" then return fail("namespace "..tostring(root).." is not a table") end
	local names = {}
	for k, v in pairs(tbl) do names[#names + 1] = tostring(k)..":"..type(v) end
	if table and table.sort then table.sort(names) end
	return {ns = root, members = names}
end

-- Compares an engine value with expected ones using the engine's own isequal (works for userdata ids whose
-- tostring() is a placeholder). {fn="Player.GetCurrentLoadoutId", args=[], expected=[25772, 26331]}
OPS.equals = function(a)
	local res = call_path(a.fn, a.args)
	if is_fail(res) then return res end
	local value = res[1]
	if a.path ~= nil then
		if type(a.path) ~= "string" or #a.path == 0 or #a.path > 128 then return fail("invalid identity path") end
		local segments = {}
		for segment in S.gmatch(a.path, "[^.]+") do
			if not S.find(segment, "^[%a_][%w_]*$") or #segments >= 8 then return fail("invalid identity path") end
			segments[#segments + 1] = segment
		end
		if table.concat(segments, ".") ~= a.path then return fail("invalid identity path") end
		for _, segment in ipairs(segments) do
			-- Only plain table fields; never invoke code or index a native userdata.
			if type(value) ~= "table" then return fail("identity path is not a table at "..segment) end
			value = rawget(value, segment)
			if value == nil then return fail("missing identity path field "..segment) end
		end
		local identityType = type(value)
		-- This build reports native engine identifiers as type "{entity}".
		if identityType ~= "userdata" and identityType ~= "{entity}" and identityType ~= "number" and identityType ~= "string" then return fail("identity path does not select an identifier (type "..identityType..")") end
	end
	local out = {value = sanitize(value, 2, {}), matches = {}}
	for _, e in ipairs(a.expected or {}) do
		local same, method = false, "textual"
		local engineAttempted, engineResult, engineError = false, false, false
		if isequal then
			engineAttempted = true
			local ok, r = try(isequal, value, e)
			engineError = not ok
			same = ok and r and true or false
			if same then method = "engine" else
				ok, r = try(isequal, value, tostring(e))
				engineError = engineError or not ok
				same = ok and r and true or false
				if same then method = "engine_string" end
			end
			engineResult = same
		end
		if not same then same = tostring(value) == tostring(e) end
		out.matches[#out.matches + 1] = {expected = e, equal = same, method = method,
			engine_attempted = engineAttempted, engine_result = engineResult, engine_error = engineError}
		if same then out.match = e end
	end
	return out
end

-- Uses an item / ability module the way the HUD does (Player.ActivateTech(nil, item)). With slot=N instead,
-- uses what is in ability slot N of the current frame (Player.GetAbilities()["action"..N]).
OPS.activate = function(a)
	local item, from = a.item, "item"
	if item == nil and a.slot then
		local ok, abilities = try(Player.GetAbilities)
		local entry = nil
		if ok and type(abilities) == "table" then
			local slotted = type(abilities.slotted) == "table" and abilities.slotted or nil
			entry = abilities["action"..tostring(a.slot)] or abilities[tonumber(a.slot)] or abilities[tostring(a.slot)]
				or (slotted and (slotted[tostring(a.slot)] or slotted[tonumber(a.slot)]))
			if type(entry) ~= "table" and slotted then return fail("no ability in slot "..tostring(a.slot)) end
			if type(entry) ~= "table" then
				-- other builds: a list/map of ability tables (or a "slotted" sub-table); take the Nth one by key order
				local src = type(abilities.slotted) == "table" and abilities.slotted or abilities
				local found = {}
				for k, v in pairs(src) do
					if type(v) == "table" and (v.abilityId or v.itemTypeId or v.item_sdb_id) then found[#found + 1] = {k = tostring(k), v = v} end
				end
				if table and table.sort then table.sort(found, function(x, y) return x.k < y.k end) end
				entry = found[tonumber(a.slot) or 0] and found[tonumber(a.slot)].v or nil
			end
		end
		if type(entry) ~= "table" then
			local keys = ""
			if ok and type(abilities) == "table" then for k, v in pairs(abilities) do keys = keys..tostring(k)..":"..type(v).." " end end
			return fail("no ability in slot "..tostring(a.slot).." (GetAbilities keys: "..keys..")")
		end
		item = entry.itemTypeId or entry.item_sdb_id or entry.itemId or entry.abilityId
		from = "slot "..tostring(a.slot)
	end
	if item == nil then return fail("activate needs 'item' or 'slot'") end
	if not (Player and Player.ActivateTech) then return fail("Player.ActivateTech not available") end
	local ok, err = try(Player.ActivateTech, nil, item)
	if not ok then return fail("ActivateTech("..tostring(item).."): "..tostring(err)) end
	return {activated = sanitize(item, 1, {}), from = from}
end

-- Interacts with an entity (terminal, vendor, battleframe station...) through the client's own interaction
-- API, as the Interact key would. Tries the APIs this build may expose and reports which one worked.
OPS.interact = function(a)
	local target = a.entity
	if target == nil then
		local ok, id = try(function() return Player.GetInteracteeInfo and Player.GetInteracteeInfo() end)
		if ok then target = id end
	end
	local tried = {}
	local names = {"BeginInteraction", "Interact", "StartInteraction", "UseInteractive"}
	if type(a.api) == "string" and a.api ~= "" then names = {a.api} end
	for _, name in ipairs(names) do
		local fn = Player and Player[name]
		if type(fn) == "function" then
			local ok, r = try(fn, target)
			tried[#tried + 1] = name..(ok and ":ok" or ":"..tostring(r))
			if ok then return {interacted = sanitize(target, 1, {}), api = "Player."..name, result = sanitize(r, 2, {}), tried = tried} end
		else
			tried[#tried + 1] = name..":missing"
		end
	end
	local text = ""
	for i, t in ipairs(tried) do text = text..(i > 1 and ", " or "")..t end
	return fail("no interaction API worked: "..text)
end

-- Equips a loadout with the client's own id object (a userdata that JSON cannot carry): finds the entry of
-- Player.GetLoadoutList() whose name or id matches {loadout=25772}, then calls Player.EquipLoadout(entry.id).
OPS.equip_loadout = function(a)
	if not (Player and Player.GetLoadoutList and Player.EquipLoadout) then return fail("loadout API not available") end
	local want = tostring(a.loadout)
	local okw, world = try(function() return Player.GetWorldType and Player.GetWorldType() end)
	local ok, list = try(Player.GetLoadoutList, okw and world or nil)
	if not ok or type(list) ~= "table" then ok, list = try(Player.GetLoadoutList) end
	if not ok or type(list) ~= "table" then return fail("GetLoadoutList failed") end
	local names = ""
	for _, entry in pairs(list) do
		if type(entry) == "table" then
			local same = (entry.name == "Loadout "..want) or (tostring(entry.id) == want)
			if not same and isequal then
				local okq, r = try(isequal, entry.id, a.loadout)
				same = okq and r and true or false
			end
			if same then
				local tries = {}
				for _, arg in ipairs({entry.id, entry.item_guid}) do
					if arg ~= nil then
						local oke, err = try(Player.EquipLoadout, arg)
						tries[#tries + 1] = oke and "ok" or tostring(err)
						if oke then return {equipped = want, name = entry.name, archtype = entry.archtype, tries = tries} end
					end
				end
				return fail("EquipLoadout refused "..want..": "..tostring(tries[1]))
			end
			names = names..tostring(entry.name)..", "
		end
	end
	return fail("no loadout "..want.." in GetLoadoutList ("..names..")")
end

OPS.end_interaction = function()
	if Player and Player.EndInteraction then local ok, err = try(Player.EndInteraction); if not ok then return fail(err) end end
	return true
end

OPS.call = function(a)
	local res = call_path(a.fn, a.args)
	if is_fail(res) then return res end
	return packed_to_array(res)
end

-- {name=<character name>, calls?=[fn,...]} -> what THIS client sees of another entity (multiplayer QA).
-- Entity ids are userdata the hub cannot carry, so the lookup and every query run here on the same id.
OPS.remote = function(a)
	local id = Game.GetTargetIdByName(a.name)
	if not id then return {found = false, name = a.name} end
	local out = {found = true, name = a.name, id = sanitize(id, 1, {})}
	local fns = a.calls or {"GetTargetInfo", "GetTargetVitals", "GetTargetCharacterInfo", "GetTargetStatus", "GetTargetBounds", "IsTargetAvailable"}
	for _, fn in ipairs(fns) do
		local f = Game[fn]
		if f then
			if HAS_PCALL then
				local ok, r = pcall(f, id)
				out[fn] = ok and sanitize(r, 4, {}) or {__error = tostring(r)}
			else
				out[fn] = sanitize(f(id), 4, {})
			end
		end
	end
	return out
end

-- {calls=[{fn=..., args=[...]}, ...]} -> [{ok, value|error}] (each call isolated when pcall exists)
OPS.calls = function(a, cmd)
	local list = args_list(a.calls)
	local tasks = {}
	for i, c in ipairs(list) do
		tasks[i] = {key = i, fn = function()
			local res = call_path(c.fn, c.args)
			if is_fail(res) then return {ok = false, error = res.__fail} end
			return {ok = true, value = packed_to_array(res)}
		end}
	end
	isolated_batch(tasks, function(results)
		local out = {}
		for i = 1, #list do
			local r = results[i]
			if type(r) == "table" and r.__error then r = {ok = false, error = r.__error} end
			out[i] = r
		end
		PINTestDrive.Finish(cmd.id, true, out)
	end)
	return ASYNC
end

OPS.snapshot = function(a, cmd)
	local sections = DEFAULT_SNAPSHOT
	if a and a.sections then sections = args_list(a.sections) end
	local tasks = {}
	for _, name in ipairs(sections) do
		local fn = SNAPSHOT_SECTIONS[name] or function() return {__error = "unknown section"} end
		table.insert(tasks, {key = name, fn = fn})
	end
	local t0 = now_ms()
	isolated_batch(tasks, function(results)
		results.client_ms = t0
		results.uiset = TD.uiset
		PINTestDrive.Finish(cmd.id, true, results)
	end)
	return ASYNC
end

OPS.keybindings = function(a)
	local cats = (a and a.categories) and args_list(a.categories) or {"Movement", "Combat", "Social", "Interface", "Vehicle", "ScopeMode"}
	local out = {modifier = safe_get(System.GetModifierKey)}
	for _, c in ipairs(cats) do
		out[c] = safe_get(System.GetKeyBindings, c, (a and a.defaults) and true or false)
	end
	return out
end

-- {category, action, keycode, alt=false, index=1}
OPS.bind_key = function(a)
	-- An unknown action or a nil keycode made the client create an empty binding instead of binding anything.
	if type(a) ~= "table" or type(a.category) ~= "string" or type(a.action) ~= "string" then
		return fail("bind_key requires category and action strings")
	end
	local keycode = tonumber(a.keycode or a.key)
	if not keycode or keycode < 0 or keycode ~= math.floor(keycode) then
		return fail("bind_key requires a numeric keycode (0 unbinds)")
	end
	local index = tonumber(a.index) or 1
	local ok, binds = try(System.GetKeyBindings, a.category, false)
	if not ok or type(binds) ~= "table" then return fail("unknown keybinding category " .. a.category) end
	if type(binds[a.action]) ~= "table" then return fail("unknown action " .. a.action .. " in category " .. a.category) end
	if binds[a.action][index] == nil then return fail("action " .. a.action .. " has no binding slot " .. index) end
	System.BindKey(a.category, a.action, keycode, a.alt and true or false, index)
	System.ApplyKeyBindings()
	local after = safe_get(System.GetKeyBindings, a.category, false)
	return {category = a.category, action = a.action, index = index, binding = type(after) == "table" and after[a.action] or after}
end

OPS.slash = function(a) Game.SlashCommand(a.text); return true end
OPS.chat = function(a) Chat.SendChannelText(a.channel or "say", a.text); return true end
OPS.console = function(a)
	if not runtime_apis().console then
		return fail("System.BufferCommand is not available in this UI sandbox; native console commands are unsupported")
	end
	if not a or type(a.command) ~= "string" or a.command == "" then return fail("console requires a nonempty command string") end
	System.BufferCommand(a.command)
	return true
end
OPS.screenshot = function(a)
	if not runtime_apis().support_screenshot then return fail("System.TakeScreenshot is not available in this UI sandbox") end
	local width, height = a and tonumber(a.width), a and tonumber(a.height)
	if not width or not height or width ~= width or height ~= height or width < 1 or height < 1 or width > 16384 or height > 16384 then
		return fail("support screenshot requires positive dimensions up to 16384")
	end
	System.TakeScreenshot(width, height)
	return {request_submitted = true, output = "ON_SUPPORT_SCREENSHOT", file_output_guaranteed = false}
end
OPS.ui_event = function(a) Component.GenerateEvent(a.name, a.args or {}); return true end
OPS.post_message = function(a) Component.PostMessage(a.target, a.message, a.data); return true end
OPS.reload_ui = function() callback(function() System.ReloadUI() end, nil, 0.2); return true end

OPS.eval = function(a)
	if not HAS_LOADSTRING then return fail("loadstring is not available in this client sandbox") end
	local fn, err = loadstring(a.code, "testdrive_eval")
	if not fn then return fail(err) end
	return packed_to_array(pack(fn()))
end

-- {events=[...], mode="add"|"remove"|"only"|"all", coalesce=[...], uncoalesce=[...]}
OPS.subscribe = function(a)
	local mode = a.mode or "add"
	local names = args_list(a.events)
	if mode == "all" then
		TD.eventMode = "all"; TD.eventOnly = {}
	elseif mode == "only" then
		TD.eventMode = "only"; TD.eventOnly = {}
		for _, n in ipairs(names) do TD.eventOnly[n] = true end
	elseif mode == "remove" then
		for _, n in ipairs(names) do TD.eventOff[n] = true end
	else
		for _, n in ipairs(names) do TD.eventOff[n] = nil; if TD.eventMode == "only" then TD.eventOnly[n] = true end end
	end
	for _, n in ipairs(args_list(a.coalesce)) do TD.coalesce[n] = true end
	for _, n in ipairs(args_list(a.uncoalesce)) do TD.coalesce[n] = nil end
	return {mode = TD.eventMode}
end

OPS.config = function(a)
	if a.wait_ms then TD.waitMs = math.max(0, tonumber(a.wait_ms)) end
	if a.poll_s then TD.pollDelay = math.max(0.01, tonumber(a.poll_s)) end
	if a.max_events then TD.maxEvents = math.max(10, tonumber(a.max_events)) end
	if a.degraded ~= nil then TD.degraded = a.degraded and true or false end
	return {wait_ms = TD.waitMs, poll_s = TD.pollDelay, max_events = TD.maxEvents, degraded = TD.degraded}
end

-- async: {name="ON_PLAYER_READY", match={k=v}, timeout_s=30} -> event args
OPS.wait_event = function(a, cmd)
	table.insert(TD.waiters, {id = cmd.id, name = a.name, match = a.match, deadline = now_ms() + (tonumber(a.timeout_s) or 30) * 1000})
	return ASYNC
end

-- async: {seconds=1.5} -> resolves later (useful to sequence client-side without a round trip)
OPS.sleep = function(a, cmd)
	callback(function() PINTestDrive.Finish(cmd.id, true, {slept = a.seconds}) end, nil, math.max(0.001, tonumber(a.seconds) or 0))
	return ASYNC
end

-- {action="AbilityOne", hold_s=0.2}: presses a bound action like the player would (console +action / -action).
OPS.press = function(a, cmd)
	if type(a.action) ~= "string" or a.action == "" then return fail("press needs 'action' (see the keybindings op)") end
	if not (System and System.BufferCommand) then
		return fail("System.BufferCommand is not available in this UI sandbox; press through the server console (hub players/<sel>/console '+action')")
	end
	System.BufferCommand("+"..a.action)
	callback(function()
		System.BufferCommand("-"..a.action)
		PINTestDrive.Finish(cmd.id, true, {pressed = a.action})
	end, nil, math.max(0.02, tonumber(a.hold_s) or 0.15))
	return ASYNC
end

-- Live watch for a debugging AI: {sections=[...], every_s=1} pushes a client snapshot as event PINTD_WATCH every
-- every_s seconds into the shared timeline; {stop=true} stops it.
TD.watch = nil
local function watch_tick()
	local w = TD.watch
	if not w or not TD.active then return end
	local tasks = {}
	for _, name in ipairs(w.sections) do
		table.insert(tasks, {key = name, fn = SNAPSHOT_SECTIONS[name] or function() return {__error = "unknown section"} end})
	end
	isolated_batch(tasks, function(results)
		if TD.watch ~= w then return end
		w.n = w.n + 1
		TD.eventSeq = TD.eventSeq + 1
		table.insert(TD.events, {name = "PINTD_WATCH", args = sanitize(results, MAX_DEPTH, {}), t = now_ms(), n = w.n, s = TD.eventSeq})
		PINTestDrive.Kick(0.001)
		callback(watch_tick, nil, w.every)
	end)
end
OPS.watch = function(a)
	if a.stop then TD.watch = nil return {watching = false} end
	local sections = (a.sections and args_list(a.sections)) or {"position", "vitals", "target", "weapons"}
	TD.watch = {sections = sections, every = math.max(0.2, tonumber(a.every_s) or 1), n = 0}
	callback(watch_tick, nil, 0.01)
	return {watching = true, sections = sections, every_s = TD.watch.every}
end

PINTestDrive.OPS = OPS
PINTestDrive.SNAPSHOT_SECTIONS = SNAPSHOT_SECTIONS

-- ------------------------------------------
-- execution
-- ------------------------------------------
function PINTestDrive.Finish(id, ok, value, err)
	local r = TD.running[id]
	if not r then return end
	TD.running[id] = nil
	local entry = {id = id, ok = ok and true or false, t = now_ms()}
	if r then entry.dur = entry.t - r.t0; entry.op = r.op end
	if ok then entry.value = sanitize(value, MAX_DEPTH, {}) else entry.error = tostring(err or value) end
	table.insert(TD.results, entry)
	PINTestDrive.Kick(0.001)
end

local function run_command(cmd)
	local handler = OPS[cmd.op]
	TD.running[cmd.id] = TD.running[cmd.id] or {op = cmd.op, t0 = now_ms()}
	TD.running[cmd.id].isolated = nil
	if not handler then
		PINTestDrive.Finish(cmd.id, false, nil, "unknown op '"..tostring(cmd.op).."'")
		return
	end
	local args = cmd.args
	if type(args) ~= "table" then args = {} end
	local ok, value = try(handler, args, cmd)
	if not ok then
		PINTestDrive.Finish(cmd.id, false, nil, value)
	elseif value == ASYNC then
		if TD.running[cmd.id] then TD.running[cmd.id].async = true end
	elseif is_fail(value) then
		PINTestDrive.Finish(cmd.id, false, nil, value.__fail)
	else
		PINTestDrive.Finish(cmd.id, true, value)
	end
end

local function execute(cmd)
	if type(cmd) ~= "table" or not cmd.id then return end
	if HAS_PCALL then
		run_command(cmd)
	else
		-- Isolate: an error aborts only this callback; the watchdog reports it.
		TD.running[cmd.id] = {op = cmd.op, t0 = now_ms(), isolated = true}
		callback(function() run_command(cmd) end, nil, 0.001)
	end
end

local function watchdog()
	local t = now_ms()
	for id, r in pairs(TD.running) do
		if not r.async and t - r.t0 > 2000 then
			PINTestDrive.Finish(id, false, nil, "lua error while running '"..tostring(r.op).."' (see console.log)")
		end
	end
	for i = #TD.waiters, 1, -1 do
		local w = TD.waiters[i]
		if t > w.deadline then
			table.remove(TD.waiters, i)
			PINTestDrive.Finish(w.id, false, nil, "timeout waiting for "..tostring(w.name))
		end
	end
end

-- ------------------------------------------
-- events
-- ------------------------------------------
local function event_matches(w, name, args)
	if w.name ~= name then return false end
	if type(w.match) ~= "table" then return true end
	for k, v in pairs(w.match) do
		if type(args) ~= "table" or tostring(args[k]) ~= tostring(v) then return false end
	end
	return true
end

function PINTestDrive.OnEvent(args)
	if not TD.active then return end
	local name = (type(args) == "table" and args.event) or "?"
	-- The engine hands event names to handlers in lower case (args.event = "on_health_changed"); the XML,
	-- the filters and the orchestrator use the canonical upper-case names.
	if type(name) == "string" then name = to_upper(name) end
	if name == "ON_COMPONENT_UNLOAD" then
		-- Stop before the UI state goes away: no new request, no pending timer.
		TD.active = false
		if TD.kickHandle and cancel_callback then cancel_callback(TD.kickHandle) end
		TD.kickHandle = nil
		return
	end
	if name == "ON_DEBUG_EVAL" and type(args) == "table" and args.value == "pintd_wake" then
		PINTestDrive.Kick(0.001)
	end

	for i = #TD.waiters, 1, -1 do
		local w = TD.waiters[i]
		if event_matches(w, name, args) then
			table.remove(TD.waiters, i)
			PINTestDrive.Finish(w.id, true, {event = name, args = args, client_ms = now_ms()})
		end
	end

	if TD.eventOff[name] then return end
	if TD.eventMode == "only" and not TD.eventOnly[name] then return end

	TD.eventSeq = TD.eventSeq + 1
	local entry = {name = name, args = sanitize(args, 4, {}), t = now_ms(), n = 1, s = TD.eventSeq}
	if TD.coalesce[name] and TD.coalesced[name] and TD.events[TD.coalesced[name]] then
		local prev = TD.events[TD.coalesced[name]]
		entry.n = (prev.n or 1) + 1
		TD.events[TD.coalesced[name]] = entry
		return
	end
	if #TD.events >= TD.maxEvents then
		table.remove(TD.events, 1)
		TD.droppedEvents = TD.droppedEvents + 1
		TD.coalesced = {}
		for i, e in ipairs(TD.events) do if TD.coalesce[e.name] then TD.coalesced[e.name] = i end end
	end
	table.insert(TD.events, entry)
	if TD.coalesce[name] then TD.coalesced[name] = #TD.events end
	PINTestDrive.Kick(0.05)
end

-- ------------------------------------------
-- sync loop
-- ------------------------------------------
local function agent_info()
	local info = {id = TD.id, uiset = TD.uiset, version = VERSION, client_ms = now_ms(), syncs = TD.syncs,
		failures = TD.failures, degraded = TD.degraded, dropped_events = TD.droppedEvents, has_pcall = HAS_PCALL,
		loaded_ms = TD.loadedAt, runtime_apis = runtime_apis()}
	if TD.uiset == "MainUI" then
		local ok, id = try(Player.GetCharacterId)
		if ok and id then info.char_guid = tostring(id) end
		local ok2, name = try(Player.GetInfo)
		if ok2 and type(name) == "string" then info.char_name = name end
		local ok3, z = try(Game.GetZoneId)
		if ok3 then info.zone = sanitize(z, 1, {}) end
		local ok4, ready = try(Player.IsReady)
		if ok4 then info.ready = ready and true or false end
	end
	return info
end

local function requeue(sent)
	if not sent then return end
	for i = #sent.results, 1, -1 do table.insert(TD.results, 1, sent.results[i]) end
	for i = #sent.events, 1, -1 do table.insert(TD.events, 1, sent.events[i]) end
	TD.coalesced = {}
end

local OnSync -- forward

local function sync()
	TD.kickHandle = nil
	TD.kickAt = nil
	if not TD.active then return end
	watchdog()
	if TD.inflight then
		if now_ms() - TD.inflightSince > 30000 then
			-- the engine never called us back: give up on that request
			tdlog("sync watchdog: dropping stuck request")
			TD.inflight = false
			requeue(TD.sent)
			TD.sent = nil
		else
			return
		end
	end

	local results, events, logs = TD.results, TD.events, TD.logs
	TD.results, TD.events, TD.logs, TD.coalesced = {}, {}, {}, {}
	TD.sent = {results = results, events = events}
	TD.seq = TD.seq + 1
	local hold = (TD.degraded or TD.uiset == "LoginUI") and 0 or TD.waitMs
	if #results > 0 or #events > 0 then hold = 0 end
	local body = {agent = agent_info(), results = results, events = events, logs = logs, wait_ms = hold, max = 20}
	local url = TD.base.."/agent/sync?token="..TD.token.."&agent="..TD.id.."&n="..TD.seq
	TD.inflight = true
	TD.inflightSince = now_ms()
	local issued = HTTP.IssueRequest(url, "POST", body, OnSync)
	if not issued then
		TD.inflight = false
		requeue(TD.sent)
		TD.sent = nil
		TD.failures = TD.failures + 1
		PINTestDrive.Kick(1.0)
	end
end

OnSync = function(resp, err)
	TD.inflight = false
	local elapsed = now_ms() - TD.inflightSince
	if err or type(resp) ~= "table" then
		TD.failures = TD.failures + 1
		requeue(TD.sent)
		TD.sent = nil
		-- A long-poll that failed after a while: the client HTTP stack may time out held requests.
		if not TD.degraded and elapsed > 800 and TD.failures >= 2 then
			TD.degraded = true
			tdlog("long-poll failing, switching to short polling")
		end
		PINTestDrive.Kick(math.min(5, 0.25 * TD.failures))
		return
	end
	TD.sent = nil
	TD.syncs = TD.syncs + 1
	TD.lastSyncOk = now_ms()
	TD.failures = 0
	local cmds = args_list(resp.commands)
	for _, cmd in ipairs(cmds) do
		execute(cmd)
	end
	if #cmds > 0 or #TD.results > 0 or #TD.events > 0 then
		PINTestDrive.Kick(0.001)
	else
		PINTestDrive.Kick(TD.degraded and math.max(TD.pollDelay, 0.1) or TD.pollDelay)
	end
end

-- Schedules a sync in `delay` seconds; an earlier request replaces a later pending one.
function PINTestDrive.Kick(delay)
	if not TD.active then return end
	delay = math.max(0.001, delay or 0.001)
	local at = now_ms() + delay * 1000
	if TD.kickHandle then
		if TD.kickAt and TD.kickAt <= at then return end
		if cancel_callback then cancel_callback(TD.kickHandle) else return end
	end
	TD.kickAt = at
	TD.kickHandle = callback(sync, nil, delay)
end

-- ------------------------------------------
-- activation
-- ------------------------------------------
local function make_id()
	local existing = System.GetCvar and System.GetCvar("pintd.session")
	if type(existing) ~= "string" or existing == "" or existing == "nil" then
		existing = tostring(math.floor(now_ms())).."-"..tostring(math.random(100000, 999999))
		if System.SetCvar then System.SetCvar("pintd.session", existing, false) end
	end
	return existing
end

-- Returns hub base url and token from the command line (--testdrive=<url|1> --testdrive_token=<token>).
function PINTestDrive.ResolveConfig()
	local arg = System.GetArg and System.GetArg("testdrive")
	local dashed = System.GetArg and System.GetArg("-testdrive")
	tdlog("stage=resolve getarg="..tostring(type(System.GetArg) == "function").." testdrive_present="..tostring(arg ~= nil and arg ~= "").." dashed_present="..tostring(dashed ~= nil and dashed ~= ""))
	if not arg or arg == "" or arg == "0" or arg == "false" then return nil end
	local base = tostring(arg)
	if base == "1" or base == "true" then base = "http://127.0.0.1:4499" end
	if not S.find(base, "^https?://") then base = "http://"..base end
	base = S.gsub(base, "/+$", "")
	if not S.find(base, "/testdrive/v1$") then base = base.."/testdrive/v1" end
	local token = System.GetArg("testdrive_token") or ""
	return base, tostring(token)
end

function PINTestDrive.Init(uiset)
	TD.uiset = uiset or "?"
	tdlog("stage=init uiset="..TD.uiset.." math="..tostring(type(math) == "table").." unicode="..tostring(type(unicode) == "table").." table="..tostring(type(table) == "table").." http="..tostring(type(HTTP) == "table"))
	local base, token = PINTestDrive.ResolveConfig()
	if not base then
		return false
	end
	-- LoginUI is torn down when the client enters a zone; an HTTP request still in flight at that moment calls back
	-- into a destroyed Lua state and the client dies (assert at :147, access violation). The login agent is
	-- therefore off unless --testdrive_login 1 is given, and then it never holds a long-poll.
	if TD.uiset == "LoginUI" then
		local login = System.GetArg and System.GetArg("testdrive_login")
		if not login or login == "" or login == "0" or login == "false" then
			tdlog("LoginUI agent disabled (pass --testdrive_login 1 to drive the login screen)")
			return false
		end
		TD.waitMs = 0
		TD.pollDelay = 0.5
	end
	TD.base, TD.token = base, token
	TD.id = make_id().."-"..TD.uiset
	TD.loadedAt = now_ms()   -- changes on every UI load: lets the orchestrator detect a reload
	TD.active = true
	tdlog("active ("..TD.uiset..") hub="..base.." pcall="..tostring(HAS_PCALL))
	PINTestDrive.Kick(0.001)
	return true
end

function PINTestDrive.IsActive() return TD.active end
PINTestDrive._TD = TD -- exposed for the offline harness
