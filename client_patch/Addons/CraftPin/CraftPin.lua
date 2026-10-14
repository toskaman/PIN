-- ------------------------------------------------------------------
-- CraftPin - pins a single MPU nanoprint onto the main game HUD.
--
-- Independent, always-loaded HUD addon, same idiom this client's own real third-party HUD
-- trackers use (ARESTracker/xLootTracker: HUDFrame, no Sinvironment/PanelManager involvement -
-- visible over normal gameplay, not just inside the crafting terminal). MPU.lua posts the
-- pinned nanoprint's static data here as a plain delimited string when the player clicks PIN
-- (components in this client only exchange strings across PostMessage - see the note in
-- MPU.lua above EncodePin). From then on this addon polls the same small /nanoprinter/state
-- endpoint MPU itself polls, independently, so the HUD widget stays live even while the
-- nanoprinter panel is closed.
-- ------------------------------------------------------------------

require "table"
require "string" -- PIN 2026-09-28: string.* is used at load time; Firefall only exposes it when required
require "math"
require "lib/lib_Callback2"
require "lib/lib_WebCache"

local FRAME = Component.GetFrame("Main")
local W = {}

local c_RefreshSeconds  = 5
local c_QueueSlotCount  = 2   -- matches MPU.lua's BuildQueueRows(): the printer has exactly
                              -- 2 manufacturing queue slots, so "a slot is free" means fewer
                              -- than 2 jobs are currently queued.
local c_MaxMissingRows  = 4
local c_SettingKey      = "PinnedCraft"
local FS                = string.char(30)  -- field separator for the pin payload; a raw
                                            -- control byte an item/ingredient name will never
                                            -- contain, so no escaping is needed.

local g_Url, g_ActionUrl
local g_State
local g_Pinned                      -- decoded pinned entry, or nil
local g_RefreshCB
local g_Working = false             -- true while this widget's own Build POST is in flight
local g_Owned = {}

local lf = {}

-- ------------------------------------------------------------------
-- Pin payload encode/decode - kept byte-for-byte identical to the copy in MPU.lua, which is
-- the only other thing that ever writes this format.
-- ------------------------------------------------------------------
local function Split(str, sep)
	local out = {}
	if not str or str == "" then return out end
	local start = 1
	while true do
		local i = string.find(str, sep, start, true)
		if not i then
			table.insert(out, string.sub(str, start))
			break
		end
		table.insert(out, string.sub(str, start, i - 1))
		start = i + 1
	end
	return out
end

local function DecodePin(str)
	local f = Split(str, FS)
	if #f < 9 then return nil end
	local e = {
		mode = f[1],
		id = f[2],
		name = f[3],
		item_type_id = tonumber(f[4]) or 0,
		crystite_cost = tonumber(f[5]) or 0,
		duration_seconds = tonumber(f[6]) or 0,
		required_level = tonumber(f[7]) or 0,
		unlocked = (f[8] == "1"),
		ingredients = {},
	}
	local n = tonumber(f[9]) or 0
	local idx = 10
	for i = 1, n do
		table.insert(e.ingredients, {
			name = f[idx],
			item_type_id = tonumber(f[idx + 1]) or 0,
			need = tonumber(f[idx + 2]) or 0,
			is_resource = (f[idx + 3] == "1"),
			optional = (f[idx + 4] == "1"),
		})
		idx = idx + 5
	end
	return e
end

function lf.PlaySound(name)
	pcall(function()
		if System and System.PlaySound then System.PlaySound(name) end
	end)
end

-- ------------------------------------------------------------------
-- EVENT HANDLERS
-- ------------------------------------------------------------------
function OnComponentLoad()
	W.Icon        = Component.GetWidget("Icon")
	W.ItemName    = Component.GetWidget("ItemName")
	W.UnpinLabel  = Component.GetWidget("UnpinLabel")
	W.MissHeader  = Component.GetWidget("MissHeader")
	W.MissList    = Component.GetWidget("MissList")
	W.StatusLine  = Component.GetWidget("StatusLine")
	W.CraftButton = Component.GetWidget("CraftButton")
	W.CraftText   = Component.GetWidget("CraftText")

	if W.UnpinLabel then W.UnpinLabel:SetText("X") end
	if W.CraftText then W.CraftText:SetText("CRAFT") end
	FRAME:Show(false)

	-- Restore whatever was pinned last session. This addon owns this one setting; MPU never
	-- reads or writes it directly, it only reaches this addon through OnFrameMessage below.
	local ok, saved = pcall(Component.GetSetting, c_SettingKey)
	if ok and type(saved) == "string" and saved ~= "" then
		g_Pinned = DecodePin(saved)
	end

	lf.Redraw()
	warn("CraftPin: component loaded, pinned=" .. tostring(g_Pinned and g_Pinned.name))
