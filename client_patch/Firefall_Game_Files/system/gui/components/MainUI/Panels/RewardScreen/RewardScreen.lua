
-- ------------------------------------------
-- RewardScreen
--   by: Brian Blose
-- ------------------------------------------
require "unicode"
require "math"
require "table"
require "lib/lib_Items"
require "lib/lib_ItemCard"
require "lib/lib_HudNote"

require "lib/lib_Debug"
require "lib/lib_PanelManager"
require "lib/lib_ToolTip"
require "lib/lib_Callback2"
require "lib/lib_RowScroller"



Debug.EnableLogging(false)

--[[ ON_ENCOUNTER_REWARD
args = {
	title = encounter title string
	stats = {
		[1] = {
			title = title,
			value = value,
			type = type,
		},
		...
	},
	rewards = {
		[1] = {
			itemTypeId = itemTypeId,
			quality = quality,
			quantity = quantity,
		},
		...
	},
}
--]]

-- ------------------------------------------
-- CONSTANTS
-- ------------------------------------------
local FRAME = Component.GetFrame("Main")
local PAPERDOLL_FRAME = Component.GetFrame("PaperdollContainer")
local STATSCOLUMNTITLE = Component.GetWidget("StatsColumnTitle")
local TOOLTIP_CONTAINER = Component.GetWidget("Tooltip")
local LEFTGROUP = RowScroller.Create(Component.GetWidget("LeftGroup"))
local RIGHTGROUP = RowScroller.Create(Component.GetWidget("RightGroup"))
local CAIS_GROUP = Component.GetWidget("CAISGroup")
local CAIS_NAME = CAIS_GROUP:GetChild("mode_name")
local CAIS_DESC = CAIS_GROUP:GetChild("CAIS_description")
local FOSTER_GRP = Component.GetWidget("FosterGrp")
local HEADER = Component.GetWidget("Title")
local HEADER_TEXT = Component.GetWidget("header")
local DIVIDER = Component.GetWidget("Divider")

local FRAME_DIMENSIONS_NORMAL = "center-x:50%; center-y:50%; width:750; height:65%"
local FRAME_DIMENSIONS_ONECOLUMN = "center-x:50%; center-y:50%; width:375; height:65%"

local c_CurrencyTypeId = 207

local c_NoteTimeout = 300

local c_StatHeight = 56
local c_RewardHeight = 70
local c_FramingHeight = 162

local c_RewardScreenType = 0
local c_LockBoxScreenType = 4

local c_LockBoxAnimID = 183
local c_PaperdollResMulti = 1
local c_LockBoxScreenDelay = 2.75
local c_FrameFadeInTime = 0.5

local c_DelayBuffer = 0.25
local c_GlowFadeIn = 0.2
local c_RowMoveDownSpeed = 0.15
local c_StatFadeInSpeed = 0.2

local c_typeSorting = {
	["weapon"] = 10,
	["frame_module"] = 9,
	["ability_module"] = 8,
	["item_module"] = 7,
	["consumable"] = 4,
	["crafting_component"] = 3,
	["crafting_subcomponent"] = 2,
	["resource_item"] = 1,
	["basic"] = 0,

	default = 5,
}

local c_raritySorting = {
	["salvage"] = 0,
	["common"] = 1,
	["uncommon"] = 2,
	["rare"] = 3,
	["epic"] = 4,
	["legendary"] = 5,
}

-- ------------------------------------------
-- VARIABLES
-- ------------------------------------------
local d_Rewards = {}
local g_StoredRewardID = 0
local g_HudNotes = {}
local g_NoteId = 0
local g_AnimationQueue = {}
local cb_AnimationQueue = Callback2.Create()
local w_ItemToolTip = nil

local g_MaxHeight = 0
local g_StatHeight = 0
local g_RewardHeight = 0

local g_fostered = nil
local g_fostermsg = nil
local g_fosterloot = false

local g_paperdollInst -- instance of paperdoll in this menu

local g_CAISState = false

local g_LeftSound = "Play_UI_StatsAward"
local g_RightSound = "Play_UI_RewardsAward"

-- ------------------------------------------
-- EVENT FUNCTIONS
-- ------------------------------------------
function OnComponentLoad()
	PanelManager.RegisterFrame(FRAME, ManualCloseWindow)
	cb_AnimationQueue:Bind(AnimateScreen)	
	
	



	LEFTGROUP:SetSpacing(0)		
	RIGHTGROUP:SetSpacing(0)
