-- ------------------------------------------------------------------
-- MPU  (molecular printer unit)
--   Classic nanoprinter, rebuilt as a native client component.
--
--   The Sinvironment hub declares the crafting page as
--   PAGES["crafting"] = {zone="default", component="MPU"} and posts "open"/"close"
--   to "MPU:Main"; this component fills that slot, so opening the page activates
--   the real 3D environment and camera around it. zone="default" is the same
--   backdrop "newyou" and "paintshop" use (system/gui/.../Hub/Sinvironment.lua) -
--   it was "zone=nil" (no environment loaded at all) until this pass, which is
--   why the printer used to float on a plain black background.
--
--   Layout, colours and text formats come from the 0.8 reference frames
--   measured at 1920x1080 (build "firefall public beta (beta) 1580r58507");
--   see research/CLASSIC_NANOPRINTER_UI_REFERENCE.md part 4 in the PIN repo.
--
--   Data comes from the PIN server over the in-game web host, using the
--   client's own lib_WebCache, so nothing here invents values.
-- ------------------------------------------------------------------

require "table"
require "math"
require "unicode"
require "lib/lib_Callback2"
require "lib/lib_RowScroller"
require "lib/lib_WebCache"
require "lib/lib_Slash"
require "lib/lib_PanelManager"
require "lib/lib_Tooltip"
require "lib/lib_SinvironmentModel"

-- ------------------------------------------------------------------
-- CONSTANTS
-- ------------------------------------------------------------------
local FRAME = Component.GetFrame("Main")

local W = {}                        -- widget handles, filled on load
local SCROLLER                      -- RowScroller over the nanoprint tree

local c_RowHeight       = 16        -- reference: 16 px line height at 1080p
local c_RefreshSeconds  = 5
local c_BannerText      = "Work In Progress. All nanoprints available for testing."
local c_FilterPlaceholder = "Enter Nanoprint Filter"

-- The catalogue runs to well over a thousand prints. Two limits keep the panel light:
-- how many leaf rows a single category may draw before it asks the player to filter, and
-- how many row widgets are kept alive between renders. Beyond the second, the surplus is
-- destroyed rather than parked, because RowScroller:Reset() does NOT destroy the widgets
-- we hand it - it only unfosters them - so creating fresh ones every render would leak.
local c_MaxRowsPerCategory = 150
local c_MaxRowsTotal       = 400
local c_RowPoolLimit       = 320

-- Order the tree categories the way the reference frames show them.
local c_CategoryOrder = {
	"DNA Processing", "Salvage Modules", "Melt", "Refining Process",
	"Consumables", "Progression", "Thumpers and Scanning",
	"Common Components", "Subcomponents", "Crystite Modules",
	"Weapons", "Abilities", "Cores", "Frames", "Equipment", "Research",
}

-- The hub parks the camera at {0,-4,3.2} looking at {0,0,2.75}; the printed
-- item floats just above that point and the ingredients sit lower, on the ring.
local c_ItemPos       = { x = 0,    y = 0, z = 2.95 }
local c_ItemSize      = 0.55
local c_ItemSpin      = 0.06        -- rotations per second
local c_RingPos       = { x = 0,    y = 0, z = 1.95 }
local c_IngredientZ   = 2.15
local c_IngredientGap = 0.62
local c_IngredientSize= 0.20
local c_IngredientSpin= 0.10

-- Per-plate tints, matching the three coloured ingredient quads in the frames.
local c_PlateTints = {
	{ fill = "#5A1E23", edge = "#DC8282" },
	{ fill = "#19465A", edge = "#78C8EB" },
	{ fill = "#1E5028", edge = "#82DC8C" },
}

-- ------------------------------------------------------------------
-- VARIABLES
-- ------------------------------------------------------------------
local g_Url                         -- PIN state endpoint (small, polled)
local g_CatalogUrl                  -- PIN catalogue endpoint (large, fetched once)
local g_ActionUrl                   -- PIN action endpoint
local g_Catalog                     -- the catalogue, once it has arrived
local g_State                       -- last decoded /nanoprinter/state payload
local g_Selected                    -- selected entry
local g_Open = {}                   -- category name -> expanded
local g_Filter = ""
local g_Plates = {}                 -- ingredient plate widgets
local g_ConsRows = {}
local g_QueueRows = {}
local g_RefreshCB
local g_QueueTickCB                 -- fast local cycle animating the queue between polls
local g_ServerNow = 0               -- server epoch seconds as of the last /nanoprinter/state
local g_PollClientTime = 0          -- System.GetClientTime() at that same moment
local g_Claiming = {}               -- instanceId -> true while a claim is in flight
local g_TreeSignature               -- last drawn tree contents, to avoid needless rebuilds
local g_SelSignature                -- last drawn selection, likewise
local g_Entries                     -- merged catalogue + state, rebuilt only when either changes
local g_EntriesStamp                -- what g_Entries was built from
local g_RowPool = {}                -- TreeRow widgets, reused across renders
local g_RowPoolUsed = 0
local g_LastDropped                 -- how many nameless entries were hidden last render
local g_ItemModel                   -- SinvironmentModel of the printed item
local g_IngModels = {}              -- SinvironmentModel per ingredient
local g_RingSO                      -- platform ring scene object
local g_SceneReady = false
local g_SceneSignature              -- what is currently on the ring, so it is not rebuilt for nothing

local lf = {}                       -- local functions

