
-- ------------------------------------------
-- GroupLoot
--   by: Brian Blose
-- ------------------------------------------

--require "unicode"
require "math"
require "table"
require "lib/lib_Items"
require "lib/lib_ItemCard"
require "lib/lib_Callback2"

require "lib/lib_TextFormat"
require "lib/lib_RowScroller"
require "lib/lib_HudNote"
require "lib/lib_ContextualMenu"
require "lib/lib_Tooltip"
require "lib/lib_MovablePanel"
require "lib/lib_Debug"



require "./GroupLootHelp"




Debug.EnableLogging(false)


-- ------------------------------------------
-- CONSTANTS
-- ------------------------------------------
local TOP_FRAME = Component.GetFrame("TopFrame")
local TOP_FRAME_CLIP_GROUP = TOP_FRAME:GetChild("clip_group")
local TOP_FRAME_GROUP = TOP_FRAME:GetChild("clip_group.group")

local FRAME = Component.GetFrame("Main")
local ORPHANAGE = Component.GetWidget("Orphanage")
local ROWSCROLLER_PARENT = Component.GetWidget("RowScroller")
local ROWSCROLLER = (ROWSCROLLER_PARENT and RowScroller and RowScroller.Create) and RowScroller.Create(ROWSCROLLER_PARENT) or nil
local TOOLTIP_GROUP = Component.GetWidget("Tooltip")
local TOOLTIP_HEADER = TOOLTIP_GROUP:GetChild("Header")
local TOOLTIP_LEFT = TOOLTIP_GROUP:GetChild("Left")
local TOOLTIP_RIGHT = TOOLTIP_GROUP:GetChild("Right")

local w_SECTIONS = {}
local SetActionArea = {}

local c_AnimDur = 0.2
local c_ExpireWarning = 16
local c_TrimHistoryAge = 60 * 60
local c_EntryHeight = 70
local c_SpacerHeight = 6
local c_HeaderHeight = 50

local c_SectionLabels = {
	active = Component.LookupText("GROUP_LOOT_ACTIVE"),
	pending = Component.LookupText("GROUP_LOOT_PENDING"),
	history = Component.LookupText("GROUP_LOOT_HISTORY"),
}

local c_StateText = {
	NEED = Component.LookupText("GROUP_LOOT_NEED"),
	GREED = Component.LookupText("GROUP_LOOT_GREED"),
	WANT = Component.LookupText("GROUP_LOOT_WANT"),
	PASS = Component.LookupText("GROUP_LOOT_PASS"),
	REMOVED = Component.LookupText("GROUP_LOOT_REMOVED"),
	REPLIED = Component.LookupText("GROUP_LOOT_REPLIED"),
	WAITING = Component.LookupText("GROUP_LOOT_WAITING"),
	VOTING = Component.LookupText("GROUP_LOOT_VOTING"),
}

local c_ArrowWidth = 34
local c_ButtonEdgeClip = 4

local bp_ClipGroup = "<Group dimensions='top:0; bottom:100%; left:0; right:100%' style='clip-children:true'/>"

local bp_VoteEntry =
	[[<Group dimensions='dock:fill'>
		<Icon name="icon" dimensions="left:0; width:18; center-y:50%; height:18" style="fixed-bounds:true; eatsmice:false"/>
		<Text name="name" dimensions="left:20; right:100%; top:0; bottom:100%" style="font:]]..ContextualMenu.default_font..[[; halign:left; valign:center"/>
		<Text name="state" dimensions="left:20; right:100%; top:0; bottom:100%" style="font:]]..ContextualMenu.default_font..[[; halign:right; valign:center"/>
	</Group>]]

local bp_Button = [[<Button dimensions="dock:fill" style="font:Demi_10; clicksound:button_press"/>]]
-- ------------------------------------------
-- VARIABLES
-- ------------------------------------------
local g_PlayerName
local g_NeedsIniting = true
local g_PanelActive = false
local g_Data = nil
local g_PreInitData = {}
local w_Entries = {}
local g_SquadFrames = {}
local g_HudNote
local g_CursorRequests = {}
local cb_RearrangeEntries = Callback2.Create()
local cb_SendSectionCount = Callback2.Create()