end









function OnEncounterReward(args)
	if args.screen_type ~= c_RewardScreenType and args.screen_type ~= c_LockBoxScreenType then
		return
	end

	Debug.Event(args)

	-- make "reputation" into stats
	if (args.reputation) then
		for _, rep in ipairs(args.reputation) do
			local factionInfo = Game.GetFactionInfo(rep.factionId)
			if (factionInfo) then
				table.insert(args.stats, 1, {
					title = Component.LookupText("REWARD_SCREEN_REPUTATION_STAT", factionInfo.displayName),
					type = "NumericValue",
					value = rep.amount,
				})
			end
		end
	end

	-- make "experience" into a stat
	if (args.experience and args.experience > 0) then
		table.insert(args.stats, 1, {
			title = Component.LookupText("XP_POINTS"),
			type = "NumericValue",
			value = args.experience,
		})
	end

	-- No hud note required, just start playing the effect and open the menu
	if args.screen_type == c_LockBoxScreenType then
		g_NoteId = g_NoteId + 1
		local id = tostring(g_NoteId)
		d_Rewards[id] = args

		PlayLockBoxEffect(id)
		return
	end

	CreateHudNote(args)
end

function OnLootCollected(args)
	Debug.Event(args)
	if args.rewardType == "match_reward" then
		args.itemInfo = Game.GetItemInfoByType(args.itemTypeId, args.modules)
		if not d_Rewards["foster"] then
			d_Rewards["foster"] = {rewards={}}
		end
		table.insert(d_Rewards["foster"].rewards, args)
	end
	if g_fostermsg and ( not g_fosterloot ) then
		g_fosterloot = true
		Component.PostMessage(g_fostermsg, "loot_found")
	end
end

function OnPlayerReady()
	-- Reloadui Catch
	OnEnterZone()
end

function OnEnterZone()
	-- Some zones return as valid PVP Matches (Melding Tornado Bubble)
	d_Rewards["foster"] = {rewards={}}
	g_fosterloot = false
end

function OnMessage(args)
	if args.type == "foster" then
		local info = jsontotable(args.data)
		g_fostermsg = info.message
		FosterRewardDisplay(info.foster)
	elseif args.type == "release" then
		ReleaseFoster()
	elseif args.type == "select" then
		DisplayFosterRewards()
	elseif args.type == "endanimation" then
	
	



	end
end

function OnOpen()
	PanelManager.OnShow(FRAME)
	Component.SetInputMode("cursor")
	w_ItemToolTip = LIB_ITEMS.CreateToolTip(TOOLTIP_CONTAINER)
	w_ItemToolTip.GROUP:SetDims("top:0; left:0; width:300; height:300")

	--handle CAIS states
	local state, remaining_secs = Player.GetCAISStatus()
	g_CAISState = state
end

function OnClose()
	if g_paperdollInst then
		Paperdoll.Delete(g_paperdollInst)
		g_paperdollInst = nil
	end

	PAPERDOLL_FRAME:Hide()
end

function OnEscape()
	-- ManualCloseWindow()
end

function OnSystemUIOpened(args)
	if args ~= nil and args.Icon == "map" then
		OnCloseRequest()
	end
end

function OnCloseRequest()
	ClaimButtonClick()
end

-- ------------------------------------------
-- GENERAL FUNCTIONS
-- ------------------------------------------
function OpenWindow(lockbox)
	FRAME:EnableClose(false)
	FRAME:Show()

	if not lockbox then
		System.PlaySound("Play_UI_RewardScreenOpen")
	end

	g_LeftSound = lockbox and "Play_SFX_UI_Lockbox_UserSlide" or "Play_UI_StatsAward"
	g_RightSound = lockbox and "Play_SFX_UI_Lockbox_RewardSlide" or "Play_UI_RewardsAward"

	AnimateScreen()
end

function ManualCloseWindow()
	-- FRAME:Hide()
end

function FosterRewardDisplay(panel)
	RIGHTGROUP:GetContainer():SetDims("dock:fill")
	Component.FosterWidget(RIGHTGROUP, panel, "full")
	g_fostered = true
end

function ReleaseFoster()
	Component.FosterWidget(RIGHTGROUP, nil)
	RIGHTGROUP:GetContainer():SetDims(RIGHTGROUP:GetInitialDims())
	g_fostered = false
end

function FosterStandby(reward)
	d_Rewards["foster"] = reward
end