-- ------------------------------------------------------------------
-- EVENT HANDLERS
-- ------------------------------------------------------------------
function OnComponentLoad()
	W.Banner      = Component.GetWidget("Banner")
	W.Filter      = Component.GetWidget("Filter")
	W.FilterGlow  = Component.GetWidget("FilterGlow")
	W.TreeContent = Component.GetWidget("TreeBox"):GetChild("Content")
	W.QueueContent= Component.GetWidget("QueueBox"):GetChild("Content")
	W.DescContent = Component.GetWidget("DescBox"):GetChild("Content")
	W.ConsContent = Component.GetWidget("ConsBox"):GetChild("Content")
	W.StatsContent= Component.GetWidget("StatsBox"):GetChild("Content")
	W.CompareContent = Component.GetWidget("CompareBox"):GetChild("Content")
	W.TimerText   = Component.GetWidget("TimerText")
	W.BuildText   = Component.GetWidget("BuildText")
	W.BuildButton = Component.GetWidget("BuildButton")
	W.ItemName    = Component.GetWidget("ItemName")
	W.StatusLine  = Component.GetWidget("StatusLine")
	W.Ingredients = Component.GetWidget("Ingredients")
	W.Ring        = Component.GetWidget("PlatformRing")
	W.Wallet1     = Component.GetWidget("Wallet1")
	W.Wallet2     = Component.GetWidget("Wallet2")

	lf.SetHead("NanoHead",    "NANOPRINTS")
	lf.SetHead("QueueHead",   "MANUFACTURING QUEUE")
	lf.SetHead("DescHead",    "DESCRIPTION")
	lf.SetHead("ConsHead",    "CONSTRAINTS")
	lf.SetHead("StatsHead",   "STATS")
	lf.SetHead("CompareHead", "Compare With:")

	W.Banner:SetText(c_BannerText)
	W.Filter:SetText(c_FilterPlaceholder)
	-- The stylesheet colour does not always reach a TextInput's live text, so
	-- set it explicitly; guarded because not every build exposes SetTextColor.
	pcall(function() W.Filter:SetTextColor("FilterText") end)
	W.TimerText:SetText("0H 0M 0S")
	W.BuildText:SetText("MANUFACTURE")
	W.ItemName:SetText("")

	SCROLLER = RowScroller.Create(W.TreeContent)
	SCROLLER:SetSlider(RowScroller.SLIDER_DEFAULT)
	SCROLLER:ShowSlider("auto")
	SCROLLER:SetSpacing(0)
	SCROLLER:SetScrollStep(c_RowHeight * 3)

	lf.BuildQueueRows()

	LIB_SLASH.BindCallback({
		slash_list = "nanoprinter, printer, nano",
		description = "Open the classic nanoprinter",
		func = OnToggle,
	})
	warn("MPU: component loaded")
end

function OnPlayerReady()
	local host = System.GetOperatorSetting("ingame_host")
	if not host or host == "" then
		host = "http://127.0.0.1:4403"
	end
	g_Url        = host .. "/nanoprinter/state"
	g_CatalogUrl = host .. "/nanoprinter/catalog"
	g_ActionUrl  = host .. "/nanoprinter/action"
	WebCache.Subscribe(g_Url, OnStateResponse, false)
	WebCache.Subscribe(g_CatalogUrl, OnCatalogResponse, false)
	WebCache.Subscribe(g_ActionUrl, OnActionResponse, false)
	warn("MPU: state url = " .. tostring(g_Url))
end

function OnToggle()
	if FRAME:IsVisible() then
		lf.Close()
	else
		lf.Open()
	end
end

-- The hub posts {type="default", data="open"/"close"} to MPU:Main when the
-- crafting page is entered or left.
function OnFrameMessage(args)
	if args.data == "open" then
		lf.Open()
	elseif args.data == "close" then
		lf.Close()
	end
end

function OnSinvironmentToggled()
	-- Models become invalid when the Sinvironment shuts down.
	if not lf.SinvironmentActive() then
		lf.ClearScene()
	elseif FRAME:IsVisible() then
		lf.BuildScene()
	end
end

function OnFrameOpen()
	lf.Refresh()
	if g_RefreshCB then g_RefreshCB:Release() end
	g_RefreshCB = Callback2.CreateCycle(lf.Refresh)
	g_RefreshCB:Run(c_RefreshSeconds)

	-- Ticks the manufacturing queue's progress bars and countdowns between the 5s polls
	-- above, so the timer and the fill animation move smoothly instead of snapping once
	-- every poll.
	if g_QueueTickCB then g_QueueTickCB:Release() end
	g_QueueTickCB = Callback2.CreateCycle(lf.TickQueue)
	g_QueueTickCB:Run(0.2)
end

function OnFrameClose()
	if g_RefreshCB then
		g_RefreshCB:Release()
		g_RefreshCB = nil
	end
	if g_QueueTickCB then
		g_QueueTickCB:Release()
		g_QueueTickCB = nil
	end
	lf.ClearScene()
end

function OnEscape()
	lf.Close()
end

function OnFilterChange(args)
	local text = W.Filter:GetText() or ""
	if text == c_FilterPlaceholder then
		text = ""
	end
	if g_Filter == unicode.lower(text) then return end
	g_Filter = unicode.lower(text)
	-- Typing fires this per keystroke, so the tree is only redrawn when the text really
	-- changed, and the right-hand column is left alone: the selection has not moved.
	lf.RenderTree()
end

function OnFilterFocus()
	if W.Filter:GetText() == c_FilterPlaceholder then
		W.Filter:SetText("")
	end
	if W.FilterGlow then W.FilterGlow:ParamTo("alpha", 1, 0.15) end
end

function OnFilterBlur()
	if (W.Filter:GetText() or "") == "" then
		W.Filter:SetText(c_FilterPlaceholder)
	end
	if W.FilterGlow then W.FilterGlow:ParamTo("alpha", 0, 0.15) end
end