-- ------------------------------------------
-- BASIC EVENT FUNCTIONS
-- ------------------------------------------
function OnComponentLoad()
	Help_OnComponentLoad()
	--Init Frame
	Component.FosterWidget(TOP_FRAME_CLIP_GROUP, ROWSCROLLER_PARENT, "dims")

	--Init Setting Button
	local SETTINGS_BUTTON = Component.GetWidget("Settings")
	local ShowSettingsMenu = function()
		Component.GenerateEvent("MY_GROUP_LOOT_SETTINGS_TOGGLE", SETTINGS_BUTTON:GetBounds())
	end
	SETTINGS_BUTTON:BindEvent("OnSubmit", ShowSettingsMenu)
	SETTINGS_BUTTON:BindEvent("OnRightMouse", ShowSettingsMenu)
	--Init Callbacks
	cb_RearrangeEntries:Bind(RearrangeEntries)
	cb_SendSectionCount:Bind(SendSectionCount)
	--Init RowScroller
	if ROWSCROLLER then
		ROWSCROLLER:SetSlider(RowScroller.SLIDER_DEFAULT)
		if ROWSCROLLER.SLIDER and ROWSCROLLER.SLIDER.CONTAINER_WIDGET then
			ROWSCROLLER.SLIDER.CONTAINER_WIDGET:SetDims("top:_; bottom:100%-14")
		end
	end
	--Init Sections
	InitSection("active")
	InitSection("pending")
	InitSection("history")
	if ROWSCROLLER then
		local EMPTY_SPACE = ROWSCROLLER:AddRow()
		EMPTY_SPACE:UpdateSize({height=14})
	end
	


end

function OnPreReloadUI()
	Component.SaveSetting("GroupLootData", g_Data)
end

function OnPlayerReady()
	if g_NeedsIniting then
		g_NeedsIniting = false
		g_PlayerName = Player.GetInfo()
		OnSquadRosterUpdate()
		InitLootDataOnLoad()
	end
end

function OnEnterZone()
	g_Data = {}
	g_PreInitData = {}

	for i, ENTRY in ipairs(w_Entries) do
		Component.RemoveWidget(ENTRY.GROUP)
	end

	w_Entries = {}
	Component.SaveSetting("GroupLootData", g_Data)
	g_NeedsIniting = true
end

function OnNameChanged()
	g_PlayerName = Player.GetInfo()
end

function OnSquadRosterUpdate()
	local roster = Squad.GetRoster()
	g_SquadFrames = {}
	if roster and roster.members then
		for _, member in ipairs(roster.members) do
			g_SquadFrames[normalize(member.name)] = member.frame_icon_id
		end
	end
end

function OnPanelManager(args)
	if args.eventclose then
		OnEscape()
	end
end

function OnOpen()
	g_PanelActive = true
	RequestInputMode("main", "cursor")
	UpdateAllDirtyData()
	UpdateAllEntries(true)
end

function OnClose()
	g_PanelActive = false
	RequestInputMode("main", nil)
end

function OnEscape()
	ToggleWindow({hide=true})
end

function OnFrameResize(args)
	local height = ROWSCROLLER_PARENT:GetBounds().height
	ROWSCROLLER:UpdateSize({height=height}, 0)
end

-- ------------------------------------------
-- LOOT EVENT FUNCTIONS
-- ------------------------------------------
function InitLootDataOnLoad()
	g_Data = {}
	local saved_data = Component.GetSetting("GroupLootData") or {}
	Component.SaveSetting("GroupLootData", {})

	for id, data in pairs(saved_data) do
		if data.section == "history" then
			MergeData(data, false)
		end
	end

	for _, args in ipairs(g_PreInitData) do
		MergeData(args, false)
	end

	local events = Player.GetAllLootDistributionEvents() or {}
	for _, args in ipairs(events) do
		args.dirty_data = true
		args.section = GetEntrySection(args)
		MergeData(args, false)
	end
end

function OnLootDistributionStart(args)
	args.dirty_data = not g_PanelActive
	args.section = GetEntrySection(args)
	if not g_Data then
		table.insert(g_PreInitData, args)
	else
		MergeData(args, g_PanelActive)
		if g_PanelActive then
			UpdateEntry(args.id)
		end
	end
end

function OnLootDistributionUpdate(args)
	OnLootDistributionStart(args)
end

function OnLootDistributionFinished(args)
	Debug.Event(args)
	args.finished_time = System.GetLocalUnixTime()
	args.need_response = false
	args.dirty_data = false
	args.section = GetEntrySection(args)
	if not g_Data then
		table.insert(g_PreInitData, args)
	else
		MergeData(args, false)
		if g_PanelActive then
			UpdateEntry(args.id)
		end
	end
end

-- ------------------------------------------
-- DATA MANAGEMENT FUNCTIONS
-- ------------------------------------------
function MergeData(data, get_status)
	data.event = nil
	local id = data.id
	if not g_Data[id] then
		g_Data[id] = data
	else
		MergeTable(g_Data[id], data)
	end
	if get_status then
		UpdateStatus(id)
	end
	cb_SendSectionCount:Reschedule(0.001)
	Debug.Table("MergedLootData:", g_Data[id])
end

function UpdateStatus(id)
	local status = Player.GetLootDistributionEventStatus(id)
	local data = g_Data[id]
	MergeTable(data, status)
	data.dirty_data = false
end

function UpdateAllDirtyData()
	for k, v in pairs(g_Data) do
		if v.dirty_data then
			UpdateStatus(k)
		end
	end