function CreateHudNote(reward)

	g_NoteId = g_NoteId + 1
	local id = tostring(g_NoteId)
	d_Rewards[id] = reward
	local note = HudNote.Create()
	note:SetTitle(reward.title, Component.LookupText("SHOW_REWARD_SCREEN"))
	note:SetDescription(Component.LookupText("SHOW_REWARD_SCREEN"))
	note:SetIconTexture("icons", "WarEffort")
	note:SetTags({"mission"})
	note:SetPrompt(1, Component.LookupText("LOBBY_NOTE_PROMPT_SHOW"), ShowScreen, id)
	note:SetPrompt(2, Component.LookupText("ABANDON"), AbandonScreen, id)
	note:SetTimeout(c_NoteTimeout, AbandonScreen, id)
	note:SetPopupSound("Play_UI_RewardNotification")
	note:Post()
	AddHudNote(note, id)
end

function ShowScreen(id, lockbox)
	if g_fostered then
		ReleaseFoster()
	end
	RemoveHudNote(id)
	local screen = d_Rewards[id]
	local rewards = {}
	local reward_references = {}
	for _, reward in ipairs(screen.rewards) do
		local reference = tostring(reward.itemTypeId)..tostring(reward.modules)
		if reward_references[reference] then
			local tbl = rewards[reward_references[reference]]
			tbl.quantity = (tbl.quantity or 1) + (reward.quantity or 1)
			if reward.boosted then
				tbl.boosted = (tbl.boosted or 0) + reward.boosted
			end
		else
			reward_references[reference] = #rewards + 1
			reward.itemInfo = Game.GetItemInfoByType(reward.itemTypeId, reward.modules)
			reward.is_currency = Game.IsItemOfType(reward.itemTypeId, c_CurrencyTypeId)
			table.insert(rewards, reward)
		end
	end
	screen.rewards = rewards
	table.sort(screen.rewards, SortRewards)
	Debug.Table("SortedRewards:", screen.rewards)
	ClearData()
	UpdateHeaderName(screen.title)
	g_AnimationQueue = {}

	g_CAISState = Player.GetCAISStatus()

	if not screen.stats or #screen.stats == 0 then
		LEFTGROUP:GetContainer():Hide()
		STATSCOLUMNTITLE:Hide()
		DIVIDER:Hide()
		FRAME:SetDims(FRAME_DIMENSIONS_ONECOLUMN)
	else
		LEFTGROUP:GetContainer():Show()
		STATSCOLUMNTITLE:Show()
		DIVIDER:Show()
		FRAME:SetDims(FRAME_DIMENSIONS_NORMAL)
		DisplayStats(screen.stats)
	end

	DisplayRewards(screen.rewards)
	AdjustFrameHeight()

	OpenWindow(lockbox)

	g_StoredRewardID = id
end

function UpdateHeaderName(title)
	if not title or title == "nil" or title == "" then
		title = Component.LookupText("REWARDS") or "REWARDS"
	end
	HEADER_TEXT:SetText(tostring(title))
	
	--resize the header art
	local HEADER_LEFT = HEADER:GetChild("art_left")
	local HEADER_CENTER = HEADER:GetChild("art_center")
	local HEADER_RIGHT = HEADER:GetChild("art_right")
	local GLOW = HEADER:GetChild("glow")
	local dims = HEADER_TEXT:GetTextDims()
	HEADER_CENTER:SetDims("center-x:50%; center-y:50%; height:72; width:"..tostring(math.max(100, dims.width -125)))
	HEADER_LEFT:SetDims("center-y:50%; width:125; height:72; center-x:50%-"..tostring((math.max(225,dims.width)) / 2))
	HEADER_RIGHT:SetDims("center-y:50%; width:125; height:72; center-x:50%+"..tostring((math.max(225,dims.width))/2))
	GLOW:SetDims("center-x:50%; center-y:50%; height:200; width:"..tostring(dims.width + 320))
end


function AnimateScreen()
	local queue = g_AnimationQueue[1]
	if queue then
		table.remove(g_AnimationQueue, 1)
		local delay = 0
		if queue.group == "stat" then
			delay = AnimateInRow(LEFTGROUP, queue.WIDGET, c_StatHeight, g_LeftSound)
		elseif queue.group == "reward" then
			delay = AnimateInRow(RIGHTGROUP, queue.WIDGET, c_RewardHeight, g_RightSound)
		end
		if #g_AnimationQueue > 0 then
			cb_AnimationQueue:Reschedule(delay + c_DelayBuffer)
		end
	end