end

function OnPlayerReady()
	local host = System.GetOperatorSetting("ingame_host")
	if not host or host == "" then
		host = "http://127.0.0.1:4403"
	end
	g_Url = host .. "/nanoprinter/state"
	g_ActionUrl = host .. "/nanoprinter/action"
	WebCache.Subscribe(g_Url, OnStateResponse, false)
	WebCache.Subscribe(g_ActionUrl, OnActionResponse, false)

	if g_RefreshCB then g_RefreshCB:Release() end
	g_RefreshCB = Callback2.CreateCycle(lf.Poll)
	g_RefreshCB:Run(c_RefreshSeconds)
	lf.Poll()
end

-- MPU posts "pin"/"unpin" here when the player uses its PIN button, and "query_pin" to learn
-- what is currently pinned (e.g. right after opening the panel, so its own button reflects a
-- pin restored from a previous session instead of assuming nothing is pinned).
function OnFrameMessage(args)
	if not args or not args.type then return end
	if args.type == "pin" then
		g_Pinned = DecodePin(args.data)
		pcall(Component.SaveSetting, c_SettingKey, args.data or "")
		g_Working = false
		lf.Poll()
		lf.Redraw()
	elseif args.type == "unpin" then
		g_Pinned = nil
		g_Working = false
		pcall(Component.SaveSetting, c_SettingKey, "")
		lf.Redraw()
	elseif args.type == "query_pin" then
		local key = ""
		if g_Pinned then key = tostring(g_Pinned.mode) .. FS .. tostring(g_Pinned.id) end
		pcall(function() Component.PostMessage("MPU:Main", "pin_state", key) end)
	end
end

function OnUnpinClick()
	if not g_Pinned then return end
	lf.PlaySound("button_press")
	pcall(function()
		Component.PostMessage("MPU:Main", "pin_cleared", tostring(g_Pinned.mode) .. FS .. tostring(g_Pinned.id))
	end)
	g_Pinned = nil
	g_Working = false
	pcall(Component.SaveSetting, c_SettingKey, "")
	lf.Redraw()
end

function OnUnpinHoverEnter()
	if W.UnpinLabel then pcall(function() W.UnpinLabel:SetTextColor("#FFFFFF") end) end
end
function OnUnpinHoverLeave()
	if W.UnpinLabel then pcall(function() W.UnpinLabel:SetTextColor("#8FAAC0") end) end
end

function OnCraftHoverEnter()
	if g_Pinned and lf.Craftable() and lf.FreeSlot() then
		local gloss = W.CraftButton and W.CraftButton:GetChild("Gloss")
		if gloss then gloss:ParamTo("alpha", 0.4, 0.12) end
		lf.PlaySound("rollover")
	end
end
function OnCraftHoverLeave()
	local gloss = W.CraftButton and W.CraftButton:GetChild("Gloss")
	if gloss then gloss:ParamTo("alpha", 0.25, 0.12) end
end

function OnCraftClick()
	if not g_Pinned then return end
	if g_Working then return end
	if not g_Pinned.unlocked then
		W.StatusLine:SetText("Not unlocked yet.")
		return
	end
	if not lf.Craftable() then
		W.StatusLine:SetText("Missing resources.")
		return
	end
	if not lf.FreeSlot() then
		W.StatusLine:SetText("Manufacturing queue is full.")
		return
	end
	lf.PlaySound("button_press")
	g_Working = true
	W.StatusLine:SetText("Working...")
	WebCache.Post(g_ActionUrl, { tab = "Build", id = tostring(g_Pinned.id) })
	Callback2.FireAndForget(lf.Poll, nil, 0.8)
	lf.Redraw()
end

function OnStateResponse(resp, err)
	if err or not resp then
		if g_Pinned then W.StatusLine:SetText("Server unreachable.") end
		return
	end
	g_State = resp
	lf.Redraw()
end

-- WebCache subscribers to the same action URL see every response for it, including ones a
-- click on MPU's own MANUFACTURE button (or a queue-row Claim) triggered - so only react to
-- a response that matches a Build request this widget itself sent for its own pinned id.
function OnActionResponse(resp, err, params)
	if not (params and params.tab == "Build" and g_Pinned and tostring(g_Pinned.id) == tostring(params.id)) then
		return
	end
	g_Working = false
	if err or not resp then
		W.StatusLine:SetText("Server unreachable.")
		return
	end
	W.StatusLine:SetText(resp.message or (resp.success and "Queued." or "Failed."))
	Callback2.FireAndForget(lf.Poll, nil, 0.3)
	lf.Redraw()