end

function MergeTable(db, data)
	for k, v in pairs(data) do
		if type(v) == "table" then
			if type(db[k]) ~= "table" then
				db[k] = {}
			end
			MergeTable(db[k], v)
		else
			db[k] = v
		end
	end
end

function GetSortedData()
	local sorted = {}
	for k, v in pairs(g_Data) do
		table.insert(sorted, v)
	end
	table.sort(sorted, function(a,b)
		local a_section = w_Entries[a.id].section or a.section
		local b_section = w_Entries[b.id].section or b.section
		if a_section ~= b_section then
			if a_section == "active" or b_section == "active" then
				return a_section == "active"
			else
				return a_section == "pending"
			end
		else
			if a_section == "history" then
				if a.finished_time and b.finished_time and a.finished_time ~= b.finished_time then
					--history sorted newest first
					return a.finished_time > b.finished_time
				else
					--catchall
					return a.id > b.id
				end
			else
				if (not a.expiration_time or not b.expiration_time) and a.expiration_time ~= b.expiration_time then
					--active/pending sort entries with expiration over those without
					return a.expiration_time
				elseif a.expiration_time and b.expiration_time and a.expiration_time ~= b.expiration_time then
					--active/pending expiration time sorted oldest first
					return a.expiration_time < b.expiration_time
				elseif a.start_time and b.start_time and a.start_time ~= b.start_time then
					--active/pending start time sorted oldest first
					return a.start_time < b.start_time
				else
					--catchall
					return a.id < b.id
				end
			end
		end
	end)
	return sorted
end

-- ------------------------------------------
-- ENTRY MANAGEMENT FUNCTIONS
-- ------------------------------------------
function InitEntry(data)
	local itemInfo = Game.GetItemInfoByType(data.item_sdb_id, data.hidden_modules) or {}
	itemInfo.quantity = data.quantity
	local ENTRY = {}
	ENTRY.itemInfo = itemInfo
	ENTRY.tooltip_active = false
	w_Entries[data.id] = ENTRY
	--Group
	ENTRY.GROUP = Component.CreateWidget("Entry", ORPHANAGE)
	ENTRY.GROUP:SetParam("alpha", 0)
	--ItemCard
	ENTRY.ITEMCARD = ItemCard.Create(ENTRY.GROUP:GetChild("ItemCard"))
	ENTRY.ITEMCARD:LoadItem(itemInfo)
	--ActionArea
	ENTRY.ACTION_AREA = ENTRY.GROUP:GetChild("ActionArea")
	--Border
	ENTRY.BORDER = ENTRY.GROUP:GetChild("Border")
	--Timer
	ENTRY.TIMER = ENTRY.GROUP:GetChild("Timer")
	--ItemName
	ENTRY.NAME = ENTRY.GROUP:GetChild("ItemName")
	ENTRY.NAME:SetText(itemInfo.name)
	ENTRY.NAME:SetTextColor(LIB_ITEMS.GetItemColor(itemInfo))
	if ENTRY.NAME:GetNumLines() > 2 then
		ENTRY.NAME:SetAlignment("valign", "top")
	end
	--data
	ENTRY.section = false
	ENTRY.action_area = false
	--callbacks
	ENTRY.cb_UpdateTimer = Callback2.Create()
	ENTRY.cb_UpdateTimer:Bind(function() 
		UpdateEntryTimer(ENTRY, data)
	end)
	ENTRY.cb_FadingOut = Callback2.Create()
	ENTRY.cb_FadingOut:Bind(function() 
		ENTRY.section = false
		UpdateEntry(data.id)
	end)
	ENTRY.cb_Remove = Callback2.Create()
	ENTRY.cb_Remove:Bind(function()
		data.section = "delete"
		RearrangeEntries()
	end)
	return ENTRY
end

function RemoveEntry(id)
	g_Data[id] = nil
	local ENTRY = w_Entries[id]
	if ENTRY and ENTRY.GROUP then
		Component.RemoveWidget(ENTRY.GROUP)
	end
	if ENTRY.tooltip_active then
		Tooltip.Show()
	end
	ENTRY.cb_Remove:Release()
	w_Entries[id] = nil
	cb_SendSectionCount:Reschedule(0.001)
end

function UpdateAllEntries(init)
	for id, data in pairs(g_Data) do
		UpdateEntry(id)
	end
	if init then
		cb_RearrangeEntries:Cancel()
		RearrangeEntries(init)
	end
end

function UpdateEntry(id)
	local data = g_Data[id]
	local ENTRY = w_Entries[id] or InitEntry(data)
	UpdateEntryTimer(ENTRY, data)
	UpdateEntryActionArea(ENTRY, data)
	cb_RearrangeEntries:Reschedule(0.001)
end