end

function ClaimButtonClick()
	ClaimRewards(g_StoredRewardID)
	
	-- Close the window
	if id then
		d_Rewards[id] = nil
	end
	PanelManager.OnHide(FRAME)
	Component.SetInputMode(nil)
	ClearData()
	if w_ItemToolTip then
		HideToolTip()
		w_ItemToolTip:Destroy()
		w_ItemToolTip = nil
	end

	FRAME:Hide() -- fail safe in case for some reason the stuff above doesn't close the window for whatever reason
end

function AbandonScreen(id)
	RemoveHudNote(id)
	ClaimRewards(id)
	d_Rewards[id] = nil
end

function DisplayStats(stats)
	if not stats then return end
	if stats then
		for i, tbl in ipairs(stats) do
			local GROUP = Component.CreateWidget("StatEntry", FOSTER_GRP)-->?
			GROUP:SetDims("left:-100%; width:100%; top:_; height:" .. c_StatHeight)
			GROUP:SetParam("alpha", 0)
			GROUP:GetChild("Stat"):SetText(tbl.title)

			if g_CAISState == "FATIGUED" or g_CAISState == "UNHEALTHY" then
				GROUP:GetChild("Background"):SetTexture("BackgroundRed")
				GROUP:GetChild("Stat"):SetParam("color","hostile")
				GROUP:GetChild("Value"):SetDims("left:60%+5; top:10; right:100%-5; bottom:100%-15;")
				GROUP:GetChild("Value"):SetParam("color","hostile")
				GROUP:GetChild("Fatigued"):Show()
				GROUP:GetChild("Fatigued"):SetTextKey(g_CAISState == "FATIGUED" and "CAIS_FATIGUE" or "CAIS_UNHEALTHY")
			end
			if (tbl.type == "Percent") then
				GROUP:GetChild("Value"):SetText(unicode.format("%0.1f", (tbl.value*100)).."%")
			elseif (tbl.type == "Time") then
				GROUP:GetChild("Value"):SetText(GetTimeString(tbl.value))
			else
				GROUP:GetChild("Value"):SetText(tbl.value)
			end

			table.insert(g_AnimationQueue, {WIDGET=GROUP,group="stat"})
			g_StatHeight = g_StatHeight + c_StatHeight
		end
	end
end

function ClaimRewards(id)
	local rewards = d_Rewards[id]
	if rewards and rewards.completion_id then
		Player.AcceptRewards(rewards.completion_id)
	end
end