function OnBuildClick()
	if not g_Selected or not g_Selected.craftable then return end
	W.StatusLine:SetText("Working...")
	WebCache.Post(g_ActionUrl, { tab = g_Selected.__mode, id = tostring(g_Selected.id) })
	-- OnActionResponse shows the real result (queued / not enough resources / etc.) and
	-- refreshes state as soon as it arrives; this is just a safety net if that response is
	-- ever lost.
	Callback2.FireAndForget(lf.Refresh, nil, 0.8)
end

function OnCatalogResponse(resp, err)
	if err or not resp then
		warn("MPU: catalog request failed: " .. tostring(err))
		return
	end
	g_Catalog = resp
	warn("MPU: catalog ok (" .. tostring(#(resp.build or {})) .. " build, "
		.. tostring(#(resp.research or {})) .. " research)")
	lf.Redraw()
end

function OnStateResponse(resp, err)
	if err or not resp then
		W.StatusLine:SetText("Server unreachable.")
		warn("MPU: state request failed: " .. tostring(err))
		return
	end
	g_State = resp
	g_ServerNow = resp.now or g_ServerNow
	g_PollClientTime = System.GetClientTime()
	lf.Redraw()
end

function lf.Redraw()
	if not g_State then return end
	lf.RenderCommon()

	-- Rebuilding a thousand-row tree on every five-second poll would throw the player's
	-- scroll position away mid-read, so both halves of the panel redraw only when what
	-- they show has actually changed.
	local signature = lf.TreeSignature()
	if signature ~= g_TreeSignature then
		g_TreeSignature = signature
		lf.RenderTree()
	end

	local selSignature = lf.SelectionSignature()
	if selSignature ~= g_SelSignature then
		g_SelSignature = selSignature
		lf.RenderSelection()
	end
end

-- A fingerprint of the tree, built without concatenating a string per entry: at this size
-- that alone was tens of kilobytes of garbage every poll.
function lf.TreeSignature()
	local entries = lf.AllEntries()
	local craftable = 0
	for i = 1, #entries do
		if entries[i].craftable then craftable = craftable + 1 end
	end

	local open = 0
	for head, isOpen in pairs(g_Open) do
		if isOpen then open = open + #head end
	end

	return #entries .. ":" .. craftable .. ":" .. open .. ":" .. g_Filter
		.. ":" .. tostring(g_Selected and g_Selected.id) .. ":" .. tostring(g_Selected and g_Selected.__mode)
end

-- The right-hand column depends on the selection and on the wallet, nothing else.
function lf.SelectionSignature()
	local s = g_Selected
	if not s then return "none" end
	return tostring(s.__mode) .. ":" .. tostring(s.id) .. ":" .. tostring(s.craftable)
		.. ":" .. tostring(g_State and g_State.crystite) .. ":" .. tostring(s.units)
end

-- ------------------------------------------------------------------
-- LOCAL FUNCTIONS
-- ------------------------------------------------------------------
function lf.SetHead(groupId, text)
	local w = Component.GetWidget(groupId)
	if w then
		local label = w:GetChild("Label")
		if label then label:SetText(text) end
	end
end

function lf.SinvironmentActive()
	local ok, active = pcall(function() return Sinvironment.IsActive() end)
	return ok and active == true
end

function lf.Open()
	warn("MPU: opening (sinvironment active = " .. tostring(lf.SinvironmentActive()) .. ")")
	-- Ask the hub for the crafting page: that activates the 3D environment and
	-- sets the camera, then it posts "open" back to this frame.
	if not lf.SinvironmentActive() then
		Component.PostMessage("Sinvironment:main", "activate", "crafting")
	end
	FRAME:Show(true)
	lf.BuildScene()
end

function lf.Close()
	lf.ClearScene()
	FRAME:Show(false)
end

function lf.Refresh()
	-- The catalogue runs to over a thousand prints and never changes while the player stands at
	-- the printer, so it is fetched once per session; only the small state is polled.
	if g_CatalogUrl and not g_Catalog then WebCache.Request(g_CatalogUrl, true) end
	if g_Url then WebCache.Request(g_Url, true) end
end

function lf.FormatNumber(n)
	n = math.floor(tonumber(n) or 0)
	local s = tostring(n)
	local out, count = "", 0
	for i = unicode.len(s), 1, -1 do
		out = unicode.sub(s, i, i) .. out
		count = count + 1
		if count % 3 == 0 and i > 1 then out = "," .. out end
	end
	return out
end

function lf.FormatDuration(sec)
	sec = math.floor(tonumber(sec) or 0)
	local h = math.floor(sec / 3600)
	local m = math.floor((sec % 3600) / 60)
	local s = sec % 60
	return h .. "H " .. m .. "M " .. s .. "S"
end

-- Refining and research are categories inside the single tree: the 0.8 build
-- has no Refine/Build/Research tabs (those belong to the earlier 0.7.1287 screen).
-- The client can name an item the server cannot. Roughly a quarter of the item strings are
-- missing from clientdb.sd2, but Game.GetItemInfoByType is the same call every other panel in
-- the game uses, so whatever it returns is exactly what the player sees elsewhere - including
-- in their own language. Entries the client cannot name either are dropped rather than shown
-- as a blank line.
local g_NameCache = {}   -- item_type_id -> resolved name, or false when the client has none

function lf.ClientItemName(itemTypeId)
	if not itemTypeId or itemTypeId == 0 then return nil end
	local cached = g_NameCache[itemTypeId]
	if cached ~= nil then
		return cached or nil
	end

	if not Game or not Game.GetItemInfoByType then return nil end

	local name
	local ok, info = pcall(Game.GetItemInfoByType, itemTypeId)
	if ok and info and type(info.name) == "string" and info.name ~= "" then
		name = info.name
	end

	g_NameCache[itemTypeId] = name or false
	return name
end

-- The server's name wins where it has one: the refining rows carry the 0.8 variant names, which
-- must not be replaced by whatever retail calls those resource ids today. The client is asked
-- only for the entries the server could not name at all. Returns nil when neither knows it.
function lf.ResolveName(entry)
	if type(entry.name) == "string" and entry.name ~= "" then return entry.name end
	return lf.ClientItemName(entry.item_type_id)
end

-- How much of an item the player is holding, from the small polled state.
function lf.Held(itemTypeId)
	if not g_State or not g_State.holdings or not itemTypeId then return 0 end
	local stack = g_State.holdings[tostring(itemTypeId)]
	return (stack and stack.quantity) or 0
end

-- Can the player pay for this right now? Reads only; the plates are filled in separately,
-- and only for the one entry on screen, so a poll does not touch a thousand ingredient
-- tables. Crystite comes from the wallet, and a resource-family input names a family
-- rather than a stack, so it never blocks the build.
function lf.CanAfford(entry)
	for _, g in ipairs(entry.ingredients or {}) do
		if not g.optional and not g.is_resource then
			local have
			if g.name == "Crystite" then
				have = (g_State and g_State.crystite) or 0
			else
				have = lf.Held(g.item_type_id)
			end
			if have < (g.need or 0) then return false end
		end
	end
	return true
end

-- Fills the "Available" figure on each plate. Called for the selected entry only.
function lf.ApplyHoldings(entry)
	for _, g in ipairs(entry.ingredients or {}) do
		if g.name == "Crystite" then
			g.have = (g_State and g_State.crystite) or 0
		elseif g.is_resource then
			g.have = 0
		else
			g.have = lf.Held(g.item_type_id)
		end
	end
end

-- The merged list is rebuilt only when the catalogue arrives or the polled state changes,
-- never three times per redraw as it used to be.
function lf.AllEntries()
	local stamp = tostring(g_Catalog) .. "/" .. tostring(g_State)
	if g_Entries and g_EntriesStamp == stamp then
		return g_Entries
	end

	local out = {}
	if not g_State then
		g_Entries, g_EntriesStamp = out, stamp
		return out
	end

	local dropped = 0

	local function add(e, mode, head)
		local name = lf.ResolveName(e)
		if not name then
			dropped = dropped + 1
			return
		end
		e.name = name
		e.__mode = mode
		e.__head = head
		if mode ~= "Refine" then
			-- Capture the server's unlock state once. Reading it back out of `craftable`
			-- on a later pass would read the merged value and lose the unlock for good.
			if e.__unlocked == nil then e.__unlocked = e.craftable end
			-- Green means buildable right now, as it did in the open beta: unlocked AND paid for.
			e.craftable = e.__unlocked and lf.CanAfford(e)
		end
		out[#out + 1] = e
	end

	for _, e in ipairs(g_State.refine or {}) do
		add(e, "Refine", "Refining Process")
	end
	for _, e in ipairs((g_Catalog and g_Catalog.build) or {}) do
		add(e, "Build", e.category or "Nanoprints")
	end
	for _, e in ipairs((g_Catalog and g_Catalog.research) or {}) do
		add(e, "Research", "Research")
	end

	if dropped > 0 and dropped ~= g_LastDropped then
		g_LastDropped = dropped
		warn("MPU: " .. dropped .. " entries had no name in the client either; hidden")
	end

	g_Entries, g_EntriesStamp = out, stamp
	return out
end

function lf.CategoryRank(name)
	for i, v in ipairs(c_CategoryOrder) do
		if v == name then return i end
	end
	return 99
end

-- A filter forces every category open; otherwise an explicit toggle wins, and
-- with no toggle a category opens only when it holds the current selection.
function lf.IsOpen(head, holdsSelection)
	if g_Filter ~= "" then return true end
	local explicit = g_Open[head]
	if explicit ~= nil then return explicit end
	return holdsSelection == true
end

function lf.RenderTree()
	if not SCROLLER then return end
	g_TreeSignature = lf.TreeSignature()
	SCROLLER:LockUpdates()
	SCROLLER:Reset()
	-- Reset() hands our row widgets back rather than destroying them, so the pool starts
	-- over from the beginning and every row drawn below reuses one of them.
	g_RowPoolUsed = 0

	local groups, order = {}, {}
	for _, e in ipairs(lf.AllEntries()) do
		if g_Filter == "" or unicode.find(unicode.lower(e.name or ""), g_Filter, 1, true) then
			local head = e.__head
			if not groups[head] then groups[head] = {}; table.insert(order, head) end
			table.insert(groups[head], e)
		end
	end
	table.sort(order, function(a, b)
		local ra, rb = lf.CategoryRank(a), lf.CategoryRank(b)
		if ra ~= rb then return ra < rb end
		return a < b
	end)

	-- A budget for the whole render, not just per category: with every category expanded
	-- the per-category limit alone would still put a thousand widgets on screen.
	local budget = c_MaxRowsTotal

	for _, head in ipairs(order) do
		local list = groups[head]
		local holdsSelection = false
		for _, e in ipairs(list) do
			if g_Selected and e.id == g_Selected.id and e.__mode == g_Selected.__mode then
				holdsSelection = true
			end
		end
		local open = lf.IsOpen(head, holdsSelection)

		if open then
			-- What the cap keeps has to be what is worth seeing: the current selection
			-- first so it never disappears behind the limit, then what can actually be
			-- built right now, then alphabetical.
			table.sort(list, function(a, b)
				local sa = (g_Selected ~= nil and a.id == g_Selected.id and a.__mode == g_Selected.__mode)
				local sb = (g_Selected ~= nil and b.id == g_Selected.id and b.__mode == g_Selected.__mode)
				if sa ~= sb then return sa end
				if (a.craftable and true or false) ~= (b.craftable and true or false) then
					return a.craftable and true or false
				end
				return tostring(a.name) < tostring(b.name)
			end)
		end

		lf.AddRow((open and "- " or "+ ") .. head .. "  (" .. #list .. ")", "#DCDCDC", 2,
			{ is_category = true, head = head, open = open })
		if open then
			-- A category can hold several hundred prints. Drawing them all would cost a
			-- widget each and a scroll bar nobody can aim; the rest is one line away
			-- behind the filter.
			local shown = math.min(#list, c_MaxRowsPerCategory, math.max(budget, 0))
			budget = budget - shown
			for i = 1, shown do
				local e = list[i]
				local selected = (g_Selected ~= nil and e.id == g_Selected.id and e.__mode == g_Selected.__mode)
				local colour = e.craftable and "Craftable" or "NotCraftable"
				lf.AddRow(e.name or "?", colour, 16, { entry = e, selected = selected })
			end
			if #list > shown then
				lf.AddRow("... " .. (#list - shown) .. " more - type in the filter above",
					"#8A8A8A", 16, { is_note = true })
			end
		end
	end

	lf.TrimRowPool()
	SCROLLER:UnlockUpdates()
	SCROLLER:UpdateSize()

	if not g_Selected then
		local entries = lf.AllEntries()
		for _, e in ipairs(entries) do
			if e.craftable then g_Selected = e; break end
		end
		if not g_Selected and entries[1] then g_Selected = entries[1] end
	end
end

-- The RowScroller wraps every row in its own FocusBox and forwards that box's mouse events
-- to the ROW's dispatcher. Binding there is the only reliable route: a FocusBox of our own
-- inside the blueprint sits *under* the scroller's, and looking a widget up in a table by
-- identity fails because each call hands back a fresh Lua wrapper for the same native widget.
--
-- The widgets themselves are pooled. SCROLLER:Reset() unfosters what we gave it but never
-- destroys it, so creating a fresh TreeRow per row per render would grow the client's memory
-- without bound - a thousand widgets abandoned on every click.
function lf.AcquireRow()
	g_RowPoolUsed = g_RowPoolUsed + 1
	local WIDGET = g_RowPool[g_RowPoolUsed]
	if WIDGET and Component.IsWidget(WIDGET) then
		return WIDGET
	end

	WIDGET = Component.CreateWidget("TreeRow", SCROLLER:GetContainer())
	g_RowPool[g_RowPoolUsed] = WIDGET
	return WIDGET
end

-- Keeps the pool from growing past what a busy render needs.
function lf.TrimRowPool()
	for i = #g_RowPool, math.max(g_RowPoolUsed, c_RowPoolLimit) + 1, -1 do
		local WIDGET = g_RowPool[i]
		if WIDGET and Component.IsWidget(WIDGET) then
			Component.RemoveWidget(WIDGET)
		end
		g_RowPool[i] = nil
	end
end

function lf.AddRow(text, colour, indent, info)
	local WIDGET = lf.AcquireRow()
	WIDGET:SetDims("left:0; right:100%; top:0; height:" .. c_RowHeight)
	local label = WIDGET:GetChild("Label")
	label:SetText(text)
	label:SetTextColor(colour)
	label:SetDims("left:" .. indent .. "; right:100%; top:0; bottom:100%")
	local SEL = WIDGET:GetChild("Sel")
	local ACCENT = WIDGET:GetChild("Accent")
	SEL:SetParam("alpha", info.selected and 1 or 0)
	ACCENT:SetParam("alpha", info.selected and 1 or 0)

	local ROW = SCROLLER:AddRow(WIDGET)
	if ROW and ROW.AddHandler and not info.is_note then
		ROW:AddHandler("OnMouseEnter", function()
			if not info.selected then
				SEL:ParamTo("alpha", 0.35, 0.1)
				ACCENT:ParamTo("alpha", 1, 0.1)
			end
			if info.entry then Tooltip.Show(lf.EntryTooltip(info.entry), { width = 230, delay = 0.15 }) end
		end)
		ROW:AddHandler("OnMouseLeave", function()
			if not info.selected then
				SEL:ParamTo("alpha", 0, 0.1)
				ACCENT:ParamTo("alpha", 0, 0.1)
			end
			Tooltip.Show(false)
		end)
		ROW:AddHandler("OnMouseDown", function()
			-- Deferred by one frame: activating rebuilds the tree, which destroys
			-- the very ROW whose dispatcher is running this handler.
			Callback2.FireAndForget(lf.OnRowActivate, info, 0)
		end)
	end
	return WIDGET
end

-- The mouse-following tooltip the rest of the client already uses (lib_Tooltip),
-- shown over a nanoprint row the way the open beta showed one over "Multi Turret":
-- name, category/stage, what it needs, and its cost, all from the static catalogue
-- alone since a tooltip can appear on anything in the tree, not just the selection.
function lf.EntryTooltip(e)
	local lines = { tostring(e.name or "?") }
	lines[#lines + 1] = tostring(e.__head or e.category or "") .. " - Stage " .. tostring(e.stage or 0)
	if e.required_level and e.required_level > 0 then
		lines[#lines + 1] = "Rated for level " .. tostring(e.required_level) .. "."
	end
	local need = {}
	for _, g in ipairs(e.ingredients or {}) do
		need[#need + 1] = tostring(g.name or "?") .. " x" .. lf.FormatNumber(g.need or 0)
	end
	if #need > 0 then
		lines[#lines + 1] = "Requires: " .. table.concat(need, ", ")
	end
	if e.crystite_cost and e.crystite_cost > 0 then
		lines[#lines + 1] = "Crystite: " .. lf.FormatNumber(e.crystite_cost)
			.. "   Time: " .. lf.FormatDuration(e.duration_seconds or 0)
	end
	if e.craftable == false then
		lines[#lines + 1] = "Not craftable yet."
	end
	return table.concat(lines, "\n")
end

function lf.OnRowActivate(info)
	if info.is_note then
		return
	elseif info.is_category then
		-- Toggle against what the row is actually showing, so one click always
		-- flips the visible state whatever the default was.
		g_Open[info.head] = not info.open
		lf.RenderTree()
	elseif info.entry then
		g_Selected = info.entry
		lf.RenderTree()
		g_SelSignature = lf.SelectionSignature()
		lf.RenderSelection()
	end
end

function lf.RenderCommon()
	if not g_State then return end
	W.Wallet2:SetText(lf.FormatNumber(g_State.crystite or 0))
	W.Wallet1:SetText(lf.FormatNumber(g_State.redbeans or 0))
	lf.TickQueue()
end

-- PIN RECONSTRUCTION (nanoprinter bridge): each row shows a real job from the game server -
-- name, a countdown, a fill bar that grows with elapsed time, and turns green and clickable
-- once the craft is ready to collect. Ticked locally at 0.2s (see g_QueueTickCB) so the bar and
-- the countdown move smoothly between the 5s state polls instead of snapping once every poll.
-- PIN RECONSTRUCTION (nanoprinter bridge, timer/claim consistency): the server only confirms
-- `job.ready` once every 5s poll (see c_RefreshSeconds), but the local 0.2s ticker's own elapsed-
-- time estimate reaches 100% sooner than that on every job. Both the fill/timer rendering AND
-- the click handler have to agree on the SAME estimate, or the row can visibly say "Ready - click
-- to collect" while a click on it is silently ignored for up to 5s until the next poll catches
-- up - caught by Tests/ClientPanel/run_mpu_queue_tick_test.py, which clicks a row the instant the
-- local estimate crosses 100% with no server poll in between.
function lf.EstimateJobReady(job, estNow)
	if not job then return false end
	if job.ready then return true end
	estNow = estNow or (g_ServerNow + (System.GetClientTime() - g_PollClientTime))
	local total = math.max(1, job.duration_seconds or 1)
	local elapsed = estNow - (job.started_at or estNow)
	return elapsed >= total
end

function lf.TickQueue()
	if not g_State then return end
	local jobs = g_State.jobs or {}
	local estNow = g_ServerNow + (System.GetClientTime() - g_PollClientTime)

	for i, row in ipairs(g_QueueRows) do
		local job = jobs[i]
		local label = row:GetChild("Label")
		local timer = row:GetChild("Timer")
		local fill = row:GetChild("Fill")

		if not job then
			label:SetText("Empty")
			timer:SetText("")
			fill:SetParam("alpha", 0)
			fill:SetDims("left:0; width:0%; top:0; bottom:100%")
		elseif g_Claiming[job.instance_id] then
			label:SetText(job.name or "Job")
			timer:SetText("Claiming...")
			fill:SetParam("alpha", 0.35)
		else
			local total = math.max(1, job.duration_seconds or 1)
			local elapsed = math.max(0, math.min(total, estNow - (job.started_at or estNow)))
			local frac = elapsed / total
			local ready = lf.EstimateJobReady(job, estNow)

			label:SetText(job.name or "Job")
			fill:SetDims("left:0; width:" .. math.floor(frac * 100) .. "%; top:0; bottom:100%")
			fill:SetParam("tint", ready and "QueueReady" or "QueueFill")
			fill:SetParam("alpha", 0.35)

			if ready then
				timer:SetText("Ready - click to collect")
			else
				timer:SetText(lf.FormatDuration(math.ceil(total - elapsed)))
			end
		end
	end
end

function lf.OnQueueRowClick(i)
	local jobs = g_State and g_State.jobs or {}
	local job = jobs[i]
	if not job then return end
	if g_Claiming[job.instance_id] then return end
	if not lf.EstimateJobReady(job) then return end

	g_Claiming[job.instance_id] = true
	lf.TickQueue()
	W.StatusLine:SetText("Claiming...")
	WebCache.Post(g_ActionUrl, { tab = "Claim", id = tostring(job.instance_id) })
end

-- Response to both the MANUFACTURE button and a queue row claim: both post to g_ActionUrl, and
-- `params` (the table that was POSTed) is how this tells which one just came back.
function OnActionResponse(resp, err, params)
	local claimedId = params and params.tab == "Claim" and tonumber(params.id)
	if claimedId then
		g_Claiming[claimedId] = nil
	end

	if err or not resp then
		W.StatusLine:SetText("Server unreachable.")
		return
	end

	W.StatusLine:SetText(resp.message or (resp.success and "OK" or "Failed."))
	Callback2.FireAndForget(lf.Refresh, nil, 0.3)
end

function OnQueueRow1Click() lf.OnQueueRowClick(1) end
function OnQueueRow2Click() lf.OnQueueRowClick(2) end

function lf.BuildQueueRows()
	g_QueueRows = {}
	for i = 1, 2 do
		local w = Component.CreateWidget("QueueRow", W.QueueContent)
		-- Reference frame: the two queue bars sit at y 652 and 688, 27 px tall.
		w:SetDims("left:2; right:100%-2; top:" .. ((i - 1) * 36) .. "; height:27")
		w:GetChild("Label"):SetText("Empty")
		w:GetChild("HitBox"):BindEvent("OnMouseDown", "OnQueueRow" .. i .. "Click")
		table.insert(g_QueueRows, w)
	end
end

local g_Owned = {}                  -- holder widget -> list of created children

function lf.ClearChildren(holder)
	local list = g_Owned[holder]
	if list then
		for _, w in ipairs(list) do
			Component.RemoveWidget(w)
		end
	end
	g_Owned[holder] = {}
end

function lf.Own(holder, widget)
	g_Owned[holder] = g_Owned[holder] or {}
	table.insert(g_Owned[holder], widget)
	return widget
end

function lf.SetLines(holder, lines)
	-- Description and Stats are plain stacked lines of light grey text.
	lf.ClearChildren(holder)
	for i, line in ipairs(lines) do
		local t = Component.CreateWidget(
			[[<Text dimensions="left:5; right:100%-4; top:0; height:16" style="font:Demi_9; halign:left; valign:center; color:#D5D5D5"/>]],
			holder)
		lf.Own(holder, t)
		t:SetDims("left:5; right:100%-4; top:" .. ((i - 1) * 16 + 3) .. "; height:16")
		t:SetText(line)
	end
end

function lf.SetConstraints(rows)
	lf.ClearChildren(W.ConsContent)
	g_ConsRows = {}
	for i, line in ipairs(rows) do
		local w = lf.Own(W.ConsContent, Component.CreateWidget("ConsRow", W.ConsContent))
		w:SetDims("left:2; right:100%-2; top:" .. ((i - 1) * 34 + 2) .. "; height:30")
		w:GetChild("Label"):SetText(line)
		table.insert(g_ConsRows, w)
	end
end

function lf.RenderSelection()
	local s = g_Selected
	if not s then
		W.ItemName:SetText("")
		lf.ClearChildren(W.Ingredients)
		lf.SetLines(W.DescContent, {})
		lf.SetConstraints({})
		lf.SetLines(W.StatsContent, {})
		return
	end

	W.ItemName:SetText(s.name or "")
	W.TimerText:SetText(lf.FormatDuration(s.duration_seconds or 0))

	if s.__mode == "Refine" then
		lf.SetLines(W.DescContent, {
			"Raw " .. tostring(s.category) .. " resource.",
			"Refine before use in a nanoprint.",
		})
		lf.SetConstraints({
			"MASS: " .. tostring(s.mass) .. " kg",
			"POWER: " .. tostring(s.power) .. " kW",
			"CORES: " .. tostring(s.cores) .. " cores",
		})
		lf.SetLines(W.StatsContent, {
			"QUALITY: " .. tostring(s.quality),
			"PURITY: " .. tostring(s.purity),
			"YIELD: " .. lf.FormatNumber(s.refined_yield or 0),
		})
		W.BuildText:SetText("REFINE")
	elseif s.__mode == "Research" then
		lf.SetLines(W.DescContent, { "Stage " .. tostring(s.stage) .. " nanoprint research." })
		lf.SetConstraints({ "QUALITY CAP: Q" .. tostring(s.quality_cap) })
		lf.SetLines(W.StatsContent, {
			"CRYSTITE: " .. lf.FormatNumber(s.crystite_cost or 0),
			"RESEARCH: " .. lf.FormatNumber(s.research_points or 0),
		})
		W.BuildText:SetText("RESEARCH")
	else
		local lines = {
			tostring(s.name),
			"Stage " .. tostring(s.stage) .. " nanoprint.",
		}
		if s.required_level and s.required_level > 0 then
			lines[#lines + 1] = "Rated for level " .. tostring(s.required_level) .. "."
		end
		if s.derived then
			-- Said plainly rather than hidden: the item is the client's, the cost is not.
			lines[#lines + 1] = "1.7 equipment, costed on the 0.8 curve."
		end
		lf.SetLines(W.DescContent, lines)
		lf.SetConstraints({
			"MASS: " .. tostring(s.mass) .. " kg",
			"POWER: " .. tostring(s.power) .. " kW",
			"CORES: " .. tostring(s.cores) .. " cores",
		})
		lf.SetLines(W.StatsContent, {
			"QUALITY: " .. tostring(s.quality),
			"QUALITY CAP: Q" .. tostring(s.quality_cap),
			"DURABILITY: " .. lf.FormatNumber(s.durability or 0),
			"REPAIR POOL: " .. lf.FormatNumber(s.repair_pool or 0),
		})
		W.BuildText:SetText("MANUFACTURE")
	end

	-- The "Available" figures are filled in here, for the one entry on screen, rather than
	-- across the whole catalogue on every poll.
	lf.ApplyHoldings(s)
	lf.UpdateScene()
	lf.RenderIngredients(s.ingredients or {})

	local fillTint = s.craftable and "BuildGreen" or "#3A3A3A"
	local edgeTint = s.craftable and "BuildGreenEdge" or "#5A5A5A"
	W.BuildButton:GetChild("Fill"):SetParam("tint", fillTint)
	for _, name in ipairs({ "Edge", "EdgeB", "EdgeL", "EdgeR" }) do
		local w = W.BuildButton:GetChild(name)
		if w then w:SetParam("tint", edgeTint) end
	end
end

function lf.RenderIngredients(ings)
	lf.ClearChildren(W.Ingredients)
	g_Plates = {}
	local n = #ings
	if n == 0 then return end

	-- The plates are laid out from the centre outwards, so they have to fit the row or the
	-- outer ones hang off the screen and the whole strip stops looking centred. The plate
	-- is the reference 130 px wide whenever the recipe is small enough to allow it, and
	-- shrinks to fit when a print asks for more ingredients than that leaves room for.
	-- Sized and gapped off the real 0.8 capture (streamable.com/lytez8): four plates sit in
	-- a tight ~430 px cluster with an ~8 px gap between them, not spread wide with 24 px gaps.
	local avail = 430
	local ok, bounds = pcall(function() return W.Ingredients:GetBounds() end)
	if ok and bounds and bounds.width and bounds.width > 0 then
		avail = bounds.width
	end

	local gap = 8
	local plateWidth = math.min(130, math.floor((avail - (n - 1) * gap) / n))
	if plateWidth < 45 then
		gap = 4
		plateWidth = math.max(36, math.floor((avail - (n - 1) * gap) / n))
	end

	local total = n * plateWidth + (n - 1) * gap
	local startX = -total / 2
	for i, g in ipairs(ings) do
		local plate = lf.Own(W.Ingredients, Component.CreateWidget("IngPlate", W.Ingredients))
		local x = math.floor(startX + (i - 1) * (plateWidth + gap) + plateWidth / 2)
		-- A negative offset must read "50%-12", never "50%+-12", which the
		-- dimension parser rejects and which aborted the whole render.
		local offset = (x < 0) and ("-" .. tostring(-x)) or ("+" .. tostring(x))
		plate:SetDims("center-x:50%" .. offset .. "; width:" .. plateWidth .. "; top:0; bottom:100%")
		local tint = c_PlateTints[((i - 1) % #c_PlateTints) + 1]
		plate:GetChild("Tint"):SetParam("tint", tint.fill)
		for _, name in ipairs({ "Edge", "EdgeB", "EdgeL", "EdgeR" }) do
			local e = plate:GetChild(name)
			if e then e:SetParam("tint", tint.edge) end
		end
		plate:GetChild("Name"):SetText(tostring(g.name or ""))
		plate:GetChild("Req"):SetText("Requires: " .. lf.FormatNumber(g.need or 0))
		local avail = plate:GetChild("Avail")
		avail:SetText("Available: " .. lf.FormatNumber(g.have or 0))
		avail:SetTextColor((g.have or 0) < (g.need or 0) and "#FF6A5A" or "#EEF4F8")
		table.insert(g_Plates, plate)
	end
end


-- ------------------------------------------------------------------
-- 3D SCENE
--
-- The centre of the real 0.8 screen is not interface: the item being printed
-- is a live model above the platform and each ingredient is a model on the
-- ring. Sinvironment.LoadItemType renders the genuine art for any item type,
-- so these are the game's own models rather than pictures of them.
--
-- Every call is guarded: if the Sinvironment is not up, the 2D panel still
-- works and simply shows no models.
-- ------------------------------------------------------------------

function lf.BuildScene()
	if g_SceneReady or not lf.SinvironmentActive() then return end

	local ok = pcall(function()
		-- "GUI_Ring_001" is the client's own ring model (system/gui/.../SNV_Ring.lua);
		-- "garage_ring" was never a real scene object and silently produced no ring at all.
		g_RingSO = Component.CreateSceneObject("GUI_Ring_001")
		local ANCHOR = g_RingSO:GetAnchor()
		ANCHOR:SetScene("sinvironment")
		ANCHOR:SetParam("translation", c_RingPos)
		ANCHOR:SetParam("scale", { x = 1.15, y = 1.15, z = 1.15 })
	end)
	if not ok then
		g_RingSO = nil
	end

	g_SceneReady = true
	warn("MPU: scene built, ring=" .. tostring(g_RingSO ~= nil))
	lf.UpdateScene()
end

function lf.ClearScene()
	g_SceneSignature = nil
	if g_ItemModel then
		pcall(function() g_ItemModel:Destroy() end)
		g_ItemModel = nil
	end
	for _, m in ipairs(g_IngModels) do
		pcall(function() m:Destroy() end)
	end
	g_IngModels = {}
	if g_RingSO then
		pcall(function() Component.RemoveSceneObject(g_RingSO) end)
		g_RingSO = nil
	end
	g_SceneReady = false
end

function lf.MakeModel(itemTypeId, size, spin, pos)
	if not itemTypeId or itemTypeId == 0 then return nil end
	local MODEL
	local ok = pcall(function()
		MODEL = SinvironmentModel.Create()
		MODEL:LoadItemType(itemTypeId)
		MODEL:Normalize(size)
		MODEL:GetAnchor():SetParam("translation", pos)
		MODEL:AutoSpin(spin)
		MODEL:Show(true)
	end)
	if not ok then
		if MODEL then pcall(function() MODEL:Destroy() end) end
		return nil
	end
	return MODEL
end

function lf.UpdateScene()
	if not g_SceneReady or not lf.SinvironmentActive() then return end

	-- Tearing down and reloading every model is the most expensive thing this panel does.
	-- It must happen when the player picks something else, and never merely because the
	-- five-second poll came back with the same selection still highlighted.
	local scene = tostring(g_Selected and g_Selected.__mode) .. ":" .. tostring(g_Selected and g_Selected.item_type_id)
	if scene == g_SceneSignature then return end
	g_SceneSignature = scene

	-- printed item
	if g_ItemModel then
		pcall(function() g_ItemModel:Destroy() end)
		g_ItemModel = nil
	end
	local s = g_Selected
	if s and s.item_type_id then
		g_ItemModel = lf.MakeModel(s.item_type_id, c_ItemSize, c_ItemSpin, c_ItemPos)
	end

	-- ingredients, laid out across the platform ring
	for _, m in ipairs(g_IngModels) do
		pcall(function() m:Destroy() end)
	end
	g_IngModels = {}
	local ings = (s and s.ingredients) or {}
	local n = #ings
	if n == 0 then return end
	local startX = -((n - 1) * c_IngredientGap) / 2
	for i, g in ipairs(ings) do
		local pos = { x = startX + (i - 1) * c_IngredientGap, y = 0, z = c_IngredientZ }
		-- A resource-family input names a family, not an item, so there is nothing to spin.
		local MODEL = (not g.is_resource)
			and lf.MakeModel(g.item_type_id, c_IngredientSize, c_IngredientSpin, pos)
			or nil
		if MODEL then table.insert(g_IngModels, MODEL) end
	end
end