function UpdateEntryTimer(ENTRY, data)
	local section = ENTRY.section or data.section
	local hide = false
	if section == "history" then
		local age = System.GetLocalUnixTime() - data.finished_time
		ENTRY.BORDER:SetParam("alpha", 0)
		if c_TrimHistoryAge < age then
			data.section = "delete"
			hide = true
		else
			ENTRY.TIMER:SetFormat(Component.LookupText("TIME_FORMAT_MINUTES", "%01.0m"))
			ENTRY.TIMER:SetTextColor("#AAAAAA")
			ENTRY.TIMER:Show()
			ENTRY.TIMER:StartTimer(age, false)
			ENTRY.cb_Remove:Reschedule(c_TrimHistoryAge-age)
		end
	elseif data.expiration_time then
		local expires_in = data.expiration_time - System.GetLocalUnixTime()
		if expires_in > 0 then
			ENTRY.TIMER:Show()
			ENTRY.TIMER:StartTimer(expires_in, true)
			if expires_in <= c_ExpireWarning then
				ENTRY.TIMER:SetTextColor("#FF3333")
				ENTRY.BORDER:SetParam("alpha", 0.1)
				ENTRY.BORDER:CycleParam("alpha", 1, 0.5)
			else
				ENTRY.TIMER:SetTextColor("#AAAAAA")
				ENTRY.BORDER:SetParam("alpha", 0)
				ENTRY.cb_UpdateTimer:Reschedule(expires_in - c_ExpireWarning)
			end
		end
	else
		hide = true
	end
	if hide then
		ENTRY.BORDER:SetParam("alpha", 0)
		ENTRY.TIMER:StopTimer()
		ENTRY.TIMER:Hide()
	end
end

function UpdateEntryActionArea(ENTRY, data)
	local section = ENTRY.section or data.section
	local action_area = false
	if data.type == "NEED_OR_GREED" then
		if section == "active" then
			action_area = "active_need_greed"
		elseif section == "pending" then
			action_area = "pending_general"
		elseif section == "history" then
			action_area = "history_need_greed"
		end
	elseif data.type == "PERSONAL_LOOT" then
		if section == "history" then
			action_area = "history_need_greed"
		end
	elseif data.type == "QUARTERMASTER" then
		if section == "active" then
			local self_data = GetSelfData(data)
			if self_data.is_voter and (self_data.state ~= "WAITING" or GetNumVoters(data) == 1) then
				action_area = "active_vote"
				if ENTRY.action_area == "active_vote" then
					UpdateVoteContextMenu(ENTRY, data)
				end
			else
				action_area = "active_want_pass"
			end
		else
			if ENTRY.CONTEXT then
				ENTRY.CONTEXT.MENU:Hide()
				ENTRY.CONTEXT = nil
			end
			if section == "pending" then
				action_area = "pending_general"
			elseif section == "history" then
				action_area = "history_quartermaster"
			end
		end
	end
	if ENTRY.action_area ~= action_area then
		if ENTRY.tooltip_active then
			ENTRY.tooltip_active = false
			Tooltip.Show()
		end
		ENTRY.tooltip_func = nil
		for i = ENTRY.ACTION_AREA:GetChildCount(), 1, -1 do
			Component.RemoveWidget(ENTRY.ACTION_AREA:GetChild(i))
		end
		if SetActionArea[action_area] then
			SetActionArea[action_area](ENTRY, data)
		end
		ENTRY.action_area = action_area
	elseif ENTRY.tooltip_active and ENTRY.tooltip_func then
		ENTRY.tooltip_func()
	end
end

-- ------------------------------------------
-- ACTION AREA FUNCTIONS
-- ------------------------------------------
function SetActionArea.active_need_greed(ENTRY, data)
	local NEED = Component.CreateWidget(bp_Button, ENTRY.ACTION_AREA)
	NEED:BindEvent("OnScroll", ScrollPassthrough)
	NEED:SetDims("left:0; right:50%-2")
	NEED:SetFont("Demi_10")
	NEED:SetText(c_StateText.NEED)
	local GREED = Component.CreateWidget(bp_Button, ENTRY.ACTION_AREA)
	GREED:BindEvent("OnScroll", ScrollPassthrough)
	GREED:SetDims("left:50%+2; right:100%")
	GREED:SetFont("Demi_10")
	GREED:SetText(c_StateText.GREED)
	
	NEED:BindEvent("OnSubmit", function()
		NEED:Disable()
		GREED:Disable()
		Player.SetAcceptOrRejectLoot(data.id, "need")
	end)
	GREED:BindEvent("OnSubmit", function()
		NEED:Disable()
		GREED:Disable()
		Player.SetAcceptOrRejectLoot(data.id, "greed")
	end)
end