end

-- ------------------------------------------------------------------
-- LOCAL FUNCTIONS
-- ------------------------------------------------------------------
function lf.Poll()
	if not g_Pinned or not g_Url then return end
	WebCache.Request(g_Url, true)
end

function lf.Held(itemTypeId)
	if not g_State or not g_State.holdings or not itemTypeId then return 0 end
	local stack = g_State.holdings[tostring(itemTypeId)]
	return (stack and stack.quantity) or 0
end

-- Mirrors MPU.lua's lf.CanAfford/lf.ApplyHoldings: crystite reads from the wallet, a resource-
-- family input never blocks (no single stack backs it), everything else reads holdings.
function lf.MissingList()
	local out = {}
	if not g_Pinned then return out end
	for _, g in ipairs(g_Pinned.ingredients) do
		if not g.optional and not g.is_resource then
			local have
			if g.name == "Crystite" then
				have = (g_State and g_State.crystite) or 0
			else
				have = lf.Held(g.item_type_id)
			end
			local need = g.need or 0
			if have < need then
				table.insert(out, { name = g.name, have = have, need = need })
			end
		end
	end
	return out
end

function lf.Craftable()
	if not g_Pinned or not g_Pinned.unlocked then return false end
	return #lf.MissingList() == 0
end

function lf.FreeSlot()
	local jobs = (g_State and g_State.jobs) or {}
	return #jobs < c_QueueSlotCount
end

function lf.ClearChildren(holder)
	local list = g_Owned[holder]
	if list then
		for _, w in ipairs(list) do Component.RemoveWidget(w) end
	end
	g_Owned[holder] = {}
end

function lf.Own(holder, widget)
	g_Owned[holder] = g_Owned[holder] or {}
	table.insert(g_Owned[holder], widget)
	return widget
end

function lf.Redraw()
	if not g_Pinned then
		FRAME:Show(false)
		return
	end
	FRAME:Show(true)

	W.ItemName:SetText(g_Pinned.name or "")

	local info
	pcall(function() info = Game.GetItemInfoByType(g_Pinned.item_type_id) end)
	if info and info.iconId and W.Icon then
		pcall(function() W.Icon:SetIcon(info.iconId) end)
	end

	local missing = lf.MissingList()
	lf.ClearChildren(W.MissList)
	if not g_Pinned.unlocked then
		W.MissHeader:SetText("NOT YET UNLOCKED")
		pcall(function() W.MissHeader:SetTextColor("MissingText") end)
	elseif #missing == 0 then
		W.MissHeader:SetText("ALL RESOURCES READY")
		pcall(function() W.MissHeader:SetTextColor("ReadyText") end)
	else
		W.MissHeader:SetText("MISSING:")
		pcall(function() W.MissHeader:SetTextColor("MissingText") end)
		local shown = math.min(#missing, c_MaxMissingRows)
		for i = 1, shown do
			local m = missing[i]
			local row = lf.Own(W.MissList, Component.CreateWidget("PinMissRow", W.MissList))
			row:SetDims("left:0; right:100%; top:" .. ((i - 1) * 16) .. "; height:16")
			row:GetChild("Label"):SetText(tostring(m.name) .. ":  " .. tostring(m.have) .. " / " .. tostring(m.need))
		end
		if #missing > shown then
			local row = lf.Own(W.MissList, Component.CreateWidget("PinMissRow", W.MissList))
			row:SetDims("left:0; right:100%; top:" .. (shown * 16) .. "; height:16")
			row:GetChild("Label"):SetText("+" .. (#missing - shown) .. " more")
		end
	end

	if g_Working then
		W.StatusLine:SetText("Working...")
	elseif not g_Pinned.unlocked then
		W.StatusLine:SetText("Locked")
	elseif not lf.FreeSlot() and #missing == 0 then
		W.StatusLine:SetText("Queue full")
	else
		W.StatusLine:SetText("")
	end

	local canCraft = (not g_Working) and lf.Craftable() and lf.FreeSlot()
	local fillTint = canCraft and "BuildGreen" or "#3A3A3A"
	local edgeTint = canCraft and "BuildGreenEdge" or "#5A5A5A"
	W.CraftButton:GetChild("Fill"):SetParam("tint", fillTint)
	for _, name in ipairs({ "Edge", "EdgeB", "EdgeL", "EdgeR" }) do
		local w = W.CraftButton:GetChild(name)
		if w then w:SetParam("tint", edgeTint) end
	end
	W.CraftText:SetText(g_Working and "WORKING..." or "CRAFT")
end