function DisplayRewards(rewards)
	if rewards then
		if #rewards < 1 and (g_CAISState == "FATIGUED" or g_CAISState == "UNHEALTHY") then
			table.insert(rewards, {static=true, text=Component.LookupText("CAIS_DESC_UNHEALTHY")})
		end

		local insert_pos = #g_AnimationQueue+1;	-- push in reverse order
		for i, reward in ipairs(rewards) do
			--Group
			local REWARD = {GROUP = Component.CreateWidget("RewardEntry", FOSTER_GRP)}
			REWARD.GROUP:SetDims("left:100%; width:100%; top:_; height:" .. c_RewardHeight)
			REWARD.ITEMCARDGROUP = REWARD.GROUP:GetChild("Foreground.Icon")
			REWARD.TEXT = REWARD.GROUP:GetChild("Foreground.Text.Title")
			REWARD.QUANTITY = REWARD.GROUP:GetChild("Foreground.Text.Subtitle")
			local color = reward.itemInfo and LIB_ITEMS.GetItemColor(reward.itemInfo) or "white"

			if g_CAISState == "FATIGUED" or g_CAISState == "UNHEALTHY" then
				REWARD.GROUP:GetChild("Background"):SetTexture("BackgroundRed")
				REWARD.GROUP:GetChild("Swipe"):SetTexture("SwipeRed")
				REWARD.GROUP:GetChild("Glow"):SetTexture("GlowRed")
				color = "hostile"
				REWARD.QUANTITY:SetTextColor("hostile")
				REWARD.ITEMCARDGROUP:SetParam("tint", "hostile")
				REWARD.GROUP:GetChild("Fatigued"):Show()
				REWARD.GROUP:GetChild("Fatigued"):SetTextKey(g_CAISState == "FATIGUED" and "CAIS_FATIGUE" or "CAIS_UNHEALTHY")
			elseif unicode.lower(color) == "rare" or unicode.lower(color) == "epic" or unicode.lower(color) == "legendary" then
				REWARD.GROUP:GetChild("Background"):SetTexture("BackgroundPurple")
				REWARD.GROUP:GetChild("Swipe"):SetTexture("SwipePurple")
				REWARD.GROUP:GetChild("Glow"):SetTexture("GlowPurple")
			end

			REWARD.ITEMCARDGROUP:Show(not reward.static)
			if reward.static then
				REWARD.TEXT:SetText(reward.text or "")
				REWARD.TEXT:SetTextColor(color)
			else
				REWARD.ITEMCARD = ItemCard.Create(REWARD.ITEMCARDGROUP)

				--ItemCard
				REWARD.ITEMCARD:SetDims("dock:fill")
				REWARD.ITEMCARD:ForceLargeIcon(true)
				REWARD.ITEMCARD:LoadItem(reward.itemInfo)
				REWARD.ITEMCARD:HideBackPlate(reward.is_currency)
				--Quantity
				if reward.quantity and (reward.quantity > 1 or reward.itemInfo.flags.resource) then
					local quantityStr = ""
					if reward.boosted and reward.boosted > 0 then
						quantityStr = Component.LookupText("QUANTITY_FORMAT_WITH_BONUS", reward.quantity-reward.boosted, reward.boosted)
					else
						quantityStr = Component.LookupText("QUANTITY_FORMAT", reward.quantity)
					end
					
					REWARD.QUANTITY:SetText(quantityStr)
				end
				reward.quantity = nil

				local text = ""
				--Name
				if reward.itemInfo.required_level and reward.itemInfo.required_level > 1 then
					text = text .. "["..reward.itemInfo.required_level.."] "
				end
				text = text .. LIB_ITEMS.GetBasicName(reward.itemInfo)
				REWARD.TEXT:SetText(text)
				REWARD.TEXT:SetTextColor(color)
			end
			
			local height = REWARD.TEXT:GetTextDims().height;
			REWARD.TEXT:SetDims("top:_; left:_; width:_; height:" .. height)
			table.insert(g_AnimationQueue, insert_pos, {WIDGET=REWARD.GROUP,group="reward",reward_info=reward,REWARD=REWARD})

			g_RewardHeight = g_RewardHeight + c_RewardHeight
		end
	end
end

function AnimateInRow(ROWSCROLLER, GROUP, height, sound)
	GROUP:SetParam("alpha", 0)

	local ROW = ROWSCROLLER:AddRow(GROUP, 1)
	ROWSCROLLER:UpdateSize()
	ROW:UpdateSize({height=0}, 0)
	ROW:UpdateSize({height=height}, c_RowMoveDownSpeed)

	callback( function()
		GROUP:ParamTo("alpha", 1, c_StatFadeInSpeed/2, 0, "smooth")
		GROUP:MoveTo("left:0; top:_; height:_; width:_;", c_StatFadeInSpeed, 0, "smooth")

		callback( function()
			GROUP:GetChild("Swipe"):ParamTo("alpha", 0, c_GlowFadeIn)
			GROUP:GetChild("Glow"):QueueParam("alpha", 1, c_GlowFadeIn, 0, "ease-in")
			GROUP:GetChild("Glow"):QueueParam("alpha", 0, c_GlowFadeIn, c_GlowFadeIn, "ease-out")
		end, nil, c_StatFadeInSpeed)

		System.PlaySound(sound)
	end, nil, c_RowMoveDownSpeed)

	return c_RowMoveDownSpeed + c_StatFadeInSpeed + c_GlowFadeIn
end

function ClearData()
	LEFTGROUP:Reset()
	RIGHTGROUP:Reset()
	g_RewardHeight = 0
	g_StatHeight = 0
	g_AnimationQueue = {}
	cb_AnimationQueue:Cancel()
end

function DisplayFosterRewards()
	ClearData()
	g_AnimationQueue = {}
	for _, reward in ipairs(d_Rewards["foster"].rewards) do
		reward.itemInfo = Game.GetItemInfoByType(reward.itemTypeId, reward.modules)
		reward.is_currency = Game.IsItemOfType(reward.itemTypeId, c_CurrencyTypeId)
	end
	table.sort(d_Rewards["foster"].rewards, SortRewards)
	DisplayRewards(d_Rewards["foster"].rewards)
	AnimateScreen()
	d_Rewards["foster"] = {rewards={}}
end