function SetActionArea.pending_general(ENTRY, data)
	local ACTION = Component.CreateWidget("Winner", ENTRY.ACTION_AREA)
	local action = "???"
	for _, player in ipairs(data.participates) do
		if namecompare(g_PlayerName, player.name) then
			action = player.state
			break
		end
	end
	ACTION:GetChild("Name"):SetText(c_StateText[action] or action)
	
	ENTRY.tooltip_func = function()
		local left_TF = TextFormat.Create()
		local right_TF = TextFormat.Create()
		local num_voters = GetNumVoters(data)
		for i, player in ipairs(data.participates) do
			local state_text
			if data.type == "QUARTERMASTER" and player.is_voter and not player.has_voted and (player.state ~= "WAITING" or num_voters == 1) then
				state_text = c_StateText.VOTING
			else
				state_text = c_StateText[player.state] or player.state
			end
			if state_text == c_StateText.WAITING or state_text == c_StateText.VOTING then
				left_TF:AppendColor("#FFFFFF")
				right_TF:AppendColor("#FFFFFF")
			else
				left_TF:AppendColor("#666666")
				right_TF:AppendColor("#666666")
			end
			left_TF:AppendText(player.name)
			right_TF:AppendText(state_text)
			
			if i ~= #data.participates then
				left_TF:AppendText("\n")
				right_TF:AppendText("\n")
			end
		end
		ShowTooltip(Component.LookupText("LOOTRULE_"..data.type), left_TF, right_TF)
	end
	
	local FOCUSBOX = ACTION:GetChild("FocusBox") 
	FOCUSBOX:BindEvent("OnMouseEnter", function()
		ENTRY.tooltip_active = true
		ENTRY.tooltip_func()
	end)
	FOCUSBOX:BindEvent("OnMouseLeave", function()
		ENTRY.tooltip_active = false
		Tooltip.Show()
	end)
end

function SetActionArea.history_need_greed(ENTRY, data)
	local WINNER = Component.CreateWidget("Winner", ENTRY.ACTION_AREA)
	local NAME = WINNER:GetChild("Name")
	NAME:SetText(data.winner)
	NAME:SetTextColor((namecompare(g_PlayerName, data.winner) and "me") or "#FFFFFF")
	local FOCUSBOX = WINNER:GetChild("FocusBox")
	table.sort(data.participates, function(a,b)
		if not a.roll_value and not b.roll_value then
			return a.name < b.name
		else
			return (a.roll_value or -1) > (b.roll_value or -1)
		end
	end)
	FOCUSBOX:BindEvent("OnMouseEnter", function()
		local left = ""
		local right = ""
		for i, player in ipairs(data.participates) do
			left = left..player.name
			right = right..(player.roll_value or "---")
			if i ~= #data.participates then
				left = left.."\n"
				right = right.."\n"
			end
		end
		ENTRY.tooltip_active = true
		ShowTooltip(Component.LookupText("LOOTRULE_"..data.type), left, right)
	end)
	FOCUSBOX:BindEvent("OnMouseLeave", function()
		ENTRY.tooltip_active = false
		Tooltip.Show()
	end)
end

function SetActionArea.active_want_pass(ENTRY, data)
	local WANT = Component.CreateWidget(bp_Button, ENTRY.ACTION_AREA)
	WANT:BindEvent("OnScroll", ScrollPassthrough)
	WANT:SetDims("left:0; right:50%-2")
	WANT:SetFont("Demi_10")
	WANT:SetText(c_StateText.WANT)
	local PASS = Component.CreateWidget(bp_Button, ENTRY.ACTION_AREA)
	PASS:BindEvent("OnScroll", ScrollPassthrough)
	PASS:SetDims("left:50%+2; right:100%")
	PASS:SetFont("Demi_10")
	PASS:SetText(c_StateText.PASS)
	
	WANT:BindEvent("OnSubmit", function()
		WANT:Disable()
		PASS:Disable()
		Player.SetAcceptOrRejectLoot(data.id, "want")
	end)
	PASS:BindEvent("OnSubmit", function()
		WANT:Disable()
		PASS:Disable()
		Player.SetAcceptOrRejectLoot(data.id, "pass")
	end)
end

