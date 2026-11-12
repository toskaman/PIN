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
require "string" -- PIN 2026-09-28: string.* is used at load time; Firefall only exposes it when required
require "math"
require "unicode"
require "lib/lib_Callback2"
require "lib/lib_RowScroller"
require "lib/lib_WebCache"
require "lib/lib_Slash"
require "lib/lib_PanelManager"
require "lib/lib_Tooltip"
pcall(function() require "lib/lib_TextFormat" end)
require "lib/lib_SinvironmentModel"

-- ------------------------------------------------------------------
-- CONSTANTS
-- ------------------------------------------------------------------
local FRAME = Component.GetFrame("Main")

local W = {}                        -- widget handles, filled on load
local SCROLLER                      -- RowScroller over the nanoprint tree

local c_RowHeight       = 16        -- reference: 16 px line height at 1080p
local c_RefreshSeconds  = 5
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
-- PIN RECONSTRUCTION (bug fix, 21/09, retested live: the first attempt at this - 0.06/0.10 raised
-- to 0.25/0.35 "rotations per second" - was confirmed in game to still not spin). New evidence
-- found this round: research/firefall/0.8/extracted/ui/scripts/EquipmentPreview1_8_EquipmentPreview.lua
-- is a real retail Firefall addon (not ours) that spins a 3D item preview via a *different* model
-- API, `Paperdoll`, with the literal call `Paperdoll.SetSpin(-10)`. That is the only concrete,
-- real-client evidence of this game's 3D-preview spin scale found anywhere in this repo. 0.25-0.35
-- only makes sense as "rotations per second"; a value on the order of 10, as the real client uses,
-- only makes sense as degrees per second (0.25 deg/s would take 24 minutes for one turn - clearly
-- not what any UI would ship). Treating AutoSpin's unit as degrees per second and matching that
-- real magnitude, not as a full retraction of the previous guess but as strictly better evidence
-- than it had. SinvironmentModel itself is still not a loose file anywhere (baked into the retail
-- client's clientdb.sd2), so this is still not source-confirmed - only better-evidenced.
local c_ItemSpin      = 1.125       -- degrees per second (half of 2.25 - user requested 2x slower 21/09)
local c_RingPos       = { x = 0,    y = 0, z = 1.95 }
local c_IngredientZ   = 2.14        -- PIN RECONSTRUCTION (bug fix, 21/09): raised from 2.01 to center directly behind
                                     -- the 70px 2D IngPlate cards (~759px at 1080p).
local c_IngredientFOVScale = 4.22   -- Camera frustum half-width at ingredient depth (dist 4.11, FOVy 60deg, 16:9),
                                     -- converting 2D screen pixel offset from center to exact 3D world X.
local c_IngredientSize= 0.14        -- 2x smaller per user request (was 0.28), cleanly framed behind the card.
local c_IngredientSpin= 1.625       -- degrees per second (half of 3.25 - user requested 2x slower 21/09)

-- Cohesive card themes: solid crimson if missing resources, solid cyber green if satisfied.
local c_PlateTheme = {
	short = {
		fill = "#1A080C",
		accent = "#FF453A",
		edge = "#992222",
		avail = "#FF6565",
		req = "#D8B2B2",
		gauge = "#FF453A",
	},
	ok = {
		fill = "#081810",
		accent = "#3FD23F",
		edge = "#268538",
		avail = "#50FA7B",
		req = "#B2D8BC",
		gauge = "#3FD23F",
	},
}

-- ------------------------------------------------------------------
-- VARIABLES
-- ------------------------------------------------------------------
local g_Url                         -- PIN state endpoint (small, polled)
local g_CharacterId = ""             -- this client's character (multiplayer)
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
-- PIN RECONSTRUCTION (bug fix, 21/09, 3rd round): the player reported the tree empty on first
-- open, only appearing after typing in the filter box and clearing it again. Every code path that
-- could explain that from source (filter-placeholder gating, state/catalog arrival order) was
-- tested against the real MPU.lua in a real Lua VM (Tests/ClientPanel) and ruled out - the render
-- logic itself is correct. The one real, structural difference between "typing in the filter" and
-- "the first automatic redraw" is that OnFilterChange calls lf.RenderTree() unconditionally, while
-- lf.Redraw() below only calls it when the tree's signature changed since the last draw - and an
-- engine-level repaint quirk on the very first draw (widgets created but not yet flushed to
-- screen) cannot be ruled out from here, since the harness's RowScroller stub cannot exercise real
-- painting. This flag makes the very first redraw behave exactly like a manual filter edit -
-- unconditional - so that gap closes regardless of which of the two explanations is the real one.
local g_TreeRenderedOnce = false
local g_SelSignature                -- last drawn selection, likewise
local g_Entries                     -- merged catalogue + state, rebuilt only when either changes
local g_EntriesStamp                -- what g_Entries was built from
local g_RowPool = {}                -- TreeRow widgets, reused across renders
local g_RowPoolUsed = 0
local g_LastDropped                 -- how many nameless entries were hidden last render
local g_ItemModel                   -- SinvironmentModel of the printed item
local g_IngModels = {}              -- SinvironmentModel per ingredient
local g_RingSO                      -- platform ring scene object
local g_DraggingModel = false
local g_DragStartX = 0
local g_ModelAngle = 0

-- ------------------------------------------------------------------
-- PIN-TO-HUD
--
-- Posts the selected Build-mode nanoprint to the CraftPin addon (client/Addons/CraftPin), a
-- separate, always-loaded HUD component that shows it on the main game screen with live
-- missing-resource status and its own craft button, so the player can track and build it
-- without reopening this panel. Only Build-mode entries can be pinned: Refine and Research
-- post a different server action and neither one goes through the 2-slot manufacturing queue
-- this feature is about (see NanoprinterController.cs's Action() switch).
--
-- Components in this client only exchange strings (every real cross-component PostMessage
-- found in this client's own third-party addon corpus proves it: R5Chat json.encode()s its
-- payload before sending, Surveyor tostring()s it - a bare Lua table does not survive the
-- hop, and no json library is confirmed available to arbitrary addons here), so the pinned
-- entry is packed into one delimited string. CraftPin.lua carries the exact same encode/
-- decode pair; the two must be kept identical.
-- ------------------------------------------------------------------
local FS = string.char(30)   -- field separator: a raw control byte no item/ingredient name
                              -- will ever contain, so nothing needs escaping.
local g_PinnedKey             -- "<mode>:<id>" of whatever CraftPin currently has pinned, once known

local function EncodePin(e)
	local parts = {
		e.__mode or "Build",
		tostring(e.id or ""),
		tostring(e.name or ""),
		tostring(e.item_type_id or 0),
		tostring(e.crystite_cost or 0),
		tostring(e.duration_seconds or 0),
		tostring(e.required_level or 0),
		(e.__unlocked and "1" or "0"),
		tostring(#(e.ingredients or {})),
	}
	for _, g in ipairs(e.ingredients or {}) do
		table.insert(parts, tostring(g.name or ""))
		table.insert(parts, tostring(g.item_type_id or 0))
		table.insert(parts, tostring(g.need or 0))
		table.insert(parts, g.is_resource and "1" or "0")
		table.insert(parts, g.optional and "1" or "0")
	end
	return table.concat(parts, FS)
end

-- Only the first two fields matter here - "<mode><FS><id>" - used for the pin_state echo and
-- the pin_cleared notice CraftPin sends back when the player unpins from the HUD widget.
local function DecodePinKey(str)
	if not str or str == "" then return nil end
	local i = string.find(str, FS, 1, true)
	if not i then return nil end
	return string.sub(str, 1, i - 1) .. ":" .. string.sub(str, i + 1)
end

local lf = {}                       -- local functions

function lf.PlaySound(soundName)
	pcall(function()
		if System and System.PlaySound then
			System.PlaySound(soundName)
		end
	end)
end

function lf.GetCursorPos()
	local ok, pos = pcall(function() return Component.GetCursorPos() end)
	if ok and pos and pos.x then return pos end
	return { x = 0, y = 0 }
end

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
	W.PinButton   = Component.GetWidget("PinButton")
	W.PinText     = Component.GetWidget("PinText")

	lf.SetHead("NanoHead",    "NANOPRINTS")
	lf.SetHead("QueueHead",   "MANUFACTURING QUEUE")
	lf.SetHead("DescHead",    "DESCRIPTION")
	lf.SetHead("ConsHead",    "CONSTRAINTS")
	lf.SetHead("StatsHead",   "STATS")
	lf.SetHead("CompareHead", "Compare With:")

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
	-- PIN (2026-10-06): name the character, the web host cannot otherwise tell two players apart
	g_CharacterId = tostring(Player.GetCharacterId() or "")
	local q = "?cid=" .. g_CharacterId
	g_Url        = host .. "/nanoprinter/state" .. q
	g_CatalogUrl = host .. "/nanoprinter/catalog" .. q
	g_ActionUrl  = host .. "/nanoprinter/action" .. q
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
	if not args then return end
	-- CraftPin answering this panel's own query_pin (see lf.Open above), or telling this panel
	-- it unpinned something from the HUD widget itself - either way, just keep the PIN/PINNED
	-- button's idea of the current pin in sync; never confused with the hub's open/close below,
	-- since the hub never sends these message types.
	if args.type == "pin_state" then
		g_PinnedKey = DecodePinKey(args.data)
		if g_Selected then lf.UpdatePinButton() end
		return
	elseif args.type == "pin_cleared" then
		if g_PinnedKey == DecodePinKey(args.data) then
			g_PinnedKey = nil
			if g_Selected then lf.UpdatePinButton() end
		end
		return
	end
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
	g_DraggingModel = false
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

-- PIN RECONSTRUCTION (feature, 22/09): pins/unpins the selected Build-mode nanoprint on the
-- CraftPin HUD widget. Mirrors OnBuildClick's own guard style - only Build-mode entries have
-- a queue slot to free up, so Refine/Research selections never show this button at all (see
-- lf.UpdatePinButton).
function OnPinClick()
	local s = g_Selected
	if not s or s.__mode ~= "Build" then return end
	lf.PlaySound("button_press")
	local key = "Build:" .. tostring(s.id)
	if g_PinnedKey == key then
		Component.PostMessage("CraftPin:Main", "unpin", "")
		g_PinnedKey = nil
	else
		Component.PostMessage("CraftPin:Main", "pin", EncodePin(s))
		g_PinnedKey = key
	end
	lf.UpdatePinButton()
end

function OnPinHoverEnter()
	if W.PinText then pcall(function() W.PinText:SetTextColor("#FFFFFF") end) end
	lf.PlaySound("rollover")
end

function OnPinHoverLeave()
	lf.UpdatePinButton()   -- restores the correct steady-state text/colour for pinned vs not
end

-- Shows/labels the PIN button for whatever is selected right now: hidden for Refine/Research
-- (see OnPinClick), otherwise "PINNED" when CraftPin already has this exact entry pinned.
function lf.UpdatePinButton()
	if not W.PinButton then return end
	local s = g_Selected
	if not s or s.__mode ~= "Build" then
		W.PinButton:Show(false)
		return
	end
	W.PinButton:Show(true)
	local key = "Build:" .. tostring(s.id)
	local pinned = (g_PinnedKey == key)
	if W.PinText then
		W.PinText:SetText(pinned and "PINNED" or "PIN")
		pcall(function() W.PinText:SetTextColor(pinned and "AccentCyan" or "#8FAAC0") end)
	end
	local fill = W.PinButton:GetChild("Fill")
	if fill then fill:SetParam("tint", pinned and "#0E2733" or "#111C28") end
end

function OnBuildClick()
	-- PIN RECONSTRUCTION (bug fix, 21/09): this used to return here with literally no visible
	-- effect - no status text, no sound cue, nothing - whenever nothing was selected or the
	-- selection was not (yet) craftable. Verified via the MPU test harness that the POST/refresh
	-- path itself and the server-side bridge are both sound (a real job posted this way shows up
	-- correctly in the queue), so a silent click that "does nothing" is consistent with this guard
	-- firing rather than with a deeper bug - the fix is to always say why, instead of staying mute.
	if not g_Selected then
		W.StatusLine:SetText("Select a nanoprint first.")
		return
	end
	if not g_Selected.craftable then
		W.StatusLine:SetText("Can't build this yet - check requirements below.")
		return
	end
	lf.PlaySound("button_press")
	W.StatusLine:SetText("Working...")
	WebCache.Post(g_ActionUrl, { tab = g_Selected.__mode, id = tostring(g_Selected.id), cid = g_CharacterId })
	-- OnActionResponse shows the real result (queued / not enough resources / etc.) and
	-- refreshes state as soon as it arrives; this is just a safety net if that response is
	-- ever lost.
	Callback2.FireAndForget(lf.Refresh, nil, 0.8)
end

-- PIN RECONSTRUCTION (visual pass, 21/09): the button had no feedback at all before a click
-- landed. Bound in MPU.xml's BuildButton FocusBox (OnMouseEnter/OnMouseLeave); only brightens
-- while the current selection is actually craftable, so hovering it while nothing is buildable
-- doesn't invite a click that just prints "Select a nanoprint first."
function OnBuildHoverEnter()
	if W.BuildButton and g_Selected and g_Selected.craftable then
		local gloss = W.BuildButton:GetChild("Gloss")
		if gloss then gloss:ParamTo("alpha", 0.32, 0.12) end
		lf.PlaySound("rollover")
	end
end

function OnBuildHoverLeave()
	if W.BuildButton then
		local gloss = W.BuildButton:GetChild("Gloss")
		if gloss then gloss:ParamTo("alpha", 0.15, 0.12) end
	end
end

function OnModelDragStart()
	if not g_ItemModel then return end
	g_DraggingModel = true
	local pos = lf.GetCursorPos()
	g_DragStartX = pos.x
	pcall(function()
		g_ItemModel:AutoSpin(0)
	end)
end

function OnModelDragMove()
	if not g_DraggingModel or not g_ItemModel then return end
	local pos = lf.GetCursorPos()
	local dx = pos.x - g_DragStartX
	g_DragStartX = pos.x
	g_ModelAngle = (g_ModelAngle + dx * 0.75) % 360
	pcall(function()
		local anchor = g_ItemModel:GetAnchor()
		if anchor and anchor.SetParam then
			anchor:SetParam("rotation", { axis = { x = 0, y = 0, z = 1 }, angle = g_ModelAngle })
		end
	end)
end

function OnModelDragEnd()
	if not g_DraggingModel then return end
	g_DraggingModel = false
	if g_ItemModel then
		pcall(function()
			g_ItemModel:AutoSpin(c_ItemSpin)
		end)
	end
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
	-- they show has actually changed - except the very first time, which always renders for
	-- real regardless of the signature (see g_TreeRenderedOnce above).
	local signature = lf.TreeSignature()
	local isFirstRender = not g_TreeRenderedOnce
	if signature ~= g_TreeSignature or isFirstRender then
		g_TreeSignature = signature
		g_TreeRenderedOnce = true
		lf.RenderTree()

		if isFirstRender then
			-- Extra safety net for the first paint only: if the very first RenderTree() ran
			-- before the frame's own geometry had settled (Show(true) and the network response
			-- that triggers this can race in the real client, which the test harness cannot
			-- reproduce), redrawing again a moment later after that settles costs nothing -
			-- RenderTree() is idempotent - and guarantees a second real paint attempt either way.
			Callback2.FireAndForget(lf.RenderTree, nil, 0.3)
		end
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
	-- Learn whatever CraftPin already has pinned (e.g. restored from a previous session) so
	-- the PIN/PINNED button reflects reality instead of assuming nothing is pinned.
	pcall(function() Component.PostMessage("CraftPin:Main", "query_pin", "") end)
end

function lf.Close()
	lf.ClearScene()
	FRAME:Show(false)
	if lf.SinvironmentActive() then
		Component.PostMessage("Sinvironment:main", "activate", nil)
	end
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
			-- PIN RECONSTRUCTION (visual pass, 21/09, best-effort): frame_color is a real option this
			-- shared client tooltip accepts - confirmed from a genuine retail 0.8 addon, not guessed
			-- (research/firefall/0.8/extracted/ui/scripts/Scrapii_v1.10_Ui.lua:904, which themes its own
			-- tooltip the same way). Tinting it to this panel's own hover-accent amber (RowAccent in
			-- MPU.xml) ties the tooltip to the row that opened it instead of showing the library's
			-- generic default frame. Purely cosmetic - if lib_Tooltip ignores unknown option keys on
			-- this client build, this line is a no-op, not a break.
			if info.entry then
				Tooltip.Show(lf.EntryTooltip(info.entry), {
					width = 280,
					delay = 0.15,
					halign = "left",
					frame_color = "#00E5FF",
					alpha = 0.85,
				})
			end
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

-- Beautiful tactical tooltip using rich TextFormat: title, category/stage, level rating,
-- Crystite cost, build time, exact materials breakdown with [v] / [x], and clear status.
function lf.EntryTooltip(e)
	if not e then return nil end

	local useTf = (TextFormat and type(TextFormat.Create) == "function")
	local tf = useTf and TextFormat.Create()

	local title = tostring(e.name or "?")
	local cat = tostring(e.__head or e.category or "Item")
	local stage = (e.stage and e.stage > 0) and ("Stage " .. tostring(e.stage)) or nil
	local catLine = stage and (cat .. " - " .. stage) or cat

	local cyCost = e.crystite_cost or 0
	local dur = e.duration_seconds or 0
	local ings = e.ingredients or {}

	if tf then
		-- 1. Item Title: bold crisp white
		tf:AppendColor("#FFFFFF")
		tf:AppendText(title .. "\n")

		-- 2. Category & Stage: vibrant cyan
		tf:AppendColor("#00E5FF")
		tf:AppendText(catLine .. "\n")

		-- 3. Level Requirement
		if e.required_level and e.required_level > 0 then
			tf:AppendColor("#8FAAC0")
			tf:AppendText("Requires Level ")
			tf:AppendColor("#FFE800")
			tf:AppendText(tostring(e.required_level) .. "\n")
		end

		-- 4. Manufacturing Specs: cost in cyan, time in amber
		tf:AppendText("\n")
		tf:AppendColor("#8FAAC0")
		tf:AppendText("Cost: ")
		tf:AppendColor("#00E5FF")
		tf:AppendText(lf.FormatNumber(cyCost) .. " Crystite")
		tf:AppendColor("#8FAAC0")
		tf:AppendText("    Time: ")
		tf:AppendColor("#FFAA00")
		tf:AppendText(lf.FormatDuration(dur) .. "\n")

		-- 5. Materials breakdown: [v] green or [x] red with inventory/need counts
		if #ings > 0 then
			tf:AppendText("\n")
			tf:AppendColor("#8FAAC0")
			tf:AppendText("Required Materials:\n")
			for _, g in ipairs(ings) do
				local need = g.need or 0
				local have = g.have or 0
				local met = (have >= need)

				tf:AppendColor(met and "#3FD23F" or "#FF4D4D")
				tf:AppendText(met and " [v] " or " [x] ")

				tf:AppendColor("#D5E4F0")
				tf:AppendText(tostring(g.name or "?") .. ": ")

				tf:AppendColor(met and "#4ADE80" or "#FF6565")
				tf:AppendText(lf.FormatNumber(have) .. " / " .. lf.FormatNumber(need) .. "\n")
			end
		end

		-- 6. Status Footer: green if craftable, red if insufficient
		tf:AppendText("\n")
		if e.craftable then
			tf:AppendColor("#3FD23F")
			tf:AppendText("Ready to manufacture")
		else
			tf:AppendColor("#FF5555")
			tf:AppendText("Insufficient materials")
		end

		return tf
	else
		-- Plain-text fallback for test environments without TextFormat
		local lines = { title, catLine }
		if e.required_level and e.required_level > 0 then
			table.insert(lines, "Requires Level " .. tostring(e.required_level))
		end
		table.insert(lines, "Cost: " .. lf.FormatNumber(cyCost) .. " CY   Time: " .. lf.FormatDuration(dur))
		if #ings > 0 then
			table.insert(lines, "Materials:")
			for _, g in ipairs(ings) do
				local met = (g.have or 0) >= (g.need or 0)
				table.insert(lines, (met and " [v] " or " [x] ") .. tostring(g.name or "?") .. ": " .. lf.FormatNumber(g.have or 0) .. " / " .. lf.FormatNumber(g.need or 0))
			end
		end
		table.insert(lines, e.craftable and "Ready to manufacture" or "Insufficient materials")
		return table.concat(lines, "\n")
	end
end

function lf.OnRowActivate(info)
	if info.is_note then
		return
	elseif info.is_category then
		-- Toggle against what the row is actually showing, so one click always
		-- flips the visible state whatever the default was.
		lf.PlaySound("button_press")
		g_Open[info.head] = not info.open
		lf.RenderTree()
	elseif info.entry then
		lf.PlaySound("button_press")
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
function lf.GetClientElapsed(since)
	if not since or since == 0 then return 0 end
	if type(since) == "userdata" and System.GetElapsedTime then
		local ok, val = pcall(System.GetElapsedTime, since)
		if ok and type(val) == "number" then return val end
	end
	local now = tonumber(System.GetClientTime()) or 0
	local prev = tonumber(since) or 0
	local diff = now - prev
	if diff > 100000 then
		diff = diff / 1000
	end
	return diff
end

local function JobInfo(job)
	if not job then return nil end
	local instanceId = job.instance_id or job.instanceId
	local startedAt = job.started_at or job.startedAt
	local duration = job.duration_seconds or job.durationSeconds or 1
	local total = math.max(1, duration)
	return {
		instanceId = instanceId,
		startedAt = startedAt,
		duration = total,
		ready = job.ready,
		name = job.name or "Job"
	}
end

function lf.EstimateJobReady(job, estNow)
	if not job then return false end
	if job.ready then return true end
	local info = JobInfo(job)
	estNow = estNow or (g_ServerNow + lf.GetClientElapsed(g_PollClientTime))
	local elapsed = estNow - (info.startedAt or estNow)
	return elapsed >= info.duration
end

-- PIN RECONSTRUCTION (nanoprinter fix, 21/09): a short green flash on the claimed queue
-- row so a successful claim reads as a positive confirmation instead of the slot just quietly
-- reverting to "Ready" for up to 0.3s until the next poll clears it. ClaimFlash is a widget
-- TickQueue never touches, so it can't fight the per-tick alpha/width writes above.
function lf.PlayClaimFlash(rowIndex)
	local row = g_QueueRows and g_QueueRows[rowIndex]
	if not row then return end
	local flash = row:GetChild("ClaimFlash")
	if not flash then return end
	pcall(function()
		flash:SetParam("alpha", 0.8)
		flash:ParamTo("alpha", 0, 0.5)
	end)
end

function lf.TickQueue()
	if not g_State then return end
	local jobs = g_State.jobs or {}
	local estNow = g_ServerNow + lf.GetClientElapsed(g_PollClientTime)

	for i, row in ipairs(g_QueueRows) do
		local job = jobs[i]
		local info = JobInfo(job)
		local label = row:GetChild("Label")
		local timer = row:GetChild("Timer")
		local fill = row:GetChild("Fill")
		local fillGlow = row:GetChild("FillGlow")

		if not info then
			label:SetText("Empty")
			pcall(function() label:SetTextColor("#60788C") end)
			timer:SetText("")
			fill:SetParam("alpha", 0)
			fill:SetDims("left:0; width:0%; top:0; bottom:100%")
			if fillGlow then
				fillGlow:SetParam("alpha", 0)
				fillGlow:SetDims("left:0; width:0%; top:0; bottom:100%")
			end
		elseif info.instanceId and g_Claiming[info.instanceId] then
			label:SetText(info.name)
			pcall(function() label:SetTextColor("#FFFFFF") end)
			timer:SetText("Claiming...")
			pcall(function() timer:SetTextColor("TimerAmber") end)
			fill:SetParam("alpha", 0.35)
			if fillGlow then
				fillGlow:SetParam("alpha", 0)
			end
		else
			local total = info.duration
			local elapsed = math.max(0, math.min(total, estNow - (info.startedAt or estNow)))
			local frac = elapsed / total
			local ready = lf.EstimateJobReady(job, estNow)
			local pct = math.floor(frac * 100)

			label:SetText(info.name)
			pcall(function() label:SetTextColor("#FFFFFF") end)
			fill:SetDims("left:0; width:" .. pct .. "%; top:0; bottom:100%")
			fill:SetParam("tint", ready and "QueueReady" or "QueueFill")
			fill:SetParam("alpha", 0.35)

			if fillGlow then
				if ready then
					fillGlow:SetDims("left:0; width:100%; top:0; bottom:100%")
					fillGlow:SetParam("tint", "QueueReady")
					fillGlow:SetParam("alpha", 0.15)
				elseif pct > 0 and pct < 100 then
					fillGlow:SetDims("left:" .. math.max(0, pct - 1) .. "%; width:2; top:0; bottom:100%")
					fillGlow:SetParam("tint", "#FFFFFF")
					fillGlow:SetParam("alpha", 0.5)
				else
					fillGlow:SetParam("alpha", 0)
				end
			end

			if ready then
				timer:SetText("Ready - click to collect")
				pcall(function() timer:SetTextColor("QueueReady") end)
			else
				timer:SetText(lf.FormatDuration(math.ceil(total - elapsed)))
				pcall(function() timer:SetTextColor("AccentCyan") end)
			end
		end
	end
end

function lf.OnQueueRowClick(i)
	local jobs = g_State and g_State.jobs or {}
	local job = jobs[i]
	local info = JobInfo(job)
	if not info or not info.instanceId then return end
	if g_Claiming[info.instanceId] then return end
	if not lf.EstimateJobReady(job) then return end

	lf.PlaySound("button_press")
	g_Claiming[info.instanceId] = true
	lf.TickQueue()
	W.StatusLine:SetText("Claiming...")
	WebCache.Post(g_ActionUrl, { tab = "Claim", id = tostring(info.instanceId), cid = g_CharacterId })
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

	if claimedId and resp.success then
		local jobs = (g_State and g_State.jobs) or {}
		for i, job in ipairs(jobs) do
			local info = JobInfo(job)
			if info and info.instanceId == claimedId then
				lf.PlayClaimFlash(i)
				break
			end
		end
	end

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
		local label = w:GetChild("Label")
		label:SetText("Empty")
		pcall(function() label:SetTextColor("#60788C") end)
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
		if W.PinButton then W.PinButton:Show(false) end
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
	lf.UpdatePinButton()
end

function lf.GetPlateMetrics(n)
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
	return plateWidth, gap, startX
end

function lf.GetPlateCenterX(i, n)
	local plateWidth, gap, startX = lf.GetPlateMetrics(n)
	return math.floor(startX + (i - 1) * (plateWidth + gap) + plateWidth / 2)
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
	local plateWidth, gap, startX = lf.GetPlateMetrics(n)
	for i, g in ipairs(ings) do
		local plate = lf.Own(W.Ingredients, Component.CreateWidget("IngPlate", W.Ingredients))
		local x = math.floor(startX + (i - 1) * (plateWidth + gap) + plateWidth / 2)
		-- A negative offset must read "50%-12", never "50%+-12", which the
		-- dimension parser rejects and which aborted the whole render.
		local offset = (x < 0) and ("-" .. tostring(-x)) or ("+" .. tostring(x))
		plate:SetDims("center-x:50%" .. offset .. "; width:" .. plateWidth .. "; top:0; bottom:100%")

		local need = g.need or 0
		local have = g.have or 0
		local short = (have < need)
		local theme = short and c_PlateTheme.short or c_PlateTheme.ok

		plate:GetChild("Tint"):SetParam("tint", theme.fill)
		local accent = plate:GetChild("Accent")
		if accent then accent:SetParam("tint", theme.accent) end
		for _, name in ipairs({ "EdgeB", "EdgeL", "EdgeR" }) do
			local e = plate:GetChild(name)
			if e then e:SetParam("tint", theme.edge) end
		end

		plate:GetChild("Name"):SetText(tostring(g.name or ""))
		local req = plate:GetChild("Req")
		req:SetText("Requires: " .. lf.FormatNumber(need))
		pcall(function() req:SetTextColor(theme.req) end)

		local avail = plate:GetChild("Avail")
		avail:SetText("Available: " .. lf.FormatNumber(have))
		pcall(function() avail:SetTextColor(theme.avail) end)

		local gauge = plate:GetChild("Gauge")
		if gauge then
			local gaugeFill = gauge:GetChild("GaugeFill")
			if gaugeFill then
				local pct = 100
				if need > 0 then
					pct = math.floor(math.min(100, math.max(0, (have / need) * 100)))
				end
				gaugeFill:SetDims("left:0; width:" .. pct .. "%; top:0; bottom:100%")
				gaugeFill:SetParam("tint", theme.gauge)
			end
		end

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
	g_DraggingModel = false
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
		-- PIN RECONSTRUCTION (bug fix, 21/09, unverified pending live retest): Show(true) now runs
		-- before AutoSpin() rather than after. Every other continuous per-frame behaviour in this
		-- client (Callback2 cycles, widget handlers) only takes effect once its owning object is
		-- already live, so a spin attached to a model that is not yet shown is a plausible way for
		-- it to silently never start. Cannot be confirmed from source (see the c_ItemSpin comment
		-- above); reorder is safe either way since AutoSpin does not depend on Show having not yet
		-- run.
		MODEL:Show(true)
		MODEL:AutoSpin(spin)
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

	-- ingredients, laid out across the platform ring centered directly behind their 2D plates
	for _, m in ipairs(g_IngModels) do
		pcall(function() m:Destroy() end)
	end
	g_IngModels = {}
	local ings = (s and s.ingredients) or {}
	local n = #ings
	if n == 0 then return end

	local screenW = 1920
	local ok, sw, sh = pcall(function() return Component.GetScreenSize() end)
	if ok and sw and sw > 0 then screenW = sw end

	for i, g in ipairs(ings) do
		local x = lf.GetPlateCenterX(i, n)
		local worldX = (x / (screenW * 0.5)) * c_IngredientFOVScale
		local pos = { x = worldX, y = 0, z = c_IngredientZ }
		local MODEL = lf.MakeModel(g.item_type_id, c_IngredientSize, c_IngredientSpin, pos)
		if MODEL then table.insert(g_IngModels, MODEL) end
	end
end