function ShowToolTip(itemInfo)
	if not w_ItemToolTip then
		return nil
	end
	w_ItemToolTip:DisplayInfo(itemInfo)
	local args = w_ItemToolTip:GetBounds()
	args.delay=0.2
	Tooltip.Show(w_ItemToolTip.GROUP, args)
end

function HideToolTip()
	Tooltip.Show(nil)
end

-- ------------------------------------------
-- UTILITY/RETURN FUNCTIONS
-- ------------------------------------------
function AdjustFrameHeight()
	local _, screen_height = Component.GetScreenSize(true)
	g_MaxHeight = screen_height * 0.7
	local maxScrollerHeight = math.max(g_StatHeight, g_RewardHeight)
	if maxScrollerHeight + c_FramingHeight <= g_MaxHeight then
		FRAME:SetDims("center-y:_; height:"..maxScrollerHeight + c_FramingHeight)
	else
		FRAME:SetDims("center-y:_; height:"..g_MaxHeight)
	end
end

function AddHudNote(note, id)
	if g_HudNotes[id] then
		warn("Note already exists")
	else
		g_HudNotes[id] = note
	end
end

function RemoveHudNote(id)
	if g_HudNotes[id] then
		g_HudNotes[id]:Remove()
		g_HudNotes[id] = nil
	end
end

function SortRewards(a,b)
	local a_quantity = a.quantity or 1
	local b_quantity = b.quantity or 1
	if a.is_currency ~= b.is_currency then
		return b.is_currency
	elseif a.itemInfo.type ~= b.itemInfo.type then
		return (c_typeSorting[a.itemInfo.type] or c_typeSorting.default) > (c_typeSorting[b.itemInfo.type] or c_typeSorting.default)
	elseif a.rarity and b.rarity then
		return c_raritySorting[a.itemInfo.rarity] < c_raritySorting[b.itemInfo.rarity]
	elseif a_quantity ~= b_quantity then
		return a_quantity < b_quantity
	else
		return a.itemInfo.name < b.itemInfo.name
	end
end

function GetTimeString(total)
	local seconds = total % 60
	local minutes = math.floor(total / 60) % 60
	local hours = math.floor(total / 3600)
	if hours > 0 then
		return unicode.format("%02d:%02d:%02d", hours, minutes, seconds)
	elseif minutes > 0 then
		return Component.LookupText("TIME_IN_MINUTES_AND_SECONDS", minutes, unicode.format("%0.0f", seconds))
	else
		return Component.LookupText("TIME_IN_SECONDS", unicode.format("%0.01f", seconds))
	end
end

function PlayLockBoxEffect(id)
	FRAME:EnableClose(false)
	FRAME:Show()

	FRAME:SetParam("alpha", 0)

	PAPERDOLL_FRAME:Show()
	local PAPERDOLL_ART = PAPERDOLL_FRAME:GetChild("LockboxPaperdoll")
	local bounds = PAPERDOLL_ART:GetBounds()

	if g_paperdollInst then
		Paperdoll.Delete(g_paperdollInst)
		g_paperdollInst = nil
	end

	local subgroup = 0
	local quality = d_Rewards[id].display_quality or ""
	if unicode.lower(quality) == "rare" then
		subgroup = 1
	elseif unicode.lower(quality) == "epic" then
		subgroup = 2
	elseif unicode.lower(quality) == "legendary" then
		subgroup = 3
	end

	g_paperdollInst = Paperdoll.Create("Lockbox")
	g_paperdollInst.LoadVisualInfoGroup(c_LockBoxAnimID, subgroup)
	g_paperdollInst.SetTextureSize(bounds.width * c_PaperdollResMulti, bounds.height * c_PaperdollResMulti)
	g_paperdollInst.SetDisplayLod('local_player')
	g_paperdollInst.Center("fit", {x=0, y=5, z=0}, 0.5)
	g_paperdollInst.SetRotation({x=-30, y=0, z=0})
    g_paperdollInst.SetCubicEnvironmentMap("engine/textures/default_cube.dds")

	local texName = g_paperdollInst.GetTexture()
    PAPERDOLL_ART:SetTexture(texName)

    g_paperdollInst.SendAnimationRequest("Open")

    System.PlaySound("Play_SFX_UI_Lockbox_Open")

	callback( function(id)
		FRAME:ParamTo("alpha", 1, c_FrameFadeInTime)
		ShowScreen(id, true)
	end, id, c_LockBoxScreenDelay)
end




























