function SetActionArea.active_vote(ENTRY, data)
	local CONTAINER = Component.CreateWidget("<Group dimensions='left:30; right:100%-30; top:0; bottom:100%'/>", ENTRY.ACTION_AREA)
	local VOTE_CLIPPER = Component.CreateWidget(bp_ClipGroup, CONTAINER)
	local VOTE = Component.CreateWidget(bp_Button, VOTE_CLIPPER)
	VOTE:BindEvent("OnScroll", function(args) 
		if not ENTRY.CONTEXT or not ENTRY.CONTEXT.MENU:IsVisible() then
			ScrollPassthrough(args)
		end
	end)
	--VOTE:SetDims("left:0; right:50%-2")
	VOTE:SetFont("Demi_10")
	VOTE:SetTextKey("GROUP_LOOT_VOTE_BUTTON")
	
	local AnimateVoteButton = function()
		local SUBMIT_CLIPPER = Component.CreateWidget(bp_ClipGroup, CONTAINER)
		SUBMIT_CLIPPER:SetDims("left:0; right:100%-"..c_ArrowWidth)
		local SUBMIT = Component.CreateWidget(bp_Button, SUBMIT_CLIPPER)
		SUBMIT:BindEvent("OnScroll", function(args) 
			if not ENTRY.CONTEXT or not ENTRY.CONTEXT.MENU:IsVisible() then
				ScrollPassthrough(args)
			end
		end)
		SUBMIT:SetDims("left:0; right:100%+"..c_ButtonEdgeClip)
		SUBMIT:ParamTo("tint", "#629E0A", 0)
		SUBMIT:SetFont("Demi_10")
		SUBMIT:Hide()
		SUBMIT:SetTextKey("GROUP_LOOT_SUBMIT_BUTTON")
		SUBMIT:BindEvent("OnSubmit", function()
			SUBMIT:Disable()
			VOTE:Disable()
			local list = {}
			for charId, bool in pairs(ENTRY.CONTEXT.votes) do
				table.insert(list, charId)
			end
			Squad.SetLootRecipients(data.id, list)
			ENTRY.CONTEXT.MENU:Hide()
			ENTRY.CONTEXT = nil
		end)
		
		VOTE:SetText("")
		VOTE:SetIcon("arrows", "stylized_down")
		VOTE:SetIconSize(18,18)
		local dur1 = 0.15
		local dur2 = 0.3
		local dur3 = 0.15
		--Activate interlock
		VOTE:MoveTo("left:0; width:"..c_ArrowWidth, dur1)
		--ARROW:Show(true, dur1)
		--Dynotherms connected
		VOTE:QueueMove("right:100%; width:_", dur2)
		VOTE:ParamTo("tint", "#629E0A", dur2)
		--Infracells up
		VOTE:QueueMove("left:0; right:100%", dur3)
		--Mega thrusters are go
		VOTE:QueueMove("right:100%; left:-"..c_ButtonEdgeClip, 0)
		VOTE_CLIPPER:MoveTo("right:100%; left:100%-"..c_ArrowWidth, 0, dur1+dur2+dur3)
		SUBMIT:Show(true, dur1+dur2+dur3)
	end
	
	local first_click = true
	VOTE:BindEvent("OnSubmit", function()
		if first_click then
			first_click = false
			InitVoteContextMenu(ENTRY, data, AnimateVoteButton)
			ENTRY.CONTEXT.MENU:BindOnClose(function()
				if ENTRY.action_area == "active_vote" then
					Component.FosterWidget(CONTAINER, nil)
				end
				Component.FosterWidget(TOP_FRAME_GROUP, nil)
				TOP_FRAME:Hide()
			end)
		end
		if ENTRY.CONTEXT.MENU:IsVisible() then
			ENTRY.CONTEXT.MENU:Hide()
		else
			local frame_bounds = FRAME:GetBounds()
			local bounds = ENTRY.GROUP:GetBounds()
			bounds.left = frame_bounds.left
			bounds.right = frame_bounds.right
			bounds.width = frame_bounds.width
			
			ENTRY.CONTEXT.MENU:Show(bounds, false)
			TOP_FRAME:Show()
			Component.FosterWidget(CONTAINER, TOP_FRAME_GROUP, "full")
			Component.FosterWidget(TOP_FRAME_GROUP, ENTRY.ACTION_AREA, "dims")
		end
	end)
end

function InitVoteContextMenu(ENTRY, data, anim_func)
	local TEMP = Component.CreateWidget("<Group dimensions='dock:fill' style='visible:false'/>", ENTRY.ACTION_AREA)
	local CONTEXT = {}
	CONTEXT.MENU = ContextualMenu.Create()
	CONTEXT.MENU:AddLabel({label=ENTRY.itemInfo.name, color=LIB_ITEMS.GetItemColor(ENTRY.itemInfo), icon={icon=ENTRY.itemInfo.web_icon_id}})
	CONTEXT.PLAYERS = {}
	CONTEXT.votes = {}
	local need_anim = true
	
	for i, player in ipairs(data.participates) do
		local PLAYER = {}
		CONTEXT.PLAYERS[player.name] = PLAYER
		PLAYER.GROUP = Component.CreateWidget(bp_VoteEntry, TEMP)
		PLAYER.ICON = PLAYER.GROUP:GetChild("icon")
		PLAYER.NAME = PLAYER.GROUP:GetChild("name")
		PLAYER.STATE = PLAYER.GROUP:GetChild("state")
		local icon = g_SquadFrames[normalize(player.name)]
		if icon then
			PLAYER.ICON:SetIcon(icon)
		end
		PLAYER.NAME:SetText(player.name)
		UpdateVoteContextMenuState(PLAYER, player)
		
		CONTEXT.MENU:AddCheck({label_foster=PLAYER.GROUP, checked=false}, function(args)
			if need_anim then
				need_anim = nil
				anim_func()
			end
			CONTEXT.votes[player.characterId] = args.value or nil
		end)
	end
	ENTRY.CONTEXT = CONTEXT
end

function UpdateVoteContextMenu(ENTRY, data)
	if ENTRY.CONTEXT then
		for _, player in ipairs(data.participates) do
			local PLAYER = ENTRY.CONTEXT.PLAYERS[player.name]
			if PLAYER then
				UpdateVoteContextMenuState(PLAYER, player)
			end
		end
	end
end

function UpdateVoteContextMenuState(PLAYER, player)
	PLAYER.STATE:SetText(c_StateText[player.state] or player.state)
	if player.state == "PASS" then
		PLAYER.ICON:SetParam("tint", "#666666")
		PLAYER.NAME:SetTextColor("#666666")
		PLAYER.STATE:SetTextColor("#666666")
	else
		PLAYER.ICON:SetParam("tint", "#FFFFFF")
		PLAYER.NAME:SetTextColor("#FFFFFF")
		PLAYER.STATE:SetTextColor("#FFFFFF")
	end
end

function SetActionArea.history_quartermaster(ENTRY, data)
	local WINNER = Component.CreateWidget("Winner", ENTRY.ACTION_AREA)
	local NAME = WINNER:GetChild("Name")
	NAME:SetText(data.winner)
	NAME:SetTextColor((namecompare(g_PlayerName, data.winner) and "me") or "#FFFFFF")
	local FOCUSBOX = WINNER:GetChild("FocusBox")
	table.sort(data.participates, function(a,b)
		if a.vote_count ~= b.vote_count then
			return a.vote_count > b.vote_count
		elseif a.name == data.winner or b.name == data.winner then
			return a.name == data.winner
		else
			return a.name < b.name
		end
	end)
	FOCUSBOX:BindEvent("OnMouseEnter", function()
		local left = ""
		local right = ""
		for i, player in ipairs(data.participates) do
			left = left..player.name
			right = right..player.vote_count
			if i ~= #data.participates then
				left = left.."\n"
				right = right.."\n"
			end
		end
		ENTRY.tooltip_active = true
		ShowTooltip(Component.LookupText("LOOTRULE_"..data.type), left, right)
	end)
	FOCUSBOX:BindEvent("OnMouseLeave", function()
		ENTRY.tooltip_active = false
		Tooltip.Show()
	end)
end

-- ------------------------------------------
-- GENERAL FUNCTIONS
-- ------------------------------------------
function ToggleWindow(args)
	args = args or {}
	local hide
	if args.show == true or args.hide == false then
		hide = false
	elseif args.show == false or args.hide == true then
		hide = true
	else
		hide = FRAME:IsVisible()
	end
	local dur = 0.1
	if hide then
		FRAME:ParamTo("alpha", 0, dur)
		FRAME:Hide(true, dur)
	else
		RequestInputMode("main", "cursor")
		FRAME:ParamTo("alpha", 1, dur)
		FRAME:Show(true)
	end
end

function InitSection(section)
	local SECTION = {}
	w_SECTIONS[section] = SECTION
	SECTION.expanded = true
	SECTION.ROW = ROWSCROLLER:AddRow(section)
	SECTION.GROUP = Component.CreateWidget("Section", ORPHANAGE)
	SECTION.ROW:SetWidget(SECTION.GROUP)
	SECTION.ARROW = SECTION.GROUP:GetChild("Arrow")
	SECTION.LABEL = SECTION.GROUP:GetChild("Label")
	SECTION.LABEL:SetText(c_SectionLabels[section])
	SECTION.FOCUSBOX = SECTION.GROUP:GetChild("FocusBox")
	SECTION.FOCUSBOX:BindEvent("OnMouseDown", function()
		SECTION.expanded = not SECTION.expanded
		SECTION.ARROW:PlayTo(tonumber(SECTION.expanded) * 0.25, c_AnimDur)
		RearrangeEntries()
	end)
	SECTION.ENTRY_PARENT = SECTION.GROUP:GetChild("EntryParent")
	SECTION.ENTRY_PARENT:SetDims("height:0; top:"..c_HeaderHeight)
	SECTION.ROW:UpdateSize({height=c_HeaderHeight}, 0)
end

function RearrangeEntries(init)
	local dur = (init and 0) or c_AnimDur
	local count = {
		active = 0,
		pending = 0,
		history = 0,
	}
	local top = {
		active = 0,
		pending = 0,
		history = 0,
	}
	for _, data in pairs(GetSortedData()) do
		local ENTRY = w_Entries[data.id]
		local new_section = data.section
		local section = ENTRY.section or new_section
		local dims = ""
		if section ~= "delete" then
			count[section] = count[section] + 1
			dims = "height:"..c_EntryHeight.."; top:"..top[section]
			top[section] = top[section] + c_EntryHeight + c_SpacerHeight
		end
		if ENTRY.section ~= new_section then
			if not ENTRY.section or init then
				if section == "delete" then
					RemoveEntry(data.id)
				else
					ENTRY.section = new_section
					Component.FosterWidget(ENTRY.GROUP, w_SECTIONS[new_section].ENTRY_PARENT, "full")
					ENTRY.GROUP:ParamTo("alpha", 1, dur, dur)
					ENTRY.GROUP:SetDims(dims)
				end
			else
				if not ENTRY.cb_FadingOut:Pending() then
					ENTRY.cb_FadingOut:Reschedule(dur)
					ENTRY.GROUP:ParamTo("alpha", 0, dur)
				end
				ENTRY.GROUP:MoveTo(dims, dur)
			end
		else
			ENTRY.GROUP:MoveTo(dims, dur)
		end
	end
	for section, entries_height in pairs(top) do
		local SECTION = w_SECTIONS[section]
		local height = c_HeaderHeight
		if SECTION.expanded then
			height = height + entries_height
		end
		SECTION.ROW:UpdateSize({height=height}, dur)
		if count[section] > 0 then
			SECTION.LABEL:SetText(c_SectionLabels[section].." ("..count[section]..")")
			SECTION.LABEL:SetTextColor("orange")
		else
			SECTION.LABEL:SetText(c_SectionLabels[section])
			SECTION.LABEL:SetTextColor("#888888")
		end
	end
end

-- ------------------------------------------
-- UTILITY/RETURN FUNCTIONS
-- ------------------------------------------
function GetEntrySection(data)
	return (data.finished_time and "history") or (data.need_response and "active") or "pending"
end

function ScrollPassthrough(args)
	ROWSCROLLER:OnScroll(args)
end

function ShowTooltip(header, left, right)
	TOOLTIP_HEADER:SetText(header)
	TextFormat.Clear(TOOLTIP_LEFT)
	if type(left) == "table" then
		left:ApplyTo(TOOLTIP_LEFT)
	else
		TOOLTIP_LEFT:SetText(left)
	end
	TextFormat.Clear(TOOLTIP_RIGHT)
	if type(right) == "table" then
		right:ApplyTo(TOOLTIP_RIGHT)
	else
		TOOLTIP_RIGHT:SetText(right)
	end
	local width = math.max(TOOLTIP_HEADER:GetTextDims().width, TOOLTIP_LEFT:GetTextDims().width + TOOLTIP_RIGHT:GetTextDims().width) + 36
	local height = TOOLTIP_LEFT:GetLineHeight() * TOOLTIP_LEFT:GetNumLines() + TOOLTIP_HEADER:GetLineHeight()
	TOOLTIP_GROUP:SetDims("top:0; left:0; height:"..height.."; width:"..width)
	Tooltip.Show(TOOLTIP_GROUP)
end

function SendSectionCount()
	local sections = {
		active = 0,
		pending = 0,
		history = 0,
	}
	for _, data in pairs(g_Data) do
		if sections[data.section] then
			sections[data.section] = sections[data.section] + 1
		end
	end
	Component.GenerateEvent("MY_GROUP_LOOT_SECTION_COUNT", sections)
	if sections.active > 0 then
		ShowHudHote()
	else
		HideHudNote()
	end
end

function GetNumVoters(data)
	local voters = 0
	for _, player in ipairs(data.participates) do
		if player.is_voter then
			voters = voters + 1
		end
	end
	return voters
end

function GetSelfData(data)
	for _, player in ipairs(data.participates) do
		if namecompare(g_PlayerName, player.name) then
			return player
		end
	end
	return false
end

function ShowHudHote()
	if not g_HudNote then
		g_HudNote = HudNote.Create()
		g_HudNote:SetTitle(Component.LookupText("GROUP_LOOT_HUDNOTE_TITLE"), Component.LookupText("GROUP_LOOT_HUDNOTE_SUBTITLE"))
		g_HudNote:SetTags({"squad"})
		g_HudNote:SetIconTexture("icons", "Inventory")
		g_HudNote:SetPrompt(1, Component.LookupText("GROUP_LOOT_SHOW"), ToggleWindow, {show=true})
		g_HudNote:Post()
	end
end

function HideHudNote()
	if g_HudNote then
		g_HudNote:Remove()
		g_HudNote = nil
	end
end

function RequestInputMode(reason, mode)
	g_CursorRequests[reason] = mode
	local newmode = nil
	for k, v in pairs(g_CursorRequests) do
		newmode = v
	end
	Component.SetInputMode(newmode)
end

