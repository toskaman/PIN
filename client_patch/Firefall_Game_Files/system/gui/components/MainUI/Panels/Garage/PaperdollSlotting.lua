
-- ------------------------------------------
-- PaperdollSlotting
--   by: Paul Schultz
-- ------------------------------------------

--require "unicode"
--require "math"
require "table"
require "string"

require "lib/lib_Attract"
require "lib/lib_ChatLib";
require "lib/lib_ContextualMenu"
require "lib/lib_Debug"
require "lib/lib_ItemCard"
require "lib/lib_Items"
require "lib/lib_PanelManager"
require "lib/lib_ProgressBar"
require "lib/lib_Slash"
require "lib/lib_Tooltip"
require "lib/lib_WebCache";
require "lib/lib_Unlocks"
require "./PanelHelper"
require "lib/lib_Callback2"
require "lib/lib_InputIcon";
require "lib/lib_Liaison"
require "lib/lib_SubTypeIds"
require "lib/lib_PVPRank"

Debug.EnableLogging(false);

-- ------------------------------------------
-- CONSTANTS
-- ------------------------------------------
local MAIN = Component.GetFrame("main");
local FOSTER = Component.GetWidget("foster");
local GEAR_SLOTS_CONTAINER = Component.GetWidget("gearSlotsContainer");

local CHARACTER_INFO_GROUP = Component.GetWidget("charInfoGroup")
local PAPERDOLL_LEVEL_GROUP = Component.GetWidget("paperdollLevelGroup");
local PLAYER_LEVEL_TEXT = PAPERDOLL_LEVEL_GROUP:GetChild("frameLevel");
local PLAYER_EFFECTIVE_LEVEL_TEXT = PAPERDOLL_LEVEL_GROUP:GetChild("effectiveFrameLevel");
local PLAYER_EFFECTIVE_LEVEL_CHEVRON = PAPERDOLL_LEVEL_GROUP:GetChild("leveldown");

local PAPERDOLL = Component.GetWidget("preview")
local PAPERDOLL_GLOW = Component.GetWidget("previewGlow")
local PAPERDOLL_FOCUS = Component.GetWidget("paperdollfocus")
local CHAR_NAME = Component.GetWidget("charName");
local DAIS = Component.GetWidget("characterDais")
local REPAIR = Component.GetWidget("repairWarningGroup")
local REPAIR_VIS_GROUP = Component.GetWidget("repairWarningVisGroup")
local REPAIR_GLOW = Component.GetWidget("RepairRedGlow")
local REPAIR_FB = Component.GetWidget("characterRepair")

local BUTTON_GROUP = Component.GetWidget("ButtonGroup")
local BUTTON_GROUP_BG = Component.GetWidget("ButtonGroupBG")
local PAINT_SHOP_BUTTON = Component.GetWidget("paintShopButtonHolder");
local PAINT_SHOP_ICON = Component.GetWidget("PaintShopIcon")
local NEW_YOU_BUTTON = Component.GetWidget("newYouButtonHolder");
local NEW_YOU_ICON = Component.GetWidget("NewYouIcon")
local REPAIR_BUTTON = Component.GetWidget("repairButtonHolder");
local BATTLEFRAMES_BUTTON = Component.GetWidget("battleframesButtonHolder");
local LOADOUT_TOGGLE = Component.GetWidget("LoadoutToggle")

local TITLE_DROPDOWN = Component.GetWidget("titleDropdownHolder");
TITLE_DROPDOWN:SetFocusable(false)

--local BATTLEFRAME_NAME = Component.GetWidget("battleframeName");
local BATTLEFRAME_ICON = Component.GetWidget("battleframeIcon");

local COMBAT_WARNING = Component.GetWidget("combatWarning")

-- Power Rating box
local POWER_RATING_BOX = Component.GetWidget("powerRatingBox")
local POWER_RATING_TEXT_HOLDER = Component.GetWidget("PRTextContainer")
local POWER_RATING_TEXT = Component.GetWidget("powerRating")
local POWER_RATING_TEXT_FX = Component.GetWidget("powerRatingFX")
local POWER_RATING_LABEL = Component.GetWidget("powerRatingLabel")
local EQUIPMENT_SCORE_TEXT_HOLDER = Component.GetWidget("ESTextContainer")
local EQUIPMENT_SCORE_TEXT = Component.GetWidget("equipmentScore")
local EQUIPMENT_SCORE_TEXT_FX = Component.GetWidget("equipmentScoreFX")
local EQUIPMENT_SCORE_LABEL = Component.GetWidget("equipmentScoreLabel")
local POWER_RATING_TOOLTIP_FOCUS = Component.GetWidget("TooltipFocus")

-- PVP Rank box
local PVP_RANK_BOX = Component.GetWidget("PVPRankBox")
local PVP_RANK_TEXT = Component.GetWidget("PVPRank")
local PVP_TITLE = Component.GetWidget("PVPTitle")
local PVP_ICON = Component.GetWidget("PVPIcon")
local PVP_RANK_TOOLTIP_FOCUS = Component.GetWidget("TooltipFocusPVP")

-- Stats Componecnts --
local STATS_HOLDER = Component.GetWidget("paperdollStatsHolder")
local STATS_BUTTON = Component.GetWidget("paperdollStatsButton");
local STATS_BTN_BG = STATS_BUTTON:GetChild("paperdollStatsButtonBG")

local STATS_SCROLLER = Component.GetWidget("StatsScrollBar")
local STATS_FOCUS = Component.GetWidget("StatsFocus")
local STATS_LIST = nil

local DRAG_ITEM_TYPE = "item_sdb_id"
local DRAG_ORIGIN = "paperdollslotting"

local MODE_OFF = 0
local MODE_ON = 1

local LOADOUT_PVP = 2
local LOADOUT_PVE = 1

local c_POWER_RATING_STAT_ID = 1451

local g_MODE = MODE_OFF
local g_URL_GARAGE_SLOTS = nil
local g_URL_FRAME_SALE = nil

local g_localDragInfo = nil;

local g_mousingOverPaperdoll = false
local g_rotatingPaperdoll = false
local g_lowDurability = false
local g_powerRating = 0
local g_powerRatingTarget = 0
local g_PRAnimSpeed = 1
local cb_PRUpdate = nil
local g_equipmentScore = 0
local g_equipmentScoreTarget = 0
local g_ESAnimSpeed = 1
local cb_ESUpdate = nil

local PRIVATE = {}
local DDAS_OR_DDES_API = {}
local DDAS_API = {}
local DDES_API = {}

local SOUND_BUTTON_CLICK = "Play_UI_Beep_13"
local SOUND_STATS_CLICK = "Play_UI_Beep_10"
local SOUND_TITLE_CLICK = "Play_UI_Beep_11"
local SOUND_ABILITY_DROP = "Play_UI_Garage_PowerUpgrade"
local SOUND_EQUIP_SUCCESS = "Play_UI_Beep_13"

-- for paperdoll

local PAPERDOLL_RES_MULTI = 1.2
local PAPERDOLL_SPIN_RATE = 0
local PAPERDOLL_ROTATION = 15
local PAPERDOLL_POSITION = {0, 0, 0}
local PAPERDOLL_EMOTE = "calm"
local PAPERDOLL_SCALE = 0.8

-- drag-rotation support
local PAPERDOLL_ROTATION_PER_DX = 0.7;
local PAPERDOLL_SPIN_DECAY_FREQ = 0.1
local PAPERDOLL_SPIN_PER_ROTATION = 20;
local PAPERDOLL_SPIN_RATE_PER_DX = PAPERDOLL_ROTATION_PER_DX * PAPERDOLL_SPIN_PER_ROTATION;
local PAPERDOLL_NUM_DX_SAMPLES_FOR_SPIN = 3

local g_Paperdoll_spin_state = {
	last_x = nil;
	last_dx = {};
	last_rotation = PAPERDOLL_ROTATION;
	cb_spin = nil;
};

-- speed at which buttons that display over the paperdoll fade in/out when spinning starts/stops
local c_BtnFadeOutTime = 0.3
local c_IconFadeOutTime = 0.5
local c_BtnFadeInTime = 0.3
local c_BtnFadeInDelay = 0.2
local c_IconFadeInTime = 0.3
local c_BtnHideDelay = 0.5
local c_GlowSpeed = 0.7
local c_GlowHold = 0.35
local c_GlowDelay = 1
local c_PRUpdateAccel = 1.05
local c_PRDefaultSpeed = 0.16

local STATS_SLIDE_DUR = 0.3
local STATS_FADE_DUR = 0.2
local STATS_PANEL_HEIGHT = 435
local c_Stats = {}

--item attribute
c_Stats[1395] = true --Bonus Health Percent
c_Stats[1372] = true --Ammo Capacity Bonus
c_Stats[1745] = true --Melee Damage Bonus Multiplier
c_Stats[1746] = true --Grenade Damage Bonus
c_Stats[1451] = true --Power Rating
c_Stats[6] = true --Health
c_Stats[7] = true --Health Regen
c_Stats[12] = true --Run Speed
c_Stats[1377] = true --Sprint Speed
c_Stats[35] = true --Jet Energy
c_Stats[5] = true --Jet Energy Recharge
c_Stats[9] = true --Jump Height
c_Stats[1439] = true --Melee Damage
c_Stats[1370] = true --Weapon Reload Speed increase
c_Stats[1367] = true --Weapon Switch Speed Bonus

--attribute categories
c_Stats[10002] = true --Weapon Spread Rating
c_Stats[10004] = true --Weapon Area Rating
c_Stats[10019] = true --Weapon Range Rating
c_Stats[10035] = true --Weapon Handling Rating
c_Stats[10034] = true --Critical Damage
c_Stats[10007] = true --Ability Recharge Rating
c_Stats[10008] = true --Ability Potency Rating
c_Stats[10011] = true --Ability Range Rating
c_Stats[10045] = true --Ability Area Rating
c_Stats[10052] = true --Health Regen % bonus

local c_WeaponStatValues = {}
c_WeaponStatValues["Headshot Damage"] = true
c_WeaponStatValues["Weapon Damage "] = true
c_WeaponStatValues["Rate of Fire"] = true
c_WeaponStatValues["Weapon Range "] = true
c_WeaponStatValues["Weapon Chargeup"] = true
c_WeaponStatValues["Weapon Spread"] = true
c_WeaponStatValues["Weapon Reload Speed"] = true
c_WeaponStatValues["Weapon Scope Zoom"] = true


local c_PixelsPerScroll	 = 42

local MIN_GEM_SLOTS = 0;
local MAX_GEM_SLOTS = 3;

local GEAR_SLOT_FRAME = 0;
local GEAR_SLOT_PRIMARY_WEAPON = 1;
local GEAR_SLOT_SECONDARY_WEAPON = 2;


-- other famous colors from the style guide:
local YES_DO =					"#328D43"
local NO_DONT =					"#BF2E49"
local YOU_COULD =				"#2E98BF"
local SOON_BAD =				"#B99012"
local REPAIR_WARNING =			"#B99012"
local BROKEN_ITEM =				"#BF2E49"
local PERFECTLY_GOOD_ITEM =		"#FFFFFF"

local SLOT_TYPE_INFO = {
	[1]		= {type="weapon",		display=true,	ability = false,	loc_key="SIGNATURE_WEAPON",		is_visual = false,	dims="width:_;height:_;left:10;top:43", leftArrow=false, rightArrow=false, leftBracket=true, rightBracket=false, pvpDisabled=true},
	[2]		= {type="weapon",		display=true,	ability = false,	loc_key="SECONDARY_WEAPON",		is_visual = false,	dims="width:_;height:_;left:10;top:143", leftArrow=false, rightArrow=false, leftBracket=true, rightBracket=false},
	[6]		= {type="ability",		display=true,	ability = true,		loc_key="HKM_ABBR",				is_visual = false,	dims="center-x:362; center-y:100%-62;height:_; width:_", hkm=true, abilityNum=4},
	[7]		= {type="ability",		display=true,	ability = true,		loc_key="ABILITY_1",			is_visual = false,	dims="center-x:64; center-y:100%-62;height:_; width:_", hkm=false, abilityNum=1},
	[8]		= {type="ability",		display=true,	ability = true,		loc_key="ABILITY_2",			is_visual = false,	dims="center-x:160; center-y:100%-62;height:_; width:_", hkm=false, abilityNum=2},
	[9]		= {type="ability",		display=true,	ability = true,		loc_key="ABILITY_3",			is_visual = false,	dims="center-x:264; center-y:100%-62;height:_; width:_", hkm=false, abilityNum=3},
	[10]	= {type="passive",		display=false,	ability = false,	loc_key="SPECIALTY",			is_visual = false,	dims="width:_;height:_;right:100%-40;center-y:50%", leftArrow=false, rightArrow=false, leftBracket=false, rightBracket=false},
	[116]	= {type="torso",		display=true,	ability = false,	loc_key="BATTLEFRAME_CORE",		is_visual = false,	dims="width:_;height:_;right:100%-91;top:143", leftArrow=false, rightArrow=false, leftBracket=false, rightBracket=false, pvpDisabled=true},
	[122]	= {type="ability",		display=true,	ability = false,	loc_key="AUXILIARY_WEAPON",		is_visual = false,	dims="width:_;height:_;left:83;top:143", leftArrow=false, rightArrow=false, leftBracket=false, rightBracket=false, hotkey="MeleeAttack", hotkeyCat="Combat"},
	[123]	= {type="medical",		display=true,	ability = false,	loc_key="BATTLEFRAME_MEDICAL",	is_visual = false,	dims="width:_;height:_;left:10;top:368", leftArrow=false, rightArrow=false, leftBracket=true, rightBracket=false, hotkey="MedicalSystem", hotkeyCat="Combat", pveOnly=true},
	[124]	= {type="head",			display=true,	ability = false,	loc_key="BATTLEFRAME_HEAD",		is_visual = false,	dims="width:_;height:_;right:100%-91;top:43", leftArrow=false, rightArrow=false, leftBracket=false, rightBracket=false, pvpDisabled=true},
	[126]	= {type="arms",			display=true,	ability = false,	loc_key="BATTLEFRAME_ARMS",		is_visual = false,	dims="width:_;height:_;right:100%-91;top:268", leftArrow=false, rightArrow=false, leftBracket=false, rightBracket=false, pvpDisabled=true},
	[127]	= {type="legs",			display=true,	ability = false,	loc_key="BATTLEFRAME_LEGS",		is_visual = false,	dims="width:_;height:_;right:100%-91;top:368", leftArrow=false, rightArrow=false, leftBracket=false, rightBracket=false, pvpDisabled=true},
	[128]	= {type="reactor",		display=true,	ability = false,	loc_key="BATTLEFRAME_REACTOR",	is_visual = false,	dims="width:_;height:_;right:100%-18;top:143", leftArrow=false, rightArrow=false, leftBracket=false, rightBracket=true, pvpDisabled=true},
	[129]	= {type="OS",			display=true,	ability = false,	loc_key="BATTLEFRAME_OS",		is_visual = false,	dims="width:_;height:_;right:100%-18;top:43", leftArrow=false, rightArrow=false, leftBracket=false, rightBracket=true, pvpDisabled=true},
	[130]	= {type="gadget1",		display=true,	ability = false,	loc_key="BATTLEFRAME_GADGET",	is_visual = false,	dims="width:_;height:_;right:100%-18;top:268", leftArrow=false, rightArrow=false, leftBracket=false, rightBracket=true, pvpDisabled=true},
	[137]	= {type="gadget2",		display=true,	ability = false,	loc_key="BATTLEFRAME_GADGET",	is_visual = false,	dims="width:_;height:_;right:100%-18;top:368", leftArrow=false, rightArrow=false, leftBracket=false, rightBracket=true, pvpDisabled=true},
	[157]	= {type="vehicle",		display=true,	ability = false,	loc_key="VEHICLE",				is_visual = true,	dims="width:_;height:_;left:10;top:268", leftArrow=false, rightArrow=false, leftBracket=true, rightBracket=false, hotkey="CalldownLGV", hotkeyCat="Interface", pveOnly=true},
	[158]	= {type="glider",		display=true,	ability = false,	loc_key="BATTLEFRAME_GLIDER",	is_visual = true,	dims="width:_;height:_;left:83;top:268", leftArrow=false, rightArrow=false, leftBracket=false, rightBracket=false, hotkey="CallDownGlider", hotkeyCat="Interface", pveOnly=true},
	--[159]	= {type="pvpitem",		display=true,	ability = false,	loc_key="PVP_CONSUMABLE",		is_visual = true,	dims="width:_;height:_;left:10;top:268", leftArrow=false, rightArrow=false, leftBracket=true, rightBracket=false, pvpOnly=true},
}

-- ------------------------------------------
-- VARIABLES
-- ------------------------------------------
local d_titles = {} -- player's unlocked titles
local d_charId = nil;
local d_playerFrameLevel = 0;

local g_Mode = MODE_OFF;

local g_paperdollInst = nil
local g_dragDropSlots = {}
local g_TerminalId = nil
local g_PowerRatingFXTimer = 0
local g_EquipmentScoreFXTimer = 0

local g_ScrollAmount = 0

local cb_buttonFadeIn = nil
local cb_buttonHideDelay = nil
local cb_statBtnHideDelay = nil
local cb_repairGlowCycle = nil

-- paperdoll

-- stats panel
local g_deletableStatsPieces = {}
local g_statsPanelVisible = false;
local g_statUpdateQueued = false
local g_statsDirty = true

--variables used during the tutorial
local g_IsTutorial = false
local g_TutorialEncounterID
local g_TutorialItemID
local g_TutorialSlotID
local cb_ArrowAnimLoop
local g_IsRepairTutorial = false

local g_CurrentLoadout = nil
local g_CurLoadoutType = LOADOUT_PVE
local g_PvPBadge


-- ------------------------------------------
-- EVENT FUNCTIONS
-- ------------------------------------------
function OnComponentLoad()
	Unlocks.Subscribe("certificate")
	Unlocks.Subscribe("titles")
	Unlocks.OnUpdate("titles", PRIVATE.UpdateTitleDropdown)
	
	for slotId,slotInfo in pairs(SLOT_TYPE_INFO) do
		Debug.Log("### creating slot "..Component.LookupText(SLOT_TYPE_INFO[slotId].loc_key));
		local constructedDragDropSlot = nil;
		
		if (slotInfo.display) then
			if (slotInfo.ability) then
				constructedDragDropSlot = ConstructDragDropAbilitySlot(GEAR_SLOTS_CONTAINER, slotId);
				
				constructedDragDropSlot.GROUP:SetDims(slotInfo.dims);
				constructedDragDropSlot:SetSlotNum(slotInfo.abilityNum);
				
				if (slotInfo.hkm) then
					constructedDragDropSlot:SetHKM(true);
					constructedDragDropSlot:SetTitle(Component.LookupText("HKM"));
				else
					constructedDragDropSlot:SetTitle(Component.LookupText("ABILITY"));
				end
			else
				constructedDragDropSlot = ConstructDragDropEquipmentSlot(GEAR_SLOTS_CONTAINER, slotId);
				
				constructedDragDropSlot.GROUP:SetDims(slotInfo.dims);
				constructedDragDropSlot:SetSlotName(Component.LookupText(slotInfo.loc_key));
				constructedDragDropSlot:SetHotkey(slotInfo)
				
				if (slotInfo.leftArrow) then
					constructedDragDropSlot:LeftArrowOn();
				end
				
				if (slotInfo.rightArrow) then
					constructedDragDropSlot:RightArrowOn();
				end

				if slotInfo.leftBracket then
					constructedDragDropSlot:LeftBracketOn()
				end

				if slotInfo.rightBracket then
					constructedDragDropSlot:RightBracketOn()
				end

				if slotInfo.pvpOnly then
					constructedDragDropSlot.GROUP:Show(false)
				end
			end
			
			constructedDragDropSlot.isAbility = slotInfo.ability
			constructedDragDropSlot.pvpOnly = slotInfo.pvpOnly
			constructedDragDropSlot.pveOnly = slotInfo.pveOnly
			constructedDragDropSlot.pvpDisabled = slotInfo.pvpDisabled

			g_dragDropSlots[slotId] = constructedDragDropSlot
		end
	end
	
	-- paint shop button
	
	PAINT_SHOP_BUTTON:BindEvent("OnSubmit", function ()
		if g_CurLoadoutType == LOADOUT_PVP then
			Component.PostMessage("Sinvironment:main", "activatePvP", "paintshop");
		else
			Component.PostMessage("Sinvironment:main", "activatePvE", "paintshop");
		end
	end);
	PAINT_SHOP_BUTTON:BindEvent( "OnMouseEnter", function() 
			OnMouseEnterGarageRequiredButton()
			--prevent the buttons from hiding when mousing over them (leaving the background focus in the process)
			if cb_buttonHideDelay ~= nil then
				cb_buttonHideDelay:Cancel()
			end
			if cb_statBtnHideDelay ~= nil then
				cb_statBtnHideDelay:Cancel()
			end
		end)
	PAINT_SHOP_BUTTON:BindEvent( "OnMouseLeave", function()
			OnMouseLeaveGarageRequiredButton()
		end)
	
	-- new you button
	
	NEW_YOU_BUTTON:BindEvent("OnSubmit", function()
		Component.PostMessage("Sinvironment:main", "activate", "newyou");
	end);
	NEW_YOU_BUTTON:BindEvent( "OnMouseEnter", function() 
			Tooltip.Show(Component.LookupText("CUSTOMIZE_YOUR_CHARACTER")) 
			--prevent the buttons from hiding when mousing over them (leaving the background focus in the process)
			if cb_buttonHideDelay ~= nil then
				cb_buttonHideDelay:Cancel()
			end
			if cb_statBtnHideDelay ~= nil then
				cb_statBtnHideDelay:Cancel()
			end
		end);
	NEW_YOU_BUTTON:BindEvent( "OnMouseLeave", function() Tooltip.Show(nil) end);
	
	-- repair button
	REPAIR_BUTTON:BindEvent("OnSubmit", function()
		if g_IsRepairTutorial == true then
			Component.GenerateEvent("TUTORIAL_PROGRESS")
			Game.SendUIMessageToEncounter(g_TutorialEncounterID, "RepairPressed", tostring({success = true}))
			Component.GenerateEvent("START_REPAIRSHOP_TUTORIAL", {encounterID = g_TutorialEncounterID})
		end
		PanelHelper.RequestPanel("RepairShop")
	end);
	REPAIR_BUTTON:BindEvent( "OnMouseEnter", function()

			if g_CurLoadoutType == LOADOUT_PVE then
				OnMouseEnterGarageRequiredButton()
			else
				Tooltip.Show(Component.LookupText("PVP_REPAIR_UNECCESSARY")) 
			end
			--prevent the buttons from hiding when mousing over them (leaving the background focus in the process)
			if cb_buttonHideDelay ~= nil then
				cb_buttonHideDelay:Cancel()
			end
			if cb_statBtnHideDelay ~= nil then
				cb_statBtnHideDelay:Cancel()
			end
		end);
	REPAIR_BUTTON:BindEvent( "OnMouseLeave", OnMouseLeaveGarageRequiredButton);
	
	-- battleframes button
	BATTLEFRAMES_BUTTON:BindEvent("OnSubmit", function()
		Liaison.RemoteCall("Progression", "ShowProgressionLevel")
	end)
	BATTLEFRAMES_BUTTON:BindEvent( "OnMouseEnter", function()
			if g_CurLoadoutType == LOADOUT_PVP then
				Tooltip.Show(Component.LookupText("PVP_PROGRESSION_SOON")) 
			end
			--prevent the buttons from hiding when mousing over them (leaving the background focus in the process)
			if cb_buttonHideDelay ~= nil then
				cb_buttonHideDelay:Cancel()
			end
			if cb_statBtnHideDelay ~= nil then
				cb_statBtnHideDelay:Cancel()
			end
		end);
	--BATTLEFRAMES_BUTTON:BindEvent( "OnMouseLeave", OnMouseLeaveGarageRequiredButton);
	BATTLEFRAMES_BUTTON:BindEvent( "OnMouseLeave", function() Tooltip.Show(nil) end);

	-- PVP/PVE Loadout buttons
	if LOADOUT_TOGGLE then
		LOADOUT_TOGGLE:BindEvent("OnSelectionChanged", function(args) OnLoadoutToggled(args) end)
	end

	-- title dropdown
		
	-- stats panel
	SetupStatsPanel();
	
	-- panel support
	
	PanelHelper.BindEvent("open", function()
		--ChangeMode(MODE_ON)
	end)
	PanelHelper.BindEvent("close", function()
		--ChangeMode(MODE_OFF)
	end)
	
	PAPERDOLL_FOCUS:BindEvent("OnMouseDown", BeginRotatingPaperdoll);
	PAPERDOLL_FOCUS:BindEvent("OnMouseUp", EndRotatingPaperdoll);
	PAPERDOLL_FOCUS:BindEvent("OnMouseEnter", function()
			g_mousingOverPaperdoll = true
			if g_rotatingPaperdoll == false then
				ShowCenterButtons()
				if cb_buttonHideDelay ~= nil then
					cb_buttonHideDelay:Cancel()
				end
			end
		end)
	PAPERDOLL_FOCUS:BindEvent("OnMouseLeave", function() 
			g_mousingOverPaperdoll = false
			if cb_buttonHideDelay == nil then
				cb_buttonHideDelay = Callback2.Create()
				cb_buttonHideDelay:Bind(HideCenterButtons)
			else
				cb_buttonHideDelay:Cancel()
			end
			cb_buttonHideDelay:Schedule(c_BtnHideDelay)
			
			if cb_statBtnHideDelay == nil then
				cb_statBtnHideDelay = Callback2.Create()
				cb_statBtnHideDelay:Bind(CancelStatsHighlight)
			else
				cb_statBtnHideDelay:Cancel()
			end
			cb_statBtnHideDelay:Schedule(0.1)
		end)
	PAPERDOLL_FOCUS:SetCursor("sys_hand_open");

	POWER_RATING_TOOLTIP_FOCUS:BindEvent( "OnMouseEnter", function()
		Tooltip.Show(Component.LookupText("POWER_RATING_DESC")) 
		end)

	POWER_RATING_TOOLTIP_FOCUS:BindEvent( "OnMouseLeave", function() Tooltip.Show(nil) end)

	
	PVP_RANK_TOOLTIP_FOCUS:BindEvent( "OnMouseEnter", function()
		Tooltip.Show(Component.LookupText("PVP_RANK_DESC")) 
		end)

	PVP_RANK_TOOLTIP_FOCUS:BindEvent( "OnMouseLeave", function() Tooltip.Show(nil) end);

	Liaison_Initalize()
	





end

function SetupStatsPanel()
	local statsButtonFocus = STATS_BUTTON:GetChild("focus");
	statsButtonFocus:BindEvent("OnMouseDown", function() PRIVATE.ToggleStatsPanel() end);
	statsButtonFocus:SetCursor("sys_hand");
	
	local ROLL_DUR = 0.2
	local EXP_HIGH = 0.5
	local EXP_NORMAL = 0
	statsButtonFocus:BindEvent("OnMouseEnter", function()
			STATS_BTN_BG:ParamTo("exposure", EXP_HIGH, ROLL_DUR)
			if cb_statBtnHideDelay ~= nil then
				cb_statBtnHideDelay:Cancel()
			end
		end);
	statsButtonFocus:BindEvent("OnMouseLeave", function()
			STATS_BTN_BG:ParamTo("exposure", EXP_NORMAL, ROLL_DUR)
		end);

	STATS_LIST = STATS_FOCUS:GetChild("paperdollStatsList")
	local statsButtonText = STATS_BUTTON:GetChild("statsLabel");
	local width = statsButtonText:GetTextDims().width;
	local statsButtonChevron = STATS_BUTTON:GetChild("chevron");
	statsButtonChevron:SetDims("right:50%-"..tostring(width/2).."; top:_; height:_; width:_");
end

function OnLoadoutsChanged()
	g_CurrentLoadout = Player.GetCurrentLoadout(g_CurLoadoutType-1)
	callback(PaperdollUpdate, nil, .1) --seems a delay is needed

	-- visuals now has non-guid items, so update slots (only)
	PRIVATE.DoVisualSlotsUpdate()
end

function OnDragDropBegin(args)
	local dragData = jsontotable(args.dragdata);

	-- incoming args has:
	-- - type = "item_sdb_id"
	-- - from = "inventory"
	-- - itemSdbId
	-- - itemId (equal to itemSdbId if no guid? seems wrong)
	
	-- fade out every slot that this dragged item couldn't be a valid target for
	--[[
		generally, fade and disable drops for each slot target unless:
			- we meet the required level for the item, and
			- we have all necessary certs, and
			- that item can go in this slot, OR that item can be slotted in the item that is in this slot
	--]]
	
	if (dragData) then
		local bPlayerMeetsLevelReqForItem = false;
		local bPlayerHasCertsForItem = true;

		--get the item info of the item being dragged
		local itemInfo
		if dragData.itemId then
			itemInfo = Player.GetItemInfo(dragData.itemId)
		end
		if itemInfo == nil and dragData.itemSdbId then
			itemInfo = Game.GetItemInfoByType(dragData.itemSdbId);
		end

		if (itemInfo) then
			bPlayerMeetsLevelReqForItem = d_playerFrameLevel >= itemInfo.required_level;
			local bItemIsModule = (itemInfo.type == "item_module");
			local moduleInfo = nil;
			local validModuleSlotColors = nil;
			if bItemIsModule then
				moduleInfo = LIB_ITEMS.GetModuleTypeInfo(itemInfo.subTypeId);
				validModuleSlotColors = LIB_ITEMS.GetValidSlotsForModule(moduleInfo.color)
			else
				if (itemInfo.certifications and #itemInfo.certifications > 0) then
					local my_frame_id
					local loadoutInfo = g_CurrentLoadout or Player.GetCurrentLoadout(g_CurLoadoutType-1)
					if loadoutInfo then
						my_frame_id = tostring(loadoutInfo.item_types.chassis)
					end
					for _, cert in ipairs(itemInfo.certifications) do
						if (not Unlocks.HasUnlock("certificate", cert, my_frame_id)) then
							bPlayerHasCertsForItem = false;
							break
						end
					end
				end
			end
			
			-- now spin through the slots and fade as appropriate
			for slotId, slot in pairs(g_dragDropSlots) do
				local bValidSlot = false;
				if bItemIsModule and Game.IsModuleForItem(dragData.itemSdbId, slot.itemTypeId) then
					if slot.numSlots > 0 and (slot.type == moduleInfo.type or moduleInfo.type == "any") then
						for _, color in ipairs(slot.itemModuleSlotsInfo) do
							if validModuleSlotColors[color] then
								bValidSlot = true
								break
							end
						end
					end
				else
					bValidSlot = Game.CanItemGoInSlot(dragData.itemSdbId, slotId, g_CurLoadoutType-1)
				end
				slot:SetDragDropEligible(bPlayerHasCertsForItem and bValidSlot and InCombatLockdown() ~= true, bPlayerMeetsLevelReqForItem, true);
			end

			if InCombatLockdown() then
				COMBAT_WARNING:ParamTo("alpha", 1, 0.2)
			end
		end
	end
	
	-- PSTODO: we're not fading out level-locked slots, so if you try dragging an ability from ability 2 to ability 3, ability 3 is not hidden even if locked by level
	
	-- PSTODO: we also need to consider that dragged modules might be of a higher level than the player can use even if they can use the item
	-- if the reason for grey-out is level restrictions, brian's putting a red border around the card
end

function OnDragDropEnd(args)
	Debug.Log("### OnDragDropEnd")
	local dragdata
	if args.dragdata ~= nil then
		dragdata = jsontotable(args.dragdata);
	end

	if (g_localDragInfo and args.canceled and dragdata and dragdata.from == DRAG_ORIGIN) then
		local li = g_CurrentLoadout or Player.GetCurrentLoadout(g_CurLoadoutType-1)
		local itemSdbId = nil
		local slotId = g_localDragInfo.slotId;
		local itemId = nil
		Debug.Log("### Player.RequestSlotGear("..tostring(li.id)..", "..tostring(itemSdbId)..", "..tostring(itemId)..", "..tostring(slotId)..", "..tostring(g_CurLoadoutType-1)..")")
		if InCombatLockdown() ~= true then
			Player.RequestSlotGear(li.id, itemSdbId, itemId, slotId, g_CurLoadoutType-1);
			PRIVATE.ProgressEquipTutorial(slotId)
		end
	end
	COMBAT_WARNING:ParamTo("alpha", 0, 0.2)
	PRIVATE.RestoreDropTargetsToEligible();
end

-- PIN (BUG-0156): ON_INVENTORY_ENTRY_CHANGED is no longer bound in PaperdollSlotting.xml. A large inventory raises
-- several hundred of these events in one burst at login; a component that receives such a burst stops receiving
-- messages from other components for the rest of the session (measured: 234 events fine, 301 fatal), so the first
-- "panel_open" never arrived: blank 3D preview, no Power Rating, no garage terminal id. The event is bound on the
-- first open instead; panel_open refreshes every slot anyway.
local g_PinInventoryEventBound = false

function OnMessage(args)
	if args.type == "panel_open" then
		if not g_PinInventoryEventBound then
			g_PinInventoryEventBound = true
			Component.BindEvent("ON_INVENTORY_ENTRY_CHANGED", "OnInventoryEntryChanged")
		end
		g_CurrentLoadout = Player.GetCurrentLoadoutFromWorld()
		ChangeMode(MODE_ON)
		local data = jsontotable(args.data);
		if (data) then
			g_TerminalId = data.terminal_id;
		end
		PRIVATE.CheckRepairButton();
		PRIVATE.CheckPaintShopButton();
		Component.GenerateEvent("MY_SYSTEM_UI_OPENED", {Icon = "loadout"});
		UpdatePowerRatingBox(true)
		DAIS:Play()
		local toggleArgs = {}
		toggleArgs.selectionId = Player.GetWorldType() + 1
		OnLoadoutToggled(toggleArgs)
		if LOADOUT_TOGGLE then
			LOADOUT_TOGGLE:SetSelection(g_CurLoadoutType)
		end
		-- PIN: OnLoadoutToggled returns early when the loadout type is unchanged (the LoadoutToggle widget
		-- is absent from this build), so the gear slots were never refreshed on open and all read "Drop to equip".
		PRIVATE.DoSlotsUpdate()
	elseif args.type == "panel_close" and g_IsRepairTutorial == false and g_IsTutorial == false then
		ChangeMode(MODE_OFF)
		g_TerminalId = nil;
		HideCenterButtons()
		if cb_buttonFadeIn ~= nil then
			cb_buttonFadeIn:Cancel()
		end
		if cb_buttonHideDelay ~= nil then
			--cancel hide coolback
			cb_buttonHideDelay:Cancel()
		end
		if cb_statBtnHideDelay ~= nil then
			cb_statBtnHideDelay:Cancel()
		end
	end
end

function OnPlayerReady()
	g_CurrentLoadout = Player.GetCurrentLoadout(g_CurLoadoutType-1)
	local name, faction, race, sex, char_id = Player.GetInfo();
	d_charId = char_id;
	UpdatePlayerLevel();
	
	name = ChatLib.StripArmyTag(name)
	CHAR_NAME:SetText(name);

	UpdateBattleframe();
	PRIVATE.UpdateStatsPanel();
	
	g_URL_GARAGE_SLOTS = WebCache.MakeUrl("garage_slot", char_id);
	WebCache.Subscribe(g_URL_GARAGE_SLOTS, OnGarageSlotsUpdate);
end

function UpdateBattleframe()
	UpdatePlayerLevel();
	PRIVATE.DoVisualSlotsUpdate();
	local lo = g_CurrentLoadout or Player.GetCurrentLoadout(g_CurLoadoutType-1)
	
	-- battleframe name and icon at the food of the paperdoll
	if (lo and lo.items and lo.items.chassis) then
		local ii = Game.GetItemInfoByType(lo.items.chassis);
		--BATTLEFRAME_NAME:SetText(ii.name);
		--BATTLEFRAME_NAME:Show()
		
		--local w = BATTLEFRAME_NAME:GetTextDims().width;
		
		BATTLEFRAME_ICON:Show();
		BATTLEFRAME_ICON:SetIcon(ii.web_icon_id);
		--local offset = (6 + CHAR_NAME:GetTextDims().width * 0.5)
		--BATTLEFRAME_ICON:SetDims("right:50%-"..tostring(offset).."; center-y:_; width:_; height:_");
	else
		--BATTLEFRAME_NAME:SetText("");
		--BATTLEFRAME_NAME:Hide();
		BATTLEFRAME_ICON:Hide();
	end
end

function OnBattleframeChanged()
	OnPlayerReady()
end

function OnLevelChanged()
	UpdatePlayerLevel();
	PRIVATE.DoSlotsUpdate();
	PRIVATE.QueueStatUpdate();
end

function OnInventoryEntryChanged(args)
	if not args.guid then
		return
	end

	local itemId = tostring(args.guid);
	local itemSdbId = args.sdb_id;
	local loadout = g_CurrentLoadout
	local prev_lowDurability = g_lowDurability

	for slot,_ in pairs(SLOT_TYPE_INFO) do
		if Game.CanItemGoInSlot(itemSdbId, slot, g_CurLoadoutType-1) then
			local equipedId = PRIVATE.GetItemIdForSlotFromLoadout(loadout, slot)
			local slotWidget = g_dragDropSlots[slot]
			-- PIN: the slot widget does not exist before the garage paperdoll is built (nil index on inventory updates)
			if not slotWidget then
				-- nothing to refresh for this slot
			elseif (equipedId and tostring(equipedId) == itemId) or (not equipedId and tostring(slotWidget.itemId) == itemId)then
				local equiped = PRIVATE.GetItemInfoForSlotFromLoadout(loadout, slot);
				slotWidget:UpdateSlot(equiped);
				PRIVATE.QueueStatUpdate();

				--update g_lowDurability if necessary
				if slotWidget.needsRepair == false and g_lowDurability == true then
					PRIVATE.DurabilityCheck()
				end
				break
			end
		end
	end
	if prev_lowDurability ~= g_lowDurability then
		UpdateDurabilityWarning()
	end
end

function OnGarageSlotsUpdate(args)
	PRIVATE.DoSlotsUpdate();
end

function OnSlotModuleResponse(args)
	PRIVATE.DoSlotsUpdate();
end

function OnMouseEnterGarageRequiredButton()
	if (not PRIVATE.HasTerminalAuth()) then
		Tooltip.Show(Component.LookupText("GARAGE_REQUIRED"));
	end
end

function OnMouseLeaveGarageRequiredButton()
	Tooltip.Show(nil);
end

function OnRepairTutorial(args)
	g_IsRepairTutorial = true
	g_TutorialEncounterID = args.encounterID

	if(g_Mode == MODE_ON) then
		TriggerRepairTutorial()
	end
end

function TriggerRepairTutorial()

	--highlight repair button
	REPAIR_BUTTON:Pulse()

	--prevent the player from leaving the loadout panel
	Component.GenerateEvent("LOCK_GARAGE")
end

function OnTutorialStart(args)
	g_IsTutorial = true
	g_TutorialEncounterID = args.encounterID
	g_TutorialItemID = tonumber(args.ItemSDBID)
	g_TutorialSlotID = tonumber(args.Slot)

	if(g_Mode == MODE_ON) then
		TriggerTutorial()
	end
end

function TriggerTutorial()
	--validity checks
	if g_IsTutorial == false or g_Mode ~= MODE_ON then
		return
	end
	if EquipmentTutorialIsValid() == false then
		g_IsTutorial = false
		Component.GenerateEvent("ON_NPE_LOADOUT_TUTORIAL_END")
		if g_TutorialEncounterID ~= nil then
			--inform encounter that the tutorial does not meet requirements
			Game.SendUIMessageToEncounter(g_TutorialEncounterID, "TutorialSkipped", tostring({success = false}))
			Component.GenerateEvent("ON_UI_ENCOUNTER_RESPONSE", {Success=false})
		end
		return
	end

	--prevent the player from leaving the loadout panel
	Component.GenerateEvent("LOCK_GARAGE")

	-- 1) Tell the inventory to highlight one or more items matching our specs. If the item can't be found,
	--    alright, we'll still clear all state when there's a successful equip to that slot
	Component.GenerateEvent("MY_INVENTORY_ITEM_ATTRACT", {ItemSdbId = g_TutorialItemID, Respond = true});
end

function GetTutorialEndPositions()
	local slotDims = g_dragDropSlots[g_TutorialSlotID].ITEM_CARD:GetBounds()
	local endPosX = slotDims.left + (slotDims.width/2)
	local endPosY = slotDims.top + (slotDims.height/2)
	return endPosX,endPosY
end

function OnInvAttractResponse(args)
	--Inventory found and highlighted the requested item so the tutorial can continue

	--If the item is an ability and the player already has another ability of that type equipped in a slot, target that slot instead
	local info = System.GetItemInfo(g_TutorialItemID)
	if info.type == "ability_module" then
		for index = 6, 9 do
			local slotInfo = g_dragDropSlots[index]
			if slotInfo.itemTypeId ~= nil and slotInfo.itemTypeId ~= -1 then
				local equippedInfo = System.GetItemInfo(slotInfo.itemTypeId)
				if info.moduleType == equippedInfo.moduleType then
					g_TutorialSlotID = index
				end
			end
		end
	end

	-- 2) Tell ourselves to highlight the target slot, at some delay
	local GEAR_SLOT_ATTRACT_DELAY = 0.9;
	local GEAR_SLOT_ATTRACTOR_SCALE = 0.85
	local slotWidget = g_dragDropSlots[g_TutorialSlotID]	
	if (slotWidget) then
		Attract.KickAttractor(slotWidget, GEAR_SLOT_ATTRACTOR_SCALE, GEAR_SLOT_ATTRACT_DELAY, true)
	end

	-- 3) Start the arrow animation between the highlighted item and the slot it goes in 
	local endPosX,endPosY = GetTutorialEndPositions()
	local animArgs = {relativeStartX = args.AttractScreenPosX-endPosX,--these positions are relative to the end position; this is to ensure that the arrows are still in the correct position if the window is moved (since we can't directly get the start position from the inventory panel)
						relativeStartY = args.AttractScreenPosY-endPosY,
						loop = true}
	PlayArrowAnim(animArgs)
end

function PlayArrowAnim(args)
	local endPosX,endPosY = GetTutorialEndPositions()
	Component.GenerateEvent("NPE_TUTORIAL_ARROW_REQUEST", {startPosX = endPosX+args.relativeStartX,
															startPosY = endPosY+args.relativeStartY,
															endPosX = endPosX,
															endPosY = endPosY});

	if args.loop == true then
		cb_ArrowAnimLoop = Callback2.Create()
 		cb_ArrowAnimLoop:Bind(function() PlayArrowAnim(args) end)
		cb_ArrowAnimLoop:Schedule(2)
	end
end

function OnTutorialEnd()
	g_IsTutorial = false
	g_TutorialEncounterID = nil
	g_TutorialItemID = nil
	Attract.HideAttractor(g_dragDropSlots[g_TutorialSlotID]);
	g_TutorialSlotID = nil
	Component.GenerateEvent("MY_INVENTORY_ITEM_ATTRACT_END", nil);
	if cb_ArrowAnimLoop ~= nil then
		cb_ArrowAnimLoop:Cancel()
	end

	Component.GenerateEvent("UNLOCK_GARAGE")

	--Since garage.lua called Attract.ShowArrows() it must be the one to call Attract.HideArrows()
	Component.GenerateEvent("NPE_TUTORIAL_END_ARROW_REQUEST")
end

function OnTutorialCancellation(args)
	if g_IsTutorial == true then
		OnTutorialEnd()
	end

	if g_IsRepairTutorial == true then
		EndRepairTutorial()
	end
	Component.GenerateEvent("ON_UI_ENCOUNTER_RESPONSE", {Success=false})
end

function OnKeybindingsChange()
	for slotId,slotInfo in pairs(SLOT_TYPE_INFO) do
		if g_dragDropSlots[slotId] ~= nil then
			g_dragDropSlots[slotId]:SetHotkey(slotInfo)
		end
	end
end

function OnLoadoutToggled(args)
	if g_CurLoadoutType == args.selectionId then
		--unnecessary
		return
	end

	g_CurLoadoutType = args.selectionId
	local isPVE = g_CurLoadoutType == LOADOUT_PVE
	local hue = 0
	if not isPVE then
		hue = 0.54
	end

	if not isPVE then
		UpdatePVPRating()
	end

	--show/hide appropriate elements and set colors
	POWER_RATING_BOX:Show(isPVE)
	PVP_RANK_BOX:Show(not isPVE)
	for i,SLOT in pairs(g_dragDropSlots) do
		if SLOT.isAbility ~= true then
			SLOT:SetBracketHue(hue)
		end

		if (SLOT.pvpOnly and isPVE) or (SLOT.pveOnly and not isPVE) then
			SLOT.GROUP:Show(false)
		elseif (SLOT.pvpOnly and not isPVE) or (SLOT.pveOnly and isPVE) then
			SLOT.GROUP:Show(true)
		end

		--mark/unmark pvpDisabled slots
		SLOT:SetDragDropEligible(true, true, false)
	end
	DAIS:SetParam("hue", hue, 0.3)
	BUTTON_GROUP_BG:SetParam("hue", hue)
	BATTLEFRAMES_BUTTON:Enable(g_CurLoadoutType == LOADOUT_PVE)
	PRIVATE.CheckRepairButton()

	OnLoadoutsChanged()

	PRIVATE.DoSlotsUpdate()

	local msg_args = {
			check = not isPVE,
		}
	Component.PostMessage("InventoryContainer:main", "set_pvp_filter", tostring(msg_args))
end

-- ------------------------------------------
-- GENERAL FUNCTIONS
-- ------------------------------------------

function EquipmentTutorialIsValid()
	if g_TutorialItemID == nil or g_TutorialSlotID == nil then
		return false
	end

	local isValid = true

	--check to see if item is already slotted
	if g_dragDropSlots[g_TutorialSlotID] ~= nil and isequal(g_dragDropSlots[g_TutorialSlotID].itemTypeId, g_TutorialItemID) then
		isValid = false
	end

	return isValid
end

function UpdatePlayerLevel()
 	d_playerFrameLevel = Player.GetLevel()
	
	d_playerEffectiveLevel = Player.GetEffectiveLevel()
	
	if (d_playerFrameLevel ~= d_playerEffectiveLevel) then
		PLAYER_EFFECTIVE_LEVEL_TEXT:SetText(tostring(d_playerEffectiveLevel))
		PLAYER_EFFECTIVE_LEVEL_TEXT:Show()
		PLAYER_EFFECTIVE_LEVEL_CHEVRON:Show()
		PLAYER_LEVEL_TEXT:Hide()
	else
		PLAYER_EFFECTIVE_LEVEL_TEXT:SetText("")
		PLAYER_EFFECTIVE_LEVEL_TEXT:Hide()
		PLAYER_EFFECTIVE_LEVEL_CHEVRON:Hide()
		PLAYER_LEVEL_TEXT:SetText(d_playerFrameLevel)
		PLAYER_LEVEL_TEXT:Show()
	end

	--Display to the right of the player name
	local offset = 36 + CHAR_NAME:GetTextDims().width 
	PAPERDOLL_LEVEL_GROUP:SetDims("left:"..offset.."; width:_; top:_; height:_;")
	UpdateCharInfoPos()
end

function UpdateCharInfoPos()
	--find max width (the dropdown title width of 176 or the top line made up of character name and level)
	local width = PAPERDOLL_LEVEL_GROUP:GetDims().right.offset
	if width < 176 then
		width = 176
	end
	CHARACTER_INFO_GROUP:SetDims("center-x:_; top:_; height:_; width:"..tostring(width))
end

function ChangeMode(newMode)
	g_Mode = newMode

	if (newMode == MODE_ON) then
		local config = {
			show_only_equippable = true,
			show_level_matched = true,
			show_categories = true,
			show_inventory = true,
			only_show_tradable = false,
			show_equipped = false,
			categories = {59,60,3736,61,3623,3625,83,3709},
		}
		Component.PostMessage("InventoryContainer:main", "inventory_setting", tostring(config))
		callback(PaperdollInit, nil, 0.001) --delay a frame so the fostering can finish for correct bounds

		if(g_IsTutorial) then
			callback(TriggerTutorial, nil, 0.5) --delay to allow inventory to initialize
		elseif g_IsRepairTutorial then
			callback(TriggerRepairTutorial, nil, 0.5)
		end
	end
	
	if (newMode == MODE_OFF) then
		for _, SLOT in pairs(g_dragDropSlots) do
			SLOT.ITEM_CARD:HideTooltip()
		end
		PRIVATE.CloseStatsPanel();
		Paperdoll.Delete(g_paperdollInst)
        g_paperdollInst = nil
	end
end

function OnResolutionChanged(args)
	PaperdollUpdate()
end

function PaperdollInit()
	local bounds = PAPERDOLL:GetBounds()
    if (g_paperdollInst == nil) then
    	g_paperdollInst = Paperdoll.Create("PaperdollSlotting")
    end
    g_paperdollInst.LoadEntity(Player.GetTargetId(), g_CurLoadoutType-1)
    g_paperdollInst.SetTextureSize(bounds.width * PAPERDOLL_RES_MULTI, bounds.height * PAPERDOLL_RES_MULTI)
    g_paperdollInst.SetLightingMultiplier(1.4)
	g_paperdollInst.SetSpin(PAPERDOLL_SPIN_RATE)
	g_paperdollInst.SetRotation(PAPERDOLL_ROTATION)
	g_paperdollInst.SetPosition(unpack(PAPERDOLL_POSITION))
	g_paperdollInst.PlayEmote(PAPERDOLL_EMOTE)
	g_paperdollInst.SetScale(PAPERDOLL_SCALE);
    local texName = g_paperdollInst.GetTexture()
    PAPERDOLL:SetTexture(texName);
    PAPERDOLL_GLOW:SetTexture(texName);
end

function PaperdollUpdate()
	if (g_paperdollInst ~= nil) then
		PaperdollInit() --seems only a new create will update the visuals
	end
end

function BeginRotatingPaperdoll(args)
	g_rotatingPaperdoll = true
	Component.BeginDragDrop("", nil, "OnPaperdollRotate");
	g_Paperdoll_spin_state.last_x = Component.GetCursorPos();
	g_Paperdoll_spin_state.last_dx = {0};
	g_Paperdoll_spin_state.last_rotation = g_paperdollInst.GetRotation().z;
	
	if (g_Paperdoll_spin_state.cb_spin) then
		cancel_callback(g_Paperdoll_spin_state.cb_spin);
		g_Paperdoll_spin_state.cb_spin = nil
	end
	
	g_paperdollInst.SetSpin(0);
	Component.SetGlobalCursorOverride("sys_grab", true);

	--hide the buttons displayed over the model
	HideCenterButtons()
	REPAIR_VIS_GROUP:ParamTo("alpha", 0, c_BtnFadeOutTime)
end

function OnPaperdollRotate(args)
	if (args) then
		if (args.done) then
			EndRotatingPaperdoll();
		elseif (args.mouse_x) then
			local dx = args.mouse_x - g_Paperdoll_spin_state.last_x;
			
			table.insert(g_Paperdoll_spin_state.last_dx, dx);
			if (#g_Paperdoll_spin_state.last_dx > PAPERDOLL_NUM_DX_SAMPLES_FOR_SPIN) then
				table.remove(g_Paperdoll_spin_state.last_dx, 1);
			end
			
			g_Paperdoll_spin_state.last_x = args.mouse_x
			
			local rotation_change = dx * PAPERDOLL_ROTATION_PER_DX;
			
			g_Paperdoll_spin_state.last_rotation = rotation_change + g_Paperdoll_spin_state.last_rotation;
			g_paperdollInst.SetRotation(g_Paperdoll_spin_state.last_rotation);
		end
	end
end

function EndRotatingPaperdoll(args)
	g_rotatingPaperdoll = false
	local num_samples = #g_Paperdoll_spin_state.last_dx;
	local avg_dx = 0;
	
	if (num_samples > 0) then
		local spin_samples_summed = 0;
		
		for i = 1, num_samples do
			spin_samples_summed = spin_samples_summed + g_Paperdoll_spin_state.last_dx[i];
		end
	
		avg_dx = spin_samples_summed / num_samples;
	end

	local spin_rate = avg_dx * PAPERDOLL_SPIN_RATE_PER_DX;
	g_paperdollInst.SetSpin(spin_rate);
	
	g_Paperdoll_spin_state.cb_spin = callback(DecayPaperdollSpin, nil, PAPERDOLL_SPIN_DECAY_FREQ);
	Component.ClearGlobalCursorOverride();

	if g_mousingOverPaperdoll == true then
		--show the buttons displayed over the model
		ShowCenterButtons()
	end
	REPAIR_VIS_GROUP:ParamTo("alpha", 1, c_BtnFadeInTime)
end

function DecayPaperdollSpin()
	local SPIN_DECAY = 0.9;
	local BASICALLY_ZERO_SPIN = 5;
	if (g_paperdollInst) then
		local newSpin = g_paperdollInst.GetSpin() * SPIN_DECAY;
	
		if (math.abs(newSpin) > BASICALLY_ZERO_SPIN) then
			g_paperdollInst.SetSpin(newSpin);
			g_Paperdoll_spin_state.cb_spin = callback(DecayPaperdollSpin, nil, PAPERDOLL_SPIN_DECAY_FREQ);
		else
			g_paperdollInst.SetSpin(0);
		end
	end
end


function OnStatsChanged()
	PRIVATE.QueueStatUpdate()
	UpdatePowerRatingBox()
end


function UpdatePowerRatingBox(quick)
	SetPowerRating(Player.GetAttribute(c_POWER_RATING_STAT_ID, GEAR_SLOT_FRAME), quick)
	SetEquipmentScore(Player.GetEquipmentScore(), quick)
end


function FinishSettingPowerRating()
	if cb_PRUpdate then
		cb_PRUpdate:Stop()
		cb_PRUpdate = nil
	end
	POWER_RATING_TEXT:ParamTo("color", "white", 0.8)
	POWER_RATING_LABEL:ParamTo("color", "orange", 0.8)
end

function SetPowerRating(newValue, quick)
	if newValue == g_powerRating then
		return
	elseif quick == true then
		g_powerRating = newValue
		SetPRText(g_powerRating)
		FinishSettingPowerRating()
		return
	elseif newValue > g_powerRating then
		g_PRAnimSpeed = c_PRDefaultSpeed
		POWER_RATING_TEXT:ParamTo("color", "ui_positive", 0.3)
		POWER_RATING_LABEL:ParamTo("color", "ui_positive", 0.3)
	else
		g_PRAnimSpeed = -1 * c_PRDefaultSpeed
		POWER_RATING_TEXT:ParamTo("color", "ui_negative", 0.3)
		POWER_RATING_LABEL:ParamTo("color", "ui_negative", 0.3)
	end

	g_powerRatingTarget = newValue
	g_PowerRatingFXTimer = System.GetClientTime()

	if not cb_PRUpdate then
		cb_PRUpdate = Callback2.CreateCycle(UpdatePRTextAnim)
		cb_PRUpdate:Run(0.01)
	end
end


function SetPRText(value)
	POWER_RATING_TEXT:SetText(unicode.format("%d", value))
	local halfwidth = POWER_RATING_TEXT:GetTextDims().width / 2
	POWER_RATING_TEXT_HOLDER:SetDims("center-x:100%-"..halfwidth.."; top:_; height:20; width:100%")
end


function UpdatePRTextAnim()
	local powerRating = g_powerRating + g_PRAnimSpeed
	local shouldGrow = false

	if (g_powerRating < g_powerRatingTarget and powerRating >= g_powerRatingTarget) or (g_powerRating > g_powerRatingTarget and powerRating <= g_powerRatingTarget) then
		g_powerRating = g_powerRatingTarget
		
		shouldGrow = g_PRAnimSpeed > 0
		FinishSettingPowerRating()
	else
		g_powerRating = powerRating
		g_PRAnimSpeed = g_PRAnimSpeed*c_PRUpdateAccel
	end

	SetPRText(g_powerRating)

	if g_PRAnimSpeed > 0 and System.GetElapsedTime(g_PowerRatingFXTimer) >= 0.5 then
		GhostTextFX(POWER_RATING_TEXT_FX, g_powerRating)
		g_PowerRatingFXTimer = System.GetClientTime()
	end

	if shouldGrow  then
		PopText(POWER_RATING_TEXT)
	end
end

function FinishSettingEquipmentScore()
	if cb_ESUpdate then
		cb_ESUpdate:Stop()
		cb_ESUpdate = nil
	end
	EQUIPMENT_SCORE_TEXT:ParamTo("color", "white", 0.8)
	EQUIPMENT_SCORE_LABEL:ParamTo("color", "grey", 0.8)
end

function SetEquipmentScore(newValue, quick)
	newValue = math.floor(newValue + 0.5)
	if newValue == g_equipmentScore then
		return
	elseif quick == true then
		g_equipmentScore = newValue
		SetESText(g_equipmentScore)
		FinishSettingEquipmentScore()
		return
	elseif newValue > g_equipmentScore then
		g_ESAnimSpeed = c_PRDefaultSpeed
		EQUIPMENT_SCORE_TEXT:ParamTo("color", "ui_positive", 0.3)
		EQUIPMENT_SCORE_LABEL:ParamTo("color", "ui_positive", 0.3)
	else
		g_ESAnimSpeed = -1 * c_PRDefaultSpeed
		EQUIPMENT_SCORE_TEXT:ParamTo("color", "ui_negative", 0.3)
		EQUIPMENT_SCORE_LABEL:ParamTo("color", "ui_negative", 0.3)
	end

	g_equipmentScoreTarget = newValue
	g_EquipmentScoreFXTimer = System.GetClientTime()

	if not cb_ESUpdate then
		cb_ESUpdate = Callback2.CreateCycle(UpdateESTextAnim)
		cb_ESUpdate:Run(0.01)
	end
end


function SetESText(value)
	EQUIPMENT_SCORE_TEXT:SetText(_math.MakeReadable(unicode.format("%d", value)))
	local halfwidth = EQUIPMENT_SCORE_TEXT:GetTextDims().width / 2
	EQUIPMENT_SCORE_TEXT_HOLDER:SetDims("center-x:100%-"..halfwidth.."; top:_; height:20; width:100%")
end


function UpdateESTextAnim()
	local equipmentScore = g_equipmentScore + g_ESAnimSpeed
	local shouldGrow = false

	if (g_equipmentScore < g_equipmentScoreTarget and equipmentScore >= g_equipmentScoreTarget) or (g_equipmentScore > g_equipmentScoreTarget and equipmentScore <= g_equipmentScoreTarget) then
		g_equipmentScore = g_equipmentScoreTarget

		shouldGrow = g_ESAnimSpeed > 0
		FinishSettingEquipmentScore()
	else
		g_equipmentScore = equipmentScore
		g_ESAnimSpeed = g_ESAnimSpeed*c_PRUpdateAccel
	end

	SetESText(g_equipmentScore)

	if g_ESAnimSpeed > 0 and System.GetElapsedTime(g_EquipmentScoreFXTimer) >= 0.5 then
		GhostTextFX(EQUIPMENT_SCORE_TEXT_FX, g_equipmentScore)
		g_EquipmentScoreFXTimer = System.GetClientTime()
	end

	if shouldGrow  then
		PopText(EQUIPMENT_SCORE_TEXT)
	end
end


--text grows out and shrinks back down for a quick popping animation
function PopText(TEXT)
	TEXT:ParamTo("scaleX", 1.3, 0.025, "ease-in")
	TEXT:ParamTo("scaleY", 1.3, 0.025, "ease-in")
	TEXT:QueueParam("scaleX", 1, 0.4, "ease-out")
	TEXT:QueueParam("scaleY", 1, 0.4, "ease-out")
end


--text scales up and fades out
function GhostTextFX(TEXT, value)
	TEXT:SetText(unicode.format("%d", value))
	TEXT:SetParam("alpha",1)
	TEXT:ParamTo("alpha",0,0.3)
	TEXT:SetParam("scaleX",1)
	TEXT:ParamTo("scaleX",1.8,0.3)
	TEXT:SetParam("scaleY",1)
	TEXT:ParamTo("scaleY",1.8,0.3)
end


function UpdatePVPRating()
	local rank, name, tokens = Game.GetEntityPvPRank(Player.GetTargetId())
	if name == nil or isequal(name, 0) then
		name = ""
	end
	PVP_TITLE:SetText(name)
	if g_PvPBadge == nil then
		g_PvPBadge = PVP_RANK_LIB.CreatePVPBadge(PVP_ICON)
	end
	g_PvPBadge:UpdateDisplay()
end


function ShowCenterButtons()
	if cb_buttonFadeIn == nil then
		cb_buttonFadeIn = Callback2.Create()
		cb_buttonFadeIn:Bind(function()
			if BUTTON_GROUP:GetParam("alpha") <= 0 then
				HighlightStats(0.4)
			end

			--Move buttons into center while fading them in
			BUTTON_GROUP:ParamTo("alpha", 1, c_BtnFadeInTime)
			REPAIR_BUTTON:ParamTo("alpha", 1, c_BtnFadeInTime)
			NEW_YOU_BUTTON:MoveTo("center-x:50%+68; bottom:_; height:_; width:_", c_BtnFadeOutTime)
			PAINT_SHOP_BUTTON:MoveTo("center-x:50%-68; bottom:_; height:_; width:_", c_BtnFadeOutTime)
			BATTLEFRAMES_BUTTON:MoveTo("center-x:_; bottom:100%-230; height:_; width:_", c_BtnFadeOutTime)
			end)
	end

	if cb_buttonHideDelay ~= nil then
		--cancel hide coolback
		cb_buttonHideDelay:Cancel()
	end

	local groupAlpha = BUTTON_GROUP:GetParam("alpha") + BUTTON_GROUP_BG:GetParam("alpha")
	if groupAlpha > 0 then
		--interrupt any current interpolation and fade in buttons immediately
		NEW_YOU_BUTTON:SetDims(NEW_YOU_BUTTON:GetDims()) 
		PAINT_SHOP_BUTTON:SetDims(PAINT_SHOP_BUTTON:GetDims()) 
		BATTLEFRAMES_BUTTON:SetDims(BATTLEFRAMES_BUTTON:GetDims()) 
		BUTTON_GROUP:SetParam("alpha", groupAlpha)
		if g_lowDurability ~= true then
			REPAIR_BUTTON:SetParam("alpha", groupAlpha)
		end
		cb_buttonFadeIn:Execute()
	else
		cb_buttonFadeIn:Cancel()
		cb_buttonFadeIn:Schedule(c_BtnFadeInDelay)
	end
	BUTTON_GROUP_BG:ParamTo("alpha", 1, c_IconFadeInTime)
	PAINT_SHOP_ICON:MoveTo("center-x:50%-68; bottom:_; height:_; width:_", c_IconFadeInTime)
	if PRIVATE.HasTerminalAuth() then
		PAINT_SHOP_ICON:ParamTo("alpha", 1, c_IconFadeInTime)
	end
	NEW_YOU_ICON:MoveTo("center-x:50%+68; bottom:_; height:_; width:_", c_IconFadeInTime)
	NEW_YOU_ICON:ParamTo("alpha", 1, c_IconFadeInTime)
end

function HideCenterButtons()
	if cb_buttonFadeIn ~= nil then
		cb_buttonFadeIn:Cancel()
	end
	BUTTON_GROUP:ParamTo("alpha", 0, c_BtnFadeOutTime)
	if g_lowDurability ~= true then
		REPAIR_BUTTON:ParamTo("alpha", 0, c_BtnFadeOutTime)
	end
	BUTTON_GROUP_BG:ParamTo("alpha", 0, c_BtnFadeOutTime)
	NEW_YOU_BUTTON:MoveTo("center-x:50%+88; bottom:_; height:_; width:_", c_BtnFadeOutTime)
	PAINT_SHOP_BUTTON:MoveTo("center-x:50%-88; bottom:_; height:_; width:_", c_BtnFadeOutTime)
	BATTLEFRAMES_BUTTON:MoveTo("center-x:_; bottom:100%-210; height:_; width:_", c_BtnFadeOutTime)
	PAINT_SHOP_ICON:MoveTo("center-x:50%-94; bottom:_; height:_; width:_", c_IconFadeOutTime)
	PAINT_SHOP_ICON:ParamTo("alpha", 0.2, c_IconFadeOutTime)
	NEW_YOU_ICON:MoveTo("center-x:50%+94; bottom:_; height:_; width:_", c_IconFadeOutTime)
	NEW_YOU_ICON:ParamTo("alpha", 0.2, c_IconFadeOutTime)
end

function HighlightStats(delay)
	--Bring attention to the stats button
	STATS_HOLDER:QueueMove("left:20%; right:80%; height:_; bottom:100%-150", 0.1, delay)
	STATS_BTN_BG:QueueParam("exposure", 0.5, 0.1, delay)
	STATS_HOLDER:QueueMove("left:22%; right:78%; height:20; bottom:100%-145", 0.3, 0.05)
	STATS_BTN_BG:QueueParam("exposure", 0, 0.3, 0.05)
end

function CancelStatsHighlight()
	STATS_HOLDER:FinishMove()
	STATS_HOLDER:SetDims("left:22%; right:78%; height:20; bottom:100%-145")
	STATS_BTN_BG:FinishParam("exposure")
	STATS_BTN_BG:SetParam("exposure", 0)
end

function UpdateDurabilityWarning()
	if g_lowDurability then
		--show the damage warning and repair button
		REPAIR:Show()
		REPAIR_FB:Play()
		REPAIR_BUTTON:ParamTo("alpha", 1, 0.2)

		--start flashing the glow
		if cb_repairGlowCycle == nil then
			cb_repairGlowCycle = Callback2.CreateCycle(PulseRepairGlow)
		end
		REPAIR_GLOW:SetParam("alpha", 0)
		cb_repairGlowCycle:Stop()
		cb_repairGlowCycle:Run((c_GlowSpeed*2) + c_GlowHold + c_GlowDelay)	

	else
		--hide the damage warning and repair button
		REPAIR:Hide()
		REPAIR_FB:Stop()
		REPAIR_BUTTON:ParamTo("alpha", 0, 0.2)

		--stop the flashing glow
		if cb_repairGlowCycle ~= nil then
			cb_repairGlowCycle:Stop()
		end
	end
end

function PulseRepairGlow()
	REPAIR_GLOW:ParamTo("alpha", 1, c_GlowSpeed)
	Callback2.FireAndForget(function()  REPAIR_GLOW:ParamTo("alpha", 0, c_GlowSpeed) end, nil, c_GlowSpeed + c_GlowHold)
end

function InCombatLockdown()
	return g_IsRepairTutorial ~= true and g_IsTutorial ~= true and not g_TerminalId and Player.IsInCombat()
end

-- ------------------------------------------
-- UTILITY/RETURN FUNCTIONS
-- ------------------------------------------

function PRIVATE.HasTerminalAuth()
	return (g_TerminalId ~= nil)
end

function PRIVATE.DurabilityCheck()
	g_lowDurability = false
	for slotId, slotInfo in pairs(SLOT_TYPE_INFO) do
		if (slotInfo.display and g_dragDropSlots[slotId]) then
			local slot = g_dragDropSlots[slotId];
			if slot.needsRepair == true then
				g_lowDurability = true
			end
		end
	end
end

function PRIVATE.DoSlotsUpdate()
	local loadout = g_CurrentLoadout or Player.GetCurrentLoadout(g_CurLoadoutType-1)
	
	g_lowDurability = false
	for slotId, slotInfo in pairs(SLOT_TYPE_INFO) do
		if (slotInfo.display and g_dragDropSlots[slotId]) then
			local itemInfo = PRIVATE.GetItemInfoForSlotFromLoadout(loadout, slotId);
			local slot = g_dragDropSlots[slotId];
			slot:UpdateSlot(itemInfo);
		end
	end
	UpdateDurabilityWarning()
end

function PRIVATE.DoVisualSlotsUpdate()
	local loadout = g_CurrentLoadout
	
	g_lowDurability = false
	for slotId, slotInfo in pairs(SLOT_TYPE_INFO) do
		if (slotInfo.is_visual and slotInfo.display and g_dragDropSlots[slotId]) then
			local equipedId = PRIVATE.GetItemIdForSlotFromLoadout(loadout, slotId)
			local slotWidget = g_dragDropSlots[slotId]
			if(tostring(equipedId) ~= tostring(slotWidget.itemTypeId)) then
				local itemInfo = PRIVATE.GetItemInfoForSlotFromLoadout(loadout, slotId);
				local slot = g_dragDropSlots[slotId];
				slot:UpdateSlot(itemInfo);
			end
		end
	end
	UpdateDurabilityWarning()
end

function PRIVATE.RestoreDropTargetsToEligible()
	for slotId, slot in pairs(g_dragDropSlots) do
		slot:SetDragDropEligible(true, true, false);
	end
end

function PRIVATE.OpenProgressionDialog()
	System.PlaySound(SOUND_BUTTON_CLICK)
	PanelHelper.RequestPanel("Progression")
end

function PRIVATE.GetRepairTip()
	local tip = nil;
	
	if (PRIVATE.HasTerminalAuth()) then
		tip = Component.LookupText("GEAR_GARAGE_REPAIR_TIP");
	else
		tip = Component.LookupText("GEAR_REMOTE_REPAIR_TIP");
	end
	
	return tip;
end


-- stats panel

function PRIVATE.AddStatRow(statInfo, statsHolderLL, initAlpha)
	local chassisStatLine = Component.CreateWidget("StatRow", statsHolderLL);
	chassisStatLine:SetParam("alpha", initAlpha);
	PRIVATE.SetStatsPanelEntryDims(chassisStatLine)
	chassisStatLine:GetChild("statLabel"):SetText(statInfo.name or statInfo.localized_name);
	
	--get the formatted stat value as a string
	local effectiveStatValue = math.abs(PRIVATE.StatPolicy(GEAR_SLOT_FRAME, statInfo, statInfo.current_value or 0))
	local format = statInfo.format or statInfo.localized_format_specifier
	local statText
	if statInfo.stat_id == 1377 then
		statText = unicode.format("%.2f", math.abs(tonumber(effectiveStatValue)))
	elseif format ~= nil then
		statText = unicode.format(format, math.abs(tonumber(effectiveStatValue)))
	else
		statText = tostring(math.abs(tonumber(effectiveStatValue)))
	end
	statText = PRIVATE.RemoveTrailingZeros(statText)
	chassisStatLine:GetChild("statValue"):SetText(statText)
	chassisStatLine:Show(g_statsPanelVisible);
	
	--set up the tooltip
	chassisStatLine:GetChild("tooltip"):BindEvent("OnMouseEnter", function()
								Tooltip.Show(statInfo.localized_description or statInfo.description)
							end)
	chassisStatLine:GetChild("tooltip"):BindEvent("OnMouseLeave", function()
								Tooltip.Show(false)
							end)
	PRIVATE.AddDeletableStatsWidget(chassisStatLine)
end

function PRIVATE.RemoveTrailingZeros(inString)
	inString = string.gsub(inString, "%.00", "")
	inString = string.gsub(inString, "%.0 ", " ")
	return inString
end

function PRIVATE.UpdateStatsPanel()
	for _,w in ipairs(g_deletableStatsPieces) do
		Component.RemoveWidget(w);
	end
	
	g_deletableStatsPieces = {}
	
	-- from the comp, this is a:
	
	-- clickable piece above the battleframe name, probably housing a stillart and a text field.
	
	-- top
	-- - listlayout holding:
	--  - 1 clickable piece
	--   - BG
	--   - chevron stillart
	--   - textfield
	--  - frame stats holder, a listlayout of
	--   - 1 title 'frame' (orange)
	--   - F frame stat entries of:
	--    - left-justified stat name
	--    - right-justified stat value
	--  - (optional divider)
	--  - optional primary weapon stats holder, a listlayout of
	--   - 1 title 'primary weapon' (orange)
	--   - M primary weapon stat entries of:
	--    - left-justified stat name
	--    - right-justified stat value
	--  - (optional divider)
	--  - optional secondary weapon stats holder, a listlayout of
	--   - 1 title 'secondary weapon' (orange)
	--   - N secondary weapon stat entries of:
	--    - left-justified stat name
	--    - right-justified stat value
	--  - (divider)
	--  melee damage
	
	local statsButtonFocus = STATS_BUTTON:GetChild("focus");
	
	local initAlpha = 0;
	
	if (g_statsPanelVisible) then
		initAlpha = 1;
	end

	function StatSortDiscriminator(a,b)
		return tonumber(a.display_order) < tonumber(b.display_order)
	end

	local stats = Player.GetAllStats()
	if stats ~= nil then
		table.sort(stats.item_attributes, StatSortDiscriminator)

		--display all item attributes first
		for id,statInfo in ipairs(stats.item_attributes) do
			if c_Stats[statInfo.stat_id] == true then
				PRIVATE.AddStatRow(statInfo, STATS_LIST, initAlpha)
				c_Stats[statInfo.stat_id] = false
			end
		end

		--then display all attribute categories
		for id,statInfo in ipairs(stats.attribute_categories) do
			if c_Stats[statInfo.stat_id] == true then
				PRIVATE.AddStatRow(statInfo, STATS_LIST, initAlpha)
				c_Stats[statInfo.stat_id] = false
			end
		end

		local tempStats = {}
		local index = 1

		--then display all other required attributes that the player doesn't have
		for i,v in pairs(c_Stats) do
			if v then
				tempStats[index] = i
				index = index + 1
			end
		end
		local emptyStats = Player.GetAttributeCategoryInfo(tempStats)
		if emptyStats ~= nil then
			for i,v in pairs(emptyStats) do
				if v.name and v.description then
					PRIVATE.AddStatRow(v, STATS_LIST, initAlpha)
				end
			end
		end

		--reset the stats filter after they've been set
		for i,v in pairs(c_Stats) do
			c_Stats[i] = true
		end
	end
	
	
	local lo = g_CurrentLoadout or Player.GetCurrentLoadout(g_CurLoadoutType-1)
	if (lo and lo.items) then
		dividerNeeded = true
		
		if (lo.items.primary_weapon) then
			local ii;
			
			if (lo.items.primary_weapon.item_guid) then
				ii = Player.GetItemInfo(lo.items.primary_weapon.item_guid);
			end
			
			if (not ii) then
				ii = Game.GetItemInfoByType(lo.items.primary_weapon.item_sdb_id);
			end
			
			if (ii and ii.attributes) then
				table.sort(ii.attributes, StatSortDiscriminator);
				
				PRIVATE.PushStatsDivider(dividerNeeded, STATS_LIST, initAlpha);
				
				local primaryWeaponTitle = Component.CreateWidget("StatGroupTitle", STATS_LIST);
				primaryWeaponTitle:SetParam("alpha", initAlpha);
				primaryWeaponTitle:GetChild("groupLabel"):SetText(Component.LookupText("PAPERDOLL_STATS_PRIMARY_WEAPON"));
				PRIVATE.SetStatsPanelEntryDims(primaryWeaponTitle)
				primaryWeaponTitle:Show(g_statsPanelVisible);
				PRIVATE.AddDeletableStatsWidget(primaryWeaponTitle);
				
				for _,statInfo in ipairs(ii.attributes) do
					if c_WeaponStatValues[statInfo.dev_name] == true then
						local primaryWeaponStatLine = Component.CreateWidget("StatRow", STATS_LIST);
						primaryWeaponStatLine:SetParam("alpha", initAlpha);
						PRIVATE.SetStatsPanelEntryDims(primaryWeaponStatLine)
						primaryWeaponStatLine:GetChild("statLabel"):SetText(statInfo.display_name);
						local adjustedGearValue = Player.GetAttribute(tonumber(statInfo.stat_id), GEAR_SLOT_PRIMARY_WEAPON);
						local effectiveStatValue = PRIVATE.StatPolicy(GEAR_SLOT_PRIMARY_WEAPON, statInfo, adjustedGearValue);
						primaryWeaponStatLine:GetChild("statValue"):SetText(PRIVATE.RemoveTrailingZeros(unicode.format(statInfo.format, effectiveStatValue)))
						primaryWeaponStatLine:Show(g_statsPanelVisible);
						PRIVATE.AddDeletableStatsWidget(primaryWeaponStatLine);
					end
				end
			
				dividerNeeded = true;
			end
		end
		
		if (lo.items.secondary_weapon) then
			local ii;
			
			if (lo.items.secondary_weapon.item_guid) then
				ii = Player.GetItemInfo(lo.items.secondary_weapon.item_guid);
			end
			
			if (not ii) then
				ii = Game.GetItemInfoByType(lo.items.secondary_weapon.item_sdb_id);
			end
			
			if (ii and ii.attributes) then
				table.sort(ii.attributes, StatSortDiscriminator);
				
				PRIVATE.PushStatsDivider(dividerNeeded, STATS_LIST, initAlpha);
				
				local primaryWeaponTitle = Component.CreateWidget("StatGroupTitle", STATS_LIST);
				primaryWeaponTitle:SetParam("alpha", initAlpha);
				primaryWeaponTitle:GetChild("groupLabel"):SetText(Component.LookupText("PAPERDOLL_STATS_SECONDARY_WEAPON"));
				PRIVATE.SetStatsPanelEntryDims(primaryWeaponTitle)
				primaryWeaponTitle:Show(g_statsPanelVisible);
				PRIVATE.AddDeletableStatsWidget(primaryWeaponTitle);
				
				for _,statInfo in ipairs(ii.attributes) do
					if c_WeaponStatValues[statInfo.dev_name] == true then
						local primaryWeaponStatLine = Component.CreateWidget("StatRow", STATS_LIST);
						primaryWeaponStatLine:SetParam("alpha", initAlpha);
						PRIVATE.SetStatsPanelEntryDims(primaryWeaponStatLine)
						primaryWeaponStatLine:GetChild("statLabel"):SetText(statInfo.display_name);
						local adjustedGearValue = Player.GetAttribute(tonumber(statInfo.stat_id), GEAR_SLOT_SECONDARY_WEAPON);
						local effectiveStatValue = PRIVATE.StatPolicy(GEAR_SLOT_SECONDARY_WEAPON, statInfo, adjustedGearValue);
						primaryWeaponStatLine:GetChild("statValue"):SetText(PRIVATE.RemoveTrailingZeros(unicode.format(statInfo.format, effectiveStatValue)))
						
						primaryWeaponStatLine:Show(g_statsPanelVisible);
						PRIVATE.AddDeletableStatsWidget(primaryWeaponStatLine);
					end
				end
			
				dividerNeeded = true;
			end
		end
		
		-- Check if there are any battleframe bonuses associated with the current frame
		my_frame_id = tostring(lo.item_types.chassis)
		local frame_info = Game.GetItemInfoByType(my_frame_id)
		
		if frame_info and frame_info.default_modules and #frame_info.default_modules > 0 then
			local default_modules = {}
			for i,v in pairs(frame_info.default_modules) do
				default_modules[i] = Game.GetItemInfoByType(v)
			end

			PRIVATE.PushStatsDivider(dividerNeeded, STATS_LIST, initAlpha)

			local battleframeBonusTitle = Component.CreateWidget("StatGroupTitle", STATS_LIST)
			battleframeBonusTitle:SetParam("alpha", initAlpha)
			battleframeBonusTitle:GetChild("groupLabel"):SetText(Component.LookupText("PAPERDOLL_STATS_FRAME_BONUS"))
			PRIVATE.SetStatsPanelEntryDims(battleframeBonusTitle)
			battleframeBonusTitle:Show(g_statsPanelVisible)
			PRIVATE.AddDeletableStatsWidget(battleframeBonusTitle)

			local perkinfo = default_modules and #default_modules ~= 0 and Game.GetPerkModuleInfo()

			for _,statInfo in ipairs(default_modules) do
				local web_icon_id
				for _,perk in pairs(perkinfo) do
					if perk.name == statInfo.name then
						web_icon_id = perk.web_icon_id
						break
					end
				end

				local battleframeBonusLine = Component.CreateWidget("PerkRow", STATS_LIST)
				battleframeBonusLine:SetParam("alpha", initAlpha)
				PRIVATE.SetStatsPanelEntryDims(battleframeBonusLine,2.3)
				battleframeBonusLine:GetChild("perkName"):SetText(statInfo.name)
				battleframeBonusLine:GetChild("perkIcon"):SetIcon(web_icon_id)

				battleframeBonusLine:Show(g_statsPanelVisible)

				--set up the tooltip
				battleframeBonusLine:GetChild("tooltip"):BindEvent("OnMouseEnter", function()
											Tooltip.Show(statInfo.description)
										end)
				battleframeBonusLine:GetChild("tooltip"):BindEvent("OnMouseLeave", function()
											Tooltip.Show(false)
										end)
				PRIVATE.AddDeletableStatsWidget(battleframeBonusLine)
			end

			dividerNeeded = true
		end
	end
	g_statsDirty = false;
end

function PRIVATE.StatPolicy(gearSlot, statInfo, adjustedGearValue)
	local STAT_ID_RELOAD = 1370
	local STAT_ID_SWITCH = 1367
	local STAT_ID_HP = 6;
	local STAT_ID_HP_REGEN = 7;
	local STAT_ID_BONUS_HP_PCT = 1395;
	local STAT_ID_BONUS_HP_REGEN = 1396;
	local STAT_ID_SPRINT_SPEED = 1377
	local STAT_ID_RUN_SPEED = 12
	local STAT_ID_AMMO_CAPACITY = 1372
	
	if statInfo.is_scalar == true then
		adjustedGearValue = adjustedGearValue * 100
	end
	
	if (statInfo.stat_id == STAT_ID_RELOAD or statInfo.stat_id == STAT_ID_SWITCH) then
		--value given is base percentage (100) of reload/switch time decreased by gear.  We want to display % speed increased by.
		return 100 - adjustedGearValue
	elseif (statInfo.stat_id == STAT_ID_HP) then
		local bonusHpPercent = Player.GetAttribute(STAT_ID_BONUS_HP_PCT, GEAR_SLOT_FRAME) or 0;
		local hpMultiplier = (100 + bonusHpPercent)/100;
		return adjustedGearValue * hpMultiplier;
	elseif (statInfo.stat_id == STAT_ID_HP_REGEN) then
		local bonusHpRegen = Player.GetAttribute(STAT_ID_BONUS_HP_REGEN, GEAR_SLOT_FRAME) or 0;
		return adjustedGearValue + bonusHpRegen;
	elseif (statInfo.stat_id == STAT_ID_SPRINT_SPEED) then
		local sprintMultiplier = Player.GetAttribute(STAT_ID_SPRINT_SPEED, GEAR_SLOT_FRAME) or 0
		sprintMultiplier = sprintMultiplier/100
		local runSpeed = Player.GetAttribute(STAT_ID_RUN_SPEED, GEAR_SLOT_FRAME) or 0
		return sprintMultiplier * runSpeed
	elseif (statInfo.stat_id == STAT_ID_AMMO_CAPACITY) then
		--value given is ammo capacity modifier itself (default 100%).  We want to display the adjustment to this modifier.
		return adjustedGearValue - 100
	elseif statInfo.value ~= nil then
		if (statInfo.inverse) then
			return math.min(statInfo.value, adjustedGearValue);
		else
			return math.max(statInfo.value, adjustedGearValue);
		end
	else
		return adjustedGearValue
	end
end


function PRIVATE.SetStatsPanelEntryDims(w,customheightmultiplier)
	if customheightmultiplier then
		w:SetDims("left:0%; right:100%; top:0%; height:"..tostring(15*customheightmultiplier))
	else
		w:SetDims("left:0%; right:100%; top:0%; height:15");
	end
end

function PRIVATE.PushStatsDivider(dividerNeeded, parent, initAlpha)
	if (dividerNeeded) then
		local div = Component.CreateWidget("StatDivider", parent);
		div:SetParam("alpha", initAlpha);
		PRIVATE.SetStatsPanelEntryDims(div)
		PRIVATE.AddDeletableStatsWidget(div);
	end
end

function PRIVATE.CloseStatsPanel()
	if (g_statsPanelVisible) then
		PRIVATE.ToggleStatsPanel();
	end
end

function PRIVATE.ToggleStatsPanel()
	if not g_statsPanelVisible and g_statsDirty then
		PRIVATE.UpdateStatsPanel();
	end
	g_statsPanelVisible = not g_statsPanelVisible;
	System.PlaySound(SOUND_STATS_CLICK)
	-- and reposition, probably. unless it was always in terms of bottom? but we'll want to do so over some duration either way

	PRIVATE.UpdateStatVisibility();
	PRIVATE.SlideStats();

	STATS_LIST:SetDims("height:_; top:"..-g_ScrollAmount)

	UpdateScrollBarSettings()
end

function PRIVATE.GetStatsPanelHeight()
	local llHeight = STATS_LIST:GetContentBounds().height;
	return llHeight;
end

function PRIVATE.GetCappedStatsPanelHeight()
	local MAX_STATS_PANEL_HEIGHT = 450;
	local cappedHeight = math.min(MAX_STATS_PANEL_HEIGHT, PRIVATE.GetStatsPanelHeight());
	
	return cappedHeight;
end

function PRIVATE.UpdateStatVisibility()
	if (g_deletableStatsPieces and #g_deletableStatsPieces > 0) then
		if (g_statsPanelVisible) then
			local DELAY_INCREMENT = STATS_FADE_DUR / #g_deletableStatsPieces;
			local FADE_DUR = 0.1;
			local delay = STATS_SLIDE_DUR;

			STATS_SCROLLER:ParamTo("alpha", 1, .15, "smooth")

			STATS_SCROLLER:Show(.15)
			
			for _, w in ipairs(g_deletableStatsPieces) do
				w:Show();
				w:ParamTo("alpha", 1, FADE_DUR, delay);
				delay = delay + DELAY_INCREMENT;
			end
		else
			local DELAY_INCREMENT = STATS_FADE_DUR / #g_deletableStatsPieces;
			local FADE_DUR = 0.1;
			local delay = STATS_FADE_DUR;

			STATS_SCROLLER:ParamTo("alpha", 0, 0.1)
			
			for _, w in ipairs(g_deletableStatsPieces) do
				w:ParamTo("alpha", 0, FADE_DUR, delay);
				delay = delay - DELAY_INCREMENT;
			end
		end
	end
end

function PRIVATE.SlideStats()
	local collapsedStatsGroup = STATS_HOLDER:GetChild("paperdollStatsCollapsedBgGroup");
	
	local expandedStatsGroup = STATS_HOLDER:GetChild("paperdollStatsExpandedBgGroup");
	local leftBar = expandedStatsGroup:GetChild("paperdollStatsBgLeftBar");
	local rightBar = expandedStatsGroup:GetChild("paperdollStatsBgRightBar");
	local topBg = expandedStatsGroup:GetChild("paperdollStatsBgTop");
	local bottomBg = expandedStatsGroup:GetChild("paperdollStatsBgBottom");
	
	local BG_FADE_DUR = 0.25
	
	local statsArrow = STATS_BUTTON:GetChild("chevron");
	
	if (g_statsPanelVisible) then
		collapsedStatsGroup:ParamTo("alpha", 0, STATS_SLIDE_DUR);
		
		expandedStatsGroup:SetParam("alpha", 1);
		leftBar:SetParam("alpha", 0);
		rightBar:SetParam("alpha", 0);
		topBg:SetParam("alpha", 0);
		bottomBg:SetParam("alpha", 0);
		leftBar:ParamTo("alpha", 1, STATS_SLIDE_DUR);
		rightBar:ParamTo("alpha", 1, STATS_SLIDE_DUR);
		topBg:ParamTo("alpha", 0.95, STATS_SLIDE_DUR);
		bottomBg:ParamTo("alpha", 0.95, STATS_SLIDE_DUR);
	
		STATS_HOLDER:MoveTo("left:_; right:_; height:"..tostring(STATS_PANEL_HEIGHT).."; bottom:_", STATS_SLIDE_DUR);
		statsArrow:InvertVertical(true);
	else
		collapsedStatsGroup:ParamTo("alpha", 0.8, STATS_FADE_DUR, STATS_SLIDE_DUR);
		
		expandedStatsGroup:SetParam("alpha", 1);
		leftBar:SetParam("alpha", 1);
		rightBar:SetParam("alpha", 1);
		topBg:SetParam("alpha", 0.95);
		bottomBg:SetParam("alpha", 0.95);
		leftBar:ParamTo("alpha", 0, STATS_SLIDE_DUR, STATS_FADE_DUR);
		rightBar:ParamTo("alpha", 0, STATS_SLIDE_DUR, STATS_FADE_DUR);
		topBg:ParamTo("alpha", 0, STATS_SLIDE_DUR, STATS_FADE_DUR);
		bottomBg:ParamTo("alpha", 0, STATS_SLIDE_DUR, STATS_FADE_DUR);
		
		STATS_HOLDER:MoveTo("left:_; right:_; height:20; bottom:_", STATS_SLIDE_DUR, STATS_FADE_DUR);
		statsArrow:InvertVertical(false);
	end
end


function PRIVATE.AddDeletableStatsWidget(w)
	table.insert(g_deletableStatsPieces, w);
end

function PRIVATE.CheckRepairButton()
	REPAIR_BUTTON:Enable(PRIVATE.HasTerminalAuth() and g_CurLoadoutType == LOADOUT_PVE);
end

function PRIVATE.CheckPaintShopButton()
	PAINT_SHOP_BUTTON:Enable(PRIVATE.HasTerminalAuth());
end

function PRIVATE.UpdateTitleDropdown(titles)
	d_titles = {}
	for id, data in pairs( titles ) do
		table.insert(d_titles, {id = id, name = data.title});
	end
	
	local my_title_idx = 1;
	-- sort alphabetically
	table.sort(d_titles, function(a,b)
		return a.name < b.name;
	end);
	
	-- add the "no title" option
	table.insert(d_titles, 1, {
		id=0,
		name = Component.LookupText("NO_TITLE");
	});
	
	local my_info = Game.GetTargetInfo(Player.GetTargetId());
	local my_title = my_info.title;
	local my_title_idx = 0;

	TITLE_DROPDOWN:ClearItems();
	for i,title in pairs(d_titles) do
		local parsedTitle = Component.ApplyLanguageRules(title.name);
		
		TITLE_DROPDOWN:AddItem(parsedTitle);
		
		if ((parsedTitle == my_title) or (my_title == nil and title.id == 0)) then
			my_title_idx = i;
		end
	end
	
	-- PSTODO: this next line ripples out to PRIVATE.OnSelectTitle(). any way to know not to respond to this?
	TITLE_DROPDOWN:SetSelectedByIndex(my_title_idx)
	TITLE_DROPDOWN:BindEvent("OnSelect", PRIVATE.OnSelectTitle);
end

function PRIVATE.OnSelectTitle()
	local newTitleID = tonumber(d_titles[select(2,TITLE_DROPDOWN:GetSelected())].id)
	
	if (newTitleID) then
		local UPLOAD_URL = System.GetOperatorSetting("clientapi_host").."/api/v3/characters/"..d_charId.."/titles/set_title";
		System.PlaySound(SOUND_TITLE_CLICK)
		if (not HTTP.IsRequestPending(UPLOAD_URL)) then
			local args = {
				title_id = newTitleID,
			};
				
			HTTP.IssueRequest(UPLOAD_URL, "POST", args, function(resp, err)
					if (err) then
						error("Title change failed! Error: "..tostring(err));
					end
				end);
		end
	end
end

-- known grossness, until we've got something better
function PRIVATE.GetItemInfoForSlotFromLoadout(loadout, slot)
	if (loadout) then
		if (loadout.items and slot == 1) then
			if (loadout.items.primary_weapon) then
				local itemTypeId = loadout.items.primary_weapon.item_sdb_id;
				local itemId = loadout.items.primary_weapon.item_guid;
				
				local itemInfo = nil;
				
				if (itemId) then
					itemInfo = Player.GetItemInfo(itemId);
				elseif (itemTypeId) then
					itemInfo = Game.GetItemInfoByType(itemTypeId);
				end
				
				return itemInfo;
			end
		elseif (loadout.items and slot == 2) then
			if (loadout.items.secondary_weapon) then
				local itemTypeId = loadout.items.secondary_weapon.item_sdb_id;
				local itemId = loadout.items.secondary_weapon.item_guid;
				
				local itemInfo = nil;
				
				if (itemId) then
					itemInfo = Player.GetItemInfo(itemId);
				elseif (itemTypeId) then
					itemInfo = Game.GetItemInfoByType(itemTypeId);
				end
				
				return itemInfo;
			end
		elseif (loadout.items and slot == 157) then
			if (loadout.items.vehicle) then
				local itemTypeId = loadout.items.vehicle;
			
				if (itemTypeId) then
					itemInfo = Game.GetItemInfoByType(itemTypeId);
				end

				return itemInfo;
			end
		elseif (loadout.items and slot == 158) then
			if (loadout.items.glider) then
				local itemTypeId = loadout.items.glider;

				if (itemTypeId) then
					itemInfo = Game.GetItemInfoByType(itemTypeId);
				end

				return itemInfo;
			end
		elseif loadout.modules then

			--check chassis items
			local chassisModules = loadout.modules.chassis;
			for _, modInfo in pairs(chassisModules) do
				if modInfo.slot_type_id == slot then
					local itemTypeId = modInfo.item_sdb_id;
					local itemId = modInfo.item_guid;
					
					local itemInfo = nil;

					if (itemId and itemId ~= 0) then
						itemInfo = Player.GetItemInfo(itemId);
					end
					
					if (not itemInfo) then
						itemInfo = Game.GetItemInfoByType(itemTypeId);
					end
					return itemInfo;
				end
			end

			--check backpack items
			local backpackModules = loadout.modules.backpack
			for _, modInfo in pairs(backpackModules) do
				if modInfo.slot_type_id == slot then
					local itemTypeId = modInfo.item_sdb_id;
					local itemId = modInfo.item_guid;
					
					local itemInfo = nil;

					if (itemId and itemId ~= 0) then
						itemInfo = Player.GetItemInfo(itemId);
					end
					
					if (not itemInfo) then
						itemInfo = Game.GetItemInfoByType(itemTypeId);
					end
					return itemInfo;
				end
			end
		end
	end
	return nil --need to return something in case nothing is found
end

--create for optimization to avoid using Player or Game functions
function PRIVATE.GetItemIdForSlotFromLoadout(loadout, slot)
	local idToReturn = nil
	if (loadout) then
		if (loadout.items and loadout.items.primary_weapon and slot == 1) then
			local itemTypeId = loadout.items.primary_weapon.item_sdb_id;
			local itemId = loadout.items.primary_weapon.item_guid;
			
			if (itemId) then
				idToReturn = itemId
			elseif (itemTypeId) then
				idToReturn = itemTypeId
			end
			
			return idToReturn
		elseif (loadout.items and loadout.items.secondary_weapon and slot == 2) then
			local itemTypeId = loadout.items.secondary_weapon.item_sdb_id;
			local itemId = loadout.items.secondary_weapon.item_guid;
			
			if (itemId) then
				idToReturn = itemId
			elseif (itemTypeId) then
				idToReturn = itemTypeId
			end
			
			return idToReturn
		elseif (loadout.items and loadout.items.vehicle and slot == 157) then
				idToReturn = loadout.items.vehicle
				return idToReturn
		elseif (loadout.items and loadout.items.glider and slot == 158) then
				idToReturn = loadout.items.glider
				return idToReturn
		elseif loadout.modules then

			--check chassis items
			local chassisModules = loadout.modules.chassis;
			for _, modInfo in pairs(chassisModules) do
				if modInfo.slot_type_id == slot then
					local itemTypeId = modInfo.item_sdb_id;
					local itemId = modInfo.item_guid;

					if (itemId and itemId ~= 0) then
						idToReturn = itemId
					end
					
					if (not idToReturn) then
						idToReturn = itemTypeId
					end

					return idToReturn;
				end
			end

			--check backpack items
			local backpackModules = loadout.modules.backpack
			for _, modInfo in pairs(backpackModules) do
				if modInfo.slot_type_id == slot then
					local itemTypeId = modInfo.item_sdb_id;
					local itemId = modInfo.item_guid;

					if (itemId and itemId ~= 0) then
						idToReturn = itemId
					end
					
					if (not idToReturn) then
						idToReturn = itemTypeId
					end
					return idToReturn;
				end
			end
		end
	end
	return nil --need to return something in case nothing is found
end

function PRIVATE.PlayerCanEquipItem(itemSdbId)
	Debug.Log("### PlayerCanEquipItem : "..tostring(itemSdbId));
	return true;
end

function PRIVATE.ProcessItemDropOnSlot(slotId, dropData)
	Debug.Log("### PRIVATE.ProcessItemDropOnSlot: dropData is "..tostring(dropData));
	-- dropData should have:
	-- - type ("item_sdb_id", ignored)
	-- - from ("inventory", DRAG_ORIGIN ("paperdollslotting"), ignored anyway right now)
	-- - itemId (item GUID if any)
	-- - itemSdbId (item SDB id)
	
	-- if we're here, the slot should be 'unlocked' and we only need to check:
	-- - does the item even go in this slot, and
	-- - can the player equip this item anyway

	if SLOT_TYPE_INFO[slotId].pvpDisabled and g_CurLoadoutType == LOADOUT_PVP then
		--This slot is disabled in pvp mode
		return
	end
	
	local canEquip = PRIVATE.PlayerCanEquipItem(dropData.itemSdbId);
	local itemGoesInSlot = Game.CanItemGoInSlot(dropData.itemSdbId, slotId, g_CurLoadoutType-1)
	
	Debug.Log("### ProcessItemDropOnSlot result: canEquip = "..tostring(canEquip)..", itemGoesInSlot = "..tostring(itemGoesInSlot));
	
	local successfulRequest = false;
	
	if (canEquip and itemGoesInSlot) then
		-- ok let's try then
		local li = g_CurrentLoadout or Player.GetCurrentLoadout(g_CurLoadoutType-1)

		if SLOT_TYPE_INFO[slotId].type == "ability" and not Player.IsInCombat() then
			System.PlaySound(SOUND_ABILITY_DROP)
		end
		Debug.Log("### Player.RequestSlotGear("..tostring(li.id)..", "..tostring(dropData.itemSdbId)..", "..tostring(dropData.itemId)..", "..tostring(slotId)..", "..tostring(g_CurLoadoutType-1)..")")
		Player.RequestSlotGear(li.id, dropData.itemSdbId, dropData.itemId, slotId, g_CurLoadoutType-1);
		successfulRequest = true;
		PRIVATE.ProgressEquipTutorial(slotId)
		System.PlaySound(SOUND_EQUIP_SUCCESS)
	else
		-- this is a valid module-slotting request if:
		-- x the thing they dropped on us is a module, and
		-- o they could equip that module
		-- o the thing they dropped on is an item with at least one compatible module slot
		
		local moduleItemTypeInfo = Game.GetItemInfoByType(dropData.itemSdbId);
		local modInfoTable = LIB_ITEMS.GetModuleTypeInfo(moduleItemTypeInfo.subTypeId);
		
		if (modInfoTable) then
			local droppedOnSlot = g_dragDropSlots[slotId];
			
			if (droppedOnSlot) then
				Debug.Log("### module drop request. droppedOnSlot.itemId = "..tostring(droppedOnSlot.itemId)..", droppedOnSlot.itemTypeId = "..tostring(droppedOnSlot.itemTypeId)..", moduleItemTypeInfo.itemTypeId = "..tostring(moduleItemTypeInfo.itemTypeId));
				PanelHelper.RequestPanel("ModuleSlotting", {item_guid = droppedOnSlot.itemId, itemTypeId = droppedOnSlot.itemTypeId, ModuleId = moduleItemTypeInfo.itemTypeId});
				successfulRequest = true;
				PRIVATE.ProgressEquipTutorial(slotId)
			end
		end
	end

	if g_IsTutorial == true and successfulRequest ~= true then
		Component.GenerateEvent("TUTORIAL_PROGRESS")
		if(g_TutorialItemID == tonumber(dropData.itemSdbId)) then
			Game.SendUIMessageToEncounter(g_TutorialEncounterID, "ItemEquipFail", tostring({success = true}))
		end
	end
end

function PRIVATE.ProgressEquipTutorial(slotId)
	if g_IsTutorial == true then
		Component.GenerateEvent("TUTORIAL_PROGRESS")
		if(g_TutorialSlotID == slotId) then
			Attract.HideAttractor(g_dragDropSlots[slotId])
			Component.GenerateEvent("MY_INVENTORY_ITEM_ATTRACT_END", nil);
			if cb_ArrowAnimLoop ~= nil then
				cb_ArrowAnimLoop:Cancel()
			end
			Component.GenerateEvent("NPE_TUTORIAL_END_ARROW_REQUEST")
			Game.SendUIMessageToEncounter(g_TutorialEncounterID, "ItemEquipped", tostring({success = true}))
			Component.GenerateEvent("ON_NPE_LOADOUT_TUTORIAL_END")
		end
	end
end

function PRIVATE.CreateContextMenu(DDES_OR_DDAS)
	if (DDES_OR_DDAS.itemTypeId) then
		local CONTEXTMENU = ContextualMenu.Create()
		local itemInfo
		if DDES_OR_DDAS.itemId then
			itemInfo = Player.GetItemInfo(DDES_OR_DDAS.itemId);
		else
			itemInfo = Game.GetItemInfoByType(DDES_OR_DDAS.itemTypeId);
		end
		CONTEXTMENU:AddLabel({label=itemInfo.name, color=itemInfo.rarity, icon={icon=itemInfo.web_icon_id}})
		CONTEXTMENU:AddButton({label_key="SUBMENU_EXAMINE_DOT_DOT_DOT"}, function(args)
			PanelHelper.RequestPanel("ModuleSlotting", {item_guid = DDES_OR_DDAS.itemId, itemTypeId = DDES_OR_DDAS.itemTypeId});
		end)
		CONTEXTMENU:AddButton({label_key="ADD_ITEM_LINK"}, function(args)
			ChatLib.AddItemLinkToChatInput(itemInfo.itemTypeId, itemInfo.hidden_modules, itemInfo.slotted_modules)
		end)
		CONTEXTMENU:Show()
	end
end

function PRIVATE.LogHTTPPostResult(args, err)
	Debug.Log("LogHTTPPostResult: args = "..tostring(args));
	Debug.Log("LogHTTPPostResult: err = "..tostring(err));
end

function PRIVATE.SetLocalDragInfo(dragInfo)
	g_localDragInfo = dragInfo
end

function PRIVATE.QueueStatUpdate()
	if g_statsPanelVisible then
		if not g_statUpdateQueued then
			g_statUpdateQueued = true;
			callback(function()
				g_statUpdateQueued = false;
				PRIVATE.UpdateStatsPanel();
			end, nil, 0.2);
		end
	else
		g_statsDirty = true;
	end
end

-------
-- DDAS_OR_DDES
-------

function DDAS_OR_DDES_API.OnRightClick(DDAS_OR_DDES)
	PRIVATE.CreateContextMenu(DDAS_OR_DDES);
end

function DDAS_OR_DDES_API.OnDrop(DDAS_OR_DDES, TRIGGERING_DROP_TARGET)
	Debug.Log("### DDAS_OR_DDES_API.OnDrop: locked by level = ", DDAS_OR_DDES.lockedByLevel)
	local dropInfoString = TRIGGERING_DROP_TARGET:GetDropInfo();
	local dropData = jsontotable(dropInfoString);
	if (not DDAS_OR_DDES.lockedByLevel) then
		PRIVATE.ProcessItemDropOnSlot(DDAS_OR_DDES.slotId, dropData);
	elseif dropData ~= nil and g_TutorialItemID == tonumber(dropData.itemSdbId) then
		Game.SendUIMessageToEncounter(g_TutorialEncounterID, "ItemEquipFail", tostring({success = true}))
	end
end

function DDAS_OR_DDES_API.SetDragDropEligible(DDAS_OR_DDES, valid_slot, meets_level_req, check_lock)
	local ANIM_DUR = 0.1;
	local FADE_ALPHA = 0.1;
	local LOW_LEVEL_ALPHA = 0.5;
	local locked = false
	if check_lock then
		locked = DDAS_OR_DDES.LOCK_ICON:IsVisible()
	end
	
	if DDAS_OR_DDES.pvpDisabled and g_CurLoadoutType == LOADOUT_PVP then
		--this slot is always invalid during pvp
		valid_slot = false
	end
	
	if (valid_slot and meets_level_req and not locked) then
		--valid slot
		DDAS_OR_DDES.DROP_TARGET:Show()
		DDAS_OR_DDES.ITEM_CARD:Enable()
		DDAS_OR_DDES.GROUP:ParamTo("alpha", 1, ANIM_DUR);
		DDAS_OR_DDES.LOW_LEVEL:ParamTo("alpha", 0, ANIM_DUR)
	else
		DDAS_OR_DDES.DROP_TARGET:Hide()
		if valid_slot and not locked then
			--valid slot but too low level
			DDAS_OR_DDES.GROUP:ParamTo("alpha", 1, ANIM_DUR);
			DDAS_OR_DDES.LOW_LEVEL:ParamTo("alpha", LOW_LEVEL_ALPHA, ANIM_DUR)
		else
			--invalid slot
			DDAS_OR_DDES.GROUP:ParamTo("alpha", FADE_ALPHA, ANIM_DUR);
			DDAS_OR_DDES.LOW_LEVEL:ParamTo("alpha", 0, ANIM_DUR)
		end
	end
end

function DDAS_OR_DDES_API.SetNumSlots(DDAS_OR_DDES, numSlots)
	DDAS_OR_DDES.numSlots = numSlots;

	if (numSlots == 1) then
		DDAS_OR_DDES.SLOT1:Show(true);
		DDAS_OR_DDES.SLOT2:Show(false);
		DDAS_OR_DDES.SLOT3:Show(false);
		DDAS_OR_DDES.SLOT1_1:Show(true);
		DDAS_OR_DDES.SLOT2_1:Show(false);
		DDAS_OR_DDES.SLOT2_2:Show(false);
		DDAS_OR_DDES.SLOT3_1:Show(false);
		DDAS_OR_DDES.SLOT3_2:Show(false);
		DDAS_OR_DDES.SLOT3_3:Show(false);
	elseif (numSlots == 2) then
		DDAS_OR_DDES.SLOT1:Show(false);
		DDAS_OR_DDES.SLOT2:Show(true);
		DDAS_OR_DDES.SLOT3:Show(false);
		DDAS_OR_DDES.SLOT1_1:Show(false);
		DDAS_OR_DDES.SLOT2_1:Show(true);
		DDAS_OR_DDES.SLOT2_2:Show(true);
		DDAS_OR_DDES.SLOT3_1:Show(false);
		DDAS_OR_DDES.SLOT3_2:Show(false);
		DDAS_OR_DDES.SLOT3_3:Show(false);
	elseif (numSlots == 3) then
		DDAS_OR_DDES.SLOT1:Show(false);
		DDAS_OR_DDES.SLOT2:Show(false);
		DDAS_OR_DDES.SLOT3:Show(true);
		DDAS_OR_DDES.SLOT1_1:Show(false);
		DDAS_OR_DDES.SLOT2_1:Show(false);
		DDAS_OR_DDES.SLOT2_2:Show(false);
		DDAS_OR_DDES.SLOT3_1:Show(true);
		DDAS_OR_DDES.SLOT3_2:Show(true);
		DDAS_OR_DDES.SLOT3_3:Show(true);
	else
		if (numSlots ~= 0) then
			warn("DDAS_OR_DDES_API.SetNumSlots didn't expect numSlots = "..tostring(numSlots)..", treating it as 0");
		end
		
		-- 0, or failure
		DDAS_OR_DDES.SLOT1:Show(false);
		DDAS_OR_DDES.SLOT2:Show(false);
		DDAS_OR_DDES.SLOT3:Show(false);
		DDAS_OR_DDES.SLOT1_1:Show(false);
		DDAS_OR_DDES.SLOT2_1:Show(false);
		DDAS_OR_DDES.SLOT2_2:Show(false);
		DDAS_OR_DDES.SLOT3_1:Show(false);
		DDAS_OR_DDES.SLOT3_2:Show(false);
		DDAS_OR_DDES.SLOT3_3:Show(false);
	end
end

function DDAS_OR_DDES_API.SetSlotColor(DDAS_OR_DDES, slotIndex, slotColor, filled)
	assert(MIN_GEM_SLOTS < slotIndex and slotIndex <= DDAS_OR_DDES.numSlots);
	
	local slot = nil;
	
	if (DDAS_OR_DDES.numSlots == 1) then
		slot = DDAS_OR_DDES.SLOT1_1;
	elseif (DDAS_OR_DDES.numSlots == 2) then
		if (slotIndex == 1) then
			slot = DDAS_OR_DDES.SLOT2_1;
		else
			slot = DDAS_OR_DDES.SLOT2_2;
		end
	elseif (DDAS_OR_DDES.numSlots == 3) then
		if (slotIndex == 1) then
			slot = DDAS_OR_DDES.SLOT3_1;
		elseif (slotIndex == 2) then
			slot = DDAS_OR_DDES.SLOT3_2;
		else
			slot = DDAS_OR_DDES.SLOT3_3;
		end
	end
	
	if (slot) then
		local region;
		
		if (filled) then
			region = "modulePreview_full";
		else
			region = "modulePreview_empty";
		end
		
		local tint = LIB_ITEMS.GetModuleColorValue(slotColor, filled);
		
		slot:SetRegion(region);
		slot:SetParam("tint", tint);
	end
end

function DDAS_OR_DDES_API.SetUnlocked(DDAS_OR_DDES)
	DDAS_OR_DDES.LOCK_ICON:Hide();
	DDAS_OR_DDES.LOCK_TEXT:Hide();
	DDAS_OR_DDES.DROP_TEXT:Show();
	
	DDAS_OR_DDES.lockedByLevel = false;
end

function DDAS_OR_DDES_API.SetLockLevel(DDAS_OR_DDES, level)
	DDAS_OR_DDES.LOCK_ICON:Show();
	DDAS_OR_DDES.LOCK_TEXT:Show();
	DDAS_OR_DDES.LOCK_TEXT:SetText(Component.LookupText("PAPERDOLL_LEVEL_REQ", level));
	DDAS_OR_DDES.DROP_TEXT:Hide();
	
	DDAS_OR_DDES.lockedByLevel = true;
end

function DDAS_OR_DDES_API.SetFull(DDAS_OR_DDES)
	DDAS_OR_DDES.LOCK_ICON:Hide();
	DDAS_OR_DDES.LOCK_TEXT:Hide();
	DDAS_OR_DDES.DROP_TEXT:Hide();
end

function DDAS_OR_DDES_API.UpdateGemSlots(DDAS_OR_DDES, info)
	local itemModuleSlotsInfo = Game.GetModuleSlotsForItem(info.itemTypeId);
	
	if (itemModuleSlotsInfo) then
		DDAS_OR_DDES:SetNumSlots(#itemModuleSlotsInfo);
		DDAS_OR_DDES.itemModuleSlotsInfo = itemModuleSlotsInfo
		if (info.itemId) then
			for i = 1, #itemModuleSlotsInfo do
				local slotColor = itemModuleSlotsInfo[i];
				local slottedItemId = Player.GetSlottedItemAtIndex(info.itemId, i);
				
				local slotFilled;
				if (slottedItemId) then
					slotFilled = true;
					-- PSTODO oh, and in that case we need the color off the slotted module really, because it might not match the slot
				else
					slotFilled = false;
				end
				
				DDAS_OR_DDES:SetSlotColor(i, slotColor, slotFilled);
			end
		end
	else
		-- failed to get slot info? no slots i guess
		DDAS_OR_DDES:SetNumSlots(0);
	end
end

function DDAS_OR_DDES_API.BeginDrag(DDAS_OR_DDES)
	Debug.Log("### BeginDrag from slot "..tostring(DDAS_OR_DDES.slotId));
	
	-- begin a drag/drop of item_sdb_id, loaded with the other data from our slot
	local dragInfo = {
		type = DRAG_ITEM_TYPE,
		from = DRAG_ORIGIN,
		itemId = DDAS_OR_DDES.itemId,
		itemSdbId = DDAS_OR_DDES.itemTypeId,
		slotId = DDAS_OR_DDES.slotId
	}
	
	-- PSTODO: same fade/highlight logic as when we're dragging anything else goes in here
	
	PRIVATE.SetLocalDragInfo(dragInfo);
	Component.BeginDragDrop(DRAG_ITEM_TYPE, tostring(dragInfo), nil);
end

--if an ability is dragged and dropped on its own slot, this function is called
function DDAS_OR_DDES_API.MouseUp(DDAS_OR_DDES)
	Debug.Log("### ON MOUSE UP")

	--Cause the ability to return to where it was dragged from
	local endArgs = {
	canceled = false,
	dragdata = nil }
	OnDragDropEnd(endArgs)

	--prevent OnDragDrop from responding to attempts to drop the item again by clearing the drag data
	g_localDragInfo = nil

end

function DDAS_OR_DDES_API.ShowDurabilityTip(DDAS_OR_DDES)
	if (PRIVATE.HasTerminalAuth()) then
		Tooltip.Show(Component.LookupText("GEAR_GARAGE_REPAIR_TIP"))
	else
		Tooltip.Show(Component.LookupText("GEAR_REMOTE_REPAIR_TIP"))
	end
end

function DDAS_OR_DDES_API.SetHotkey(DDAS_OR_DDES, slotInfo)
	if slotInfo.hotkey ~= nil and slotInfo.hotkeyCat ~= nil then
		--create a hotkey
		local keybinds = System.GetKeyBindings(slotInfo.hotkeyCat, false)
		if DDAS_OR_DDES.HOTKEY == nil then
			DDAS_OR_DDES.HOTKEY = InputIcon.CreateVisual(DDAS_OR_DDES.GROUP)
		end
		DDAS_OR_DDES.HOTKEY:SetBind(keybinds[slotInfo.hotkey][1])
		local textWidth = 0
		if DDAS_OR_DDES.SLOT_NAME_TEXT ~= nil then
			textWidth = DDAS_OR_DDES.SLOT_NAME_TEXT:GetTextDims().width
		end
		DDAS_OR_DDES.HOTKEY:SetDims("top:-12; left:"..tostring(textWidth + 13).."; height:17.55; width:22.1")
	elseif DDAS_OR_DDES.HOTKEY ~= nil then
		DDAS_OR_DDES.HOTKEY:Destroy()
	end
end

-------
-- DDAS
-------

function ConstructDragDropAbilitySlot(PARENT, slotId)
	local DDAS = {GROUP=Component.CreateWidget("DragDropAbilitySlot", PARENT)};
	DDAS.slotId = slotId;
	DDAS.needsRepair = false;
	DDAS.GROUP:SetDims("width:80; height:80; left:0; top:0");
	DDAS.FOCUS = DDAS.GROUP:GetChild("Focus");
	
	DDAS.ITEM_CARD = ItemCard.Create(DDAS.FOCUS:GetChild("CardGroup"));
	
	DDAS.ABILITY_HKM_TEXT = DDAS.GROUP:GetChild("SlotNameGroup"):GetChild("AbilityHKMText");
	DDAS.ABILITY_HKM_FOCUS = DDAS.GROUP:GetChild("SlotNameGroup"):GetChild("Focus");
	DDAS.ABILITY_HKM_REPAIR = DDAS.GROUP:GetChild("SlotNameGroup"):GetChild("RepairMe");
	
	DDAS.SLOT_NUMBER_TEXT = DDAS.GROUP:GetChild("SlotNumberText");
	DDAS.LOW_LEVEL = DDAS.FOCUS:GetChild("LowLevel");
	
	-- focus children
	DDAS.HKM = DDAS.FOCUS:GetChild("HKM");
	DDAS.DROP_TEXT = DDAS.FOCUS:GetChild("DropToEquip");
	DDAS.LOCK_ICON = DDAS.FOCUS:GetChild("Lock");
	DDAS.LOCK_TEXT = DDAS.FOCUS:GetChild("LevelReq");
	DDAS.OUTLINE = DDAS.FOCUS:GetChild("AbilitiesCircle")
	
	-- many other parts of the FOCUS ...
	
	-- children of GEM_SLOTS
	DDAS.GEM_SLOTS = DDAS.GROUP:GetChild("GemSlots");
	DDAS.SLOT1 = DDAS.GEM_SLOTS:GetChild("Slot1");
	DDAS.SLOT2 = DDAS.GEM_SLOTS:GetChild("Slot2");
	DDAS.SLOT3 = DDAS.GEM_SLOTS:GetChild("Slot3");
	
	DDAS.SLOT1_1 = DDAS.GEM_SLOTS:GetChild("Slot1_1");
	DDAS.SLOT2_1 = DDAS.GEM_SLOTS:GetChild("Slot2_1");
	DDAS.SLOT2_2 = DDAS.GEM_SLOTS:GetChild("Slot2_2");
	DDAS.SLOT3_1 = DDAS.GEM_SLOTS:GetChild("Slot3_1");
	DDAS.SLOT3_2 = DDAS.GEM_SLOTS:GetChild("Slot3_2");
	DDAS.SLOT3_3 = DDAS.GEM_SLOTS:GetChild("Slot3_3");
	
	-- lib_Attract support
	DDAS.AHB = DDAS.GROUP:GetChild("attractHookBack");
	DDAS.AHF = DDAS.GROUP:GetChild("attractHookFront");
	
	for k,v in pairs(DDAS_API) do
		DDAS[k] = v;
	end
	
	for k,v in pairs(DDAS_OR_DDES_API) do
		DDAS[k] = v;
	end
	
	-- set up drop target:
	DDAS.ITEM_CARD:AddHandler("OnRightMouse", function()
		DDAS:OnRightClick();
	end);
	
	DDAS.ITEM_CARD:AddHandler("OnMouseDown", function()
		DDAS:BeginDrag();
	end);

	DDAS.ITEM_CARD:AddHandler("OnMouseUp", function()
		DDAS:MouseUp();
	end);
	
	DDAS.ITEM_CARD:AddHandler("OnDragDrop", function()
		DDAS:OnDrop(DDAS.ITEM_CARD);
	end);
	
	DDAS.ITEM_CARD:SetDragDropAcceptTypes("item_sdb_id");
	
	-- secondary drag-drop handling for when item cards aren't shown
	DDAS.DROP_TARGET = DDAS.FOCUS:GetChild("DropTarget");
	DDAS.DROP_TARGET:SetAcceptTypes("item_sdb_id");
	DDAS.DROP_TARGET:BindEvent("OnDragDrop", function()
		DDAS:OnDrop(DDAS.DROP_TARGET);
	end);
	
	-- slot name rollover
	DDAS.ABILITY_HKM_FOCUS:BindEvent("OnMouseEnter", function()
		DDAS.ShowDurabilityTip();
	end);
	
	DDAS.ABILITY_HKM_FOCUS:BindEvent("OnMouseLeave", function()
		Tooltip.Show(nil);
	end);
	
	return DDAS;
end

function DDAS_API.SetTitle(DDAS, title)
	DDAS.ABILITY_HKM_TEXT:SetText(title);
	local textDims = DDAS.ABILITY_HKM_TEXT:GetTextDims();
	if (textDims) then
		local PAD = 3;
		local GEAR_DIMS = 15;
		DDAS.ABILITY_HKM_FOCUS:SetDims("center-y:50%; height:15; right:50%+"..tostring(textDims.width/2).."; left:50%-"..tostring(textDims.width/2 + PAD + GEAR_DIMS));
		DDAS.ABILITY_HKM_REPAIR:SetDims("center-y:50%+8; width:"..tostring(GEAR_DIMS).."; height:"..tostring(GEAR_DIMS).."; center-x:50%");
	end
end

function DDAS_API.SetSlotNum(DDAS, slotNum)
	DDAS.SLOT_NUMBER_TEXT:SetText(tostring(slotNum));
end

function DDAS_API.SetHKM(DDAS, isHKM)
	if (isHKM) then
		DDAS.HKM:Show(true);
	else
		DDAS.HKM:Show(false);
	end
end

function DDAS_API.UpdateSlot(DDAS, itemInfo)
	if (itemInfo and itemInfo.abilityId) then
		DDAS.abilityId = itemInfo.abilityId
		DDAS.itemTypeId = itemInfo.itemTypeId;
		DDAS.itemId = itemInfo.itemId;
		DDAS.type = "ability_module";
		
		DDAS.ITEM_CARD:Show();
		DDAS.ITEM_CARD:LoadItem(itemInfo);
		DDAS.itemInfo = itemInfo;
		
		DDAS:SetFull();
		
		DDAS:UpdateGemSlots(itemInfo);
		
		if DDAS.itemId then
			DDAS.ITEM_CARD:SetParam("alpha", 1)
		else --deal with default equipment
			DDAS.ITEM_CARD:SetParam("alpha", 0.5)
		end
	else
		-- show empty, or with requirement if slot is locked
		DDAS.abilityId = nil
		DDAS.itemTypeId = nil;
		DDAS.itemId = nil;
		
		DDAS.ITEM_CARD:Hide();
		DDAS:SetNumSlots(0);
		
		local slotLockLevel = Game.RequiredLevelForSlot(DDAS.slotId);
		if (slotLockLevel > d_playerFrameLevel) then
			DDAS:SetLockLevel(slotLockLevel);
		else
			DDAS:SetUnlocked();
		end
	end
		
	DDAS:UpdateDurability();
end

function DDAS_API.UpdateDurability(DDAS)
	if (DDAS.itemId) then
		local itemInfo = Player.GetItemInfo(DDAS.itemId);
		
		if (itemInfo and itemInfo.durability) then
			local durabilityRatio = itemInfo.durability.current / LIB_ITEMS.C_MaxDurability;

			if (durabilityRatio <= LIB_ITEMS.C_DurabilityConditionPoor) then
				DDAS.ABILITY_HKM_TEXT:SetTextColor(BROKEN_ITEM);
				DDAS.ABILITY_HKM_REPAIR:SetParam("tint", BROKEN_ITEM);
				DDAS.OUTLINE:SetParam("tint", BROKEN_ITEM)
				DDAS.needsRepair = true;
			elseif (durabilityRatio <= LIB_ITEMS.C_DurabilityConditionGood) then
				DDAS.ABILITY_HKM_TEXT:SetTextColor(REPAIR_WARNING);
				DDAS.ABILITY_HKM_REPAIR:SetParam("tint", REPAIR_WARNING);
				DDAS.OUTLINE:SetParam("tint", REPAIR_WARNING)
				DDAS.needsRepair = true;
			else
				DDAS.ABILITY_HKM_TEXT:SetTextColor(PERFECTLY_GOOD_ITEM);
				DDAS.OUTLINE:SetParam("tint", "#56798b")
				DDAS.needsRepair = false;
			end
		end
	else
		DDAS.ABILITY_HKM_TEXT:SetTextColor(PERFECTLY_GOOD_ITEM);
		DDAS.needsRepair = false;
	end
	
	DDAS.ABILITY_HKM_FOCUS:Show(DDAS.needsRepair);
	DDAS.ABILITY_HKM_REPAIR:Show(DDAS.needsRepair);
end

-------
-- DDES
-------


function ConstructDragDropEquipmentSlot(PARENT, slotId)
	local DDES = {GROUP=Component.CreateWidget("DragDropEquipmentSlot", PARENT)};
	DDES.slotId = slotId;
	DDES.needsRepair = false;
	DDES.GROUP:SetDims("width:80; height:80; left:0; top:0");
	
	DDES.SLOT_NAME_TEXT = DDES.GROUP:GetChild("SlotNameGroup"):GetChild("SlotNameText");
	DDES.SLOT_NAME_FOCUS = DDES.GROUP:GetChild("SlotNameGroup"):GetChild("Focus");
	DDES.SLOT_NAME_REPAIR = DDES.GROUP:GetChild("SlotNameGroup"):GetChild("RepairMe");

	DDES.FOCUS = DDES.GROUP:GetChild("Focus");
	
	-- focus children
	DDES.ITEM_CARD = ItemCard.Create(DDES.FOCUS:GetChild("CardGroup"));
	DDES.HKM = DDES.FOCUS:GetChild("HKM");
	DDES.LEFT_ARROW = DDES.FOCUS:GetChild("ItemArrowLeft");
	DDES.LEFT_ARROW:InvertHorizontal();
	DDES.RIGHT_ARROW = DDES.FOCUS:GetChild("ItemArrowRight");
	DDES.DROP_TEXT = DDES.FOCUS:GetChild("DropToEquip");
	DDES.LOCK_ICON = DDES.FOCUS:GetChild("Lock");
	DDES.LOCK_TEXT = DDES.FOCUS:GetChild("LevelReq");
	DDES.LOW_LEVEL = DDES.FOCUS:GetChild("LowLevel");
	DDES.LEFT_BRACKET = DDES.FOCUS:GetChild("LeftBracket")
	DDES.RIGHT_BRACKET = DDES.FOCUS:GetChild("RightBracket")
	DDES.SLOT_BORDER = DDES.FOCUS:GetChild("SlotBorder")
	
	-- many other parts of the HOLDER ...
	
	-- children of GEM_SLOTS
	DDES.GEM_SLOTS = DDES.GROUP:GetChild("GemSlots");
	DDES.SLOT1 = DDES.GEM_SLOTS:GetChild("Slot1");
	DDES.SLOT2 = DDES.GEM_SLOTS:GetChild("Slot2");
	DDES.SLOT3 = DDES.GEM_SLOTS:GetChild("Slot3");
	
	DDES.SLOT1_1 = DDES.GEM_SLOTS:GetChild("Slot1_1");
	DDES.SLOT2_1 = DDES.GEM_SLOTS:GetChild("Slot2_1");
	DDES.SLOT2_2 = DDES.GEM_SLOTS:GetChild("Slot2_2");
	DDES.SLOT3_1 = DDES.GEM_SLOTS:GetChild("Slot3_1");
	DDES.SLOT3_2 = DDES.GEM_SLOTS:GetChild("Slot3_2");
	DDES.SLOT3_3 = DDES.GEM_SLOTS:GetChild("Slot3_3");
	
	-- lib_Attract support
	DDES.AHB = DDES.GROUP:GetChild("attractHookBack");
	DDES.AHF = DDES.GROUP:GetChild("attractHookFront");
	
	for k,v in pairs(DDES_API) do
		DDES[k] = v;
	end
	
	for k,v in pairs(DDAS_OR_DDES_API) do
		DDES[k] = v;
	end
	
	DDES.ITEM_CARD:AddHandler("OnRightMouse", function()
		DDES:OnRightClick();
	end);
	
	DDES.ITEM_CARD:AddHandler("OnMouseDown", function()
		if DDES.DROP_TARGET:IsVisible() then
			DDES:BeginDrag();
		end
	end);

	DDES.ITEM_CARD:AddHandler("OnMouseUp", function()
		if DDES.DROP_TARGET:IsVisible() then
			DDES:MouseUp();
		end
	end);
	
	DDES.ITEM_CARD:AddHandler("OnDragDrop", function()
		DDES:OnDrop(DDES.ITEM_CARD);
	end);
	
	DDES.ITEM_CARD.DROP_TARGET:SetCursor("sys_hand")

	DDES.ITEM_CARD:SetDragDropAcceptTypes("item_sdb_id");
	
	-- secondary drag-drop handling for when item cards aren't shown
	DDES.DROP_TARGET = DDES.FOCUS:GetChild("DropTarget");
	DDES.DROP_TARGET:SetAcceptTypes("item_sdb_id");
	DDES.DROP_TARGET:BindEvent("OnDragDrop", function()
		DDES:OnDrop(DDES.DROP_TARGET);
	end);
	
	DDES.SLOT_NAME_FOCUS:BindEvent("OnMouseEnter", function()
		DDES:ShowDurabilityTip();
	end);
		
	DDES.SLOT_NAME_FOCUS:BindEvent("OnMouseLeave", function()
		Tooltip.Show(nil);
	end);
	
	return DDES;
end

function DDES_API.SetSlotName(DDES, slotName)
	DDES.SLOT_NAME_TEXT:SetText(slotName)

	local textDims = DDES.SLOT_NAME_TEXT:GetTextDims();
	if (textDims) then
		local PAD = -3;
		local GEAR_DIMS = 15;
		DDES.SLOT_NAME_FOCUS:SetDims("center-y:50%; height:15; right:"..tostring(textDims.width).."; left:0");
		DDES.SLOT_NAME_REPAIR:SetDims("center-y:50%; width:"..tostring(GEAR_DIMS).."; height:"..tostring(GEAR_DIMS).."; right:"..PAD);
	end
end

function DDES_API.LeftArrowOn(DDES)
	DDES.LEFT_ARROW:Show();
	DDES.RIGHT_ARROW:Hide();
end

function DDES_API.RightArrowOn(DDES)
	DDES.LEFT_ARROW:Hide();
	DDES.RIGHT_ARROW:Show();
end

function DDES_API.NoArrows(DDES)
	DDES.LEFT_ARROW:Hide();
	DDES.RIGHT_ARROW:Hide();
end

function DDES_API.LeftBracketOn(DDES)
	DDES.RIGHT_BRACKET:SetParam("hue", 0)
	DDES.LEFT_BRACKET:Show()
	DDES.RIGHT_BRACKET:Hide()
end

function DDES_API.RightBracketOn(DDES)
	DDES.LEFT_BRACKET:Hide()
	DDES.RIGHT_BRACKET:Show()
end

function DDES_API.NoBrackets(DDES)
	DDES.LEFT_BRACKET:Hide()
	DDES.RIGHT_BRACKET:Hide()
end

function DDES_API.SetBracketHue(DDES, hue)
	DDES.LEFT_BRACKET:SetParam("hue", hue)
	DDES.RIGHT_BRACKET:SetParam("hue", hue)
end

function DDES_API.UpdateSlot(DDES, itemInfo)

	if (itemInfo) then
		DDES.itemTypeId = itemInfo.itemTypeId;
		DDES.itemId = itemInfo.itemId;
		
		DDES.ITEM_CARD:Show();
		DDES.ITEM_CARD:LoadItem(itemInfo);
		DDES.type = itemInfo.type;

		DDES:SetFull();
		
		DDES:UpdateGemSlots(itemInfo);

		if DDES.itemId or Game.IsItemOfType(DDES.itemTypeId, SubTypeIds.Vehicles) or Game.IsItemOfType(DDES.itemTypeId, SubTypeIds.Gliders) then
			DDES.ITEM_CARD:HideBackPlate(false)
			DDES.ITEM_CARD:SetParam("alpha", 1)
		else --deal with default equipment
			DDES.ITEM_CARD:HideBackPlate(true)
			DDES.ITEM_CARD:SetParam("alpha", 0.5)
		end
	else
		-- show empty, or with requirement if slot is locked
		DDES.itemTypeId = nil;
		DDES.itemId = nil;
		
		DDES.ITEM_CARD:Hide();
		DDES:SetNumSlots(0);
		
		local slotLockLevel = Game.RequiredLevelForSlot(DDES.slotId);
		if (slotLockLevel and slotLockLevel > d_playerFrameLevel) then
			DDES:SetLockLevel(slotLockLevel);
		else
			DDES:SetUnlocked();
		end
	end
	
	DDES:UpdateDurability();
end

function DDES_API.UpdateDurability(DDES)
	if (DDES.itemId) then
		local itemInfo = Player.GetItemInfo(DDES.itemId);
		
		if (itemInfo and itemInfo.durability) then
			local durabilityRatio = itemInfo.durability.current / LIB_ITEMS.C_MaxDurability;

			if (durabilityRatio <= LIB_ITEMS.C_DurabilityConditionPoor) then
				DDES.SLOT_NAME_TEXT:SetTextColor(BROKEN_ITEM);
				DDES.SLOT_NAME_REPAIR:SetParam("tint", BROKEN_ITEM);
				DDES.SLOT_BORDER:SetParam("tint", BROKEN_ITEM)
				DDES.needsRepair = true;
			elseif (durabilityRatio <= LIB_ITEMS.C_DurabilityConditionGood) then
				DDES.SLOT_NAME_TEXT:SetTextColor(REPAIR_WARNING);
				DDES.SLOT_NAME_REPAIR:SetParam("tint", REPAIR_WARNING);
				DDES.SLOT_BORDER:SetParam("tint", REPAIR_WARNING)
				DDES.needsRepair = true;
			else
				DDES.SLOT_NAME_TEXT:SetTextColor(PERFECTLY_GOOD_ITEM);
				DDES.SLOT_BORDER:SetParam("tint", "#56798b")
				DDES.needsRepair = false;
			end
		end
	else
		DDES.SLOT_NAME_TEXT:SetTextColor(PERFECTLY_GOOD_ITEM);
		DDES.needsRepair = false;
	end

	if DDES.needsRepair == true then
		g_lowDurability = true
	end
	
	DDES.SLOT_NAME_FOCUS:Show(DDES.needsRepair);
	DDES.SLOT_NAME_REPAIR:Show(DDES.needsRepair);
end

function EndRepairTutorial()
	g_IsRepairTutorial = false
	REPAIR_BUTTON:EndPulse()
	Component.GenerateEvent("ON_UI_ENCOUNTER_RESPONSE", {Event="REPAIR_TUTORIAL"})
	Component.GenerateEvent("UNLOCK_GARAGE")
	Callback2.FireAndForget(function() Component.GenerateEvent("MY_CHARACTER_TOGGLE", {forced = true}) end, nil, 0.5)
end

---------------------------------------------------------
--- Stats Sliders/Scrolling

function Slider_OnScroll()
	local diff = math.max(0, STATS_LIST:GetLength() - STATS_FOCUS:GetBounds().height)
	g_ScrollAmount = STATS_SCROLLER:GetPercent() * diff
	STATS_LIST:MoveTo("height:_; top:"..-g_ScrollAmount, .15, "linear")
end

function OnStatsScroll(args)
	if args and args.amount then
		local pct = (g_ScrollAmount + (args.amount * c_PixelsPerScroll*2)) / (STATS_LIST:GetLength() - STATS_FOCUS:GetBounds().height)
		STATS_SCROLLER:ParamTo("percent", pct, .05, "linear")
	end
end

function UpdateScrollBarSettings()
	local list_length = STATS_LIST:GetLength()
	local panel_height = STATS_FOCUS:GetBounds().height

	if list_length > STATS_PANEL_HEIGHT then
		local diff = list_length - panel_height
		local steps = diff / c_PixelsPerScroll + 1
		STATS_SCROLLER:SetScrollSteps(steps)
		STATS_SCROLLER:SetJumpSteps(steps)
		STATS_SCROLLER:SetParam("thumbsize", math.max(0.05, panel_height/list_length))
		STATS_SCROLLER:ParamTo("alpha", 1, 0.1)
	else
		STATS_SCROLLER:ParamTo("alpha", 0, 0.1)
	end
end

-------------------------------------------
function GetEquipSlotForItem(itemInfo)
	local checkSame -- (number) checking if the sldnhfksdhlfj
	local getEmptySlotId -- (number)

	local equipSlotId = nil

	if Game.IsItemOfType(itemInfo.item_sdb_id, SubTypeIds.PrimaryWeapon) then
		equipSlotId = 1
	elseif Game.IsItemOfType(itemInfo.item_sdb_id, SubTypeIds.SecondaryWeapon) then
		equipSlotId = 2
	elseif Game.IsItemOfType(itemInfo.item_sdb_id, SubTypeIds.AuxiliaryWeapons) then
		equipSlotId = 122
	elseif Game.IsItemOfType(itemInfo.item_sdb_id, SubTypeIds.Abilities) then
		local loadoutInfo = g_CurrentLoadout or Player.GetCurrentLoadout(g_CurLoadoutType-1)

		if Game.CanItemGoInSlot(itemInfo.item_sdb_id, 6, g_CurLoadoutType-1) then
			equipSlotId = 6
		else
			checkSame = function(num)
							local info = PRIVATE.GetItemInfoForSlotFromLoadout(loadoutInfo, num) 
							return info and info.moduleType == itemInfo.moduleType and num
						end

			getEmptySlotId = function(num)
								return not PRIVATE.GetItemInfoForSlotFromLoadout(loadoutInfo, num) and num
							end

			equipSlotId = checkSame(7) or checkSame(8) or checkSame(9)

			equipSlotId = equipSlotId or getEmptySlotId(7) or getEmptySlotId(8) or getEmptySlotId(9) or 7

		end
	elseif Game.IsItemOfType(itemInfo.item_sdb_id, SubTypeIds.BattleframeCores) then
		for slotId,v in pairs(SLOT_TYPE_INFO) do
			if Game.CanItemGoInSlot(itemInfo.item_sdb_id, slotId, g_CurLoadoutType-1) then
				equipSlotId = slotId
			end
		end

		local loadoutInfo = g_CurrentLoadout or Player.GetCurrentLoadout(g_CurLoadoutType-1)

		if equipSlotId and (equipSlotId == 130 or equipSlotId == 137) then
			if not PRIVATE.GetItemInfoForSlotFromLoadout(loadoutInfo, 130) then
				equipSlotId = 130
			elseif not PRIVATE.GetItemInfoForSlotFromLoadout(loadoutInfo, 137) then
				equipSlotId = 137
			else
				equipSlotId = 130
			end
		end
	elseif Game.IsItemOfType(itemInfo.item_sdb_id, SubTypeIds.Vehicles) then
		equipSlotId = 157
	elseif Game.IsItemOfType(itemInfo.item_sdb_id, SubTypeIds.Gliders) then
		equipSlotId = 158
	end

	return equipSlotId
end

function EquipItemFromInventory(itemInfo)
	local equipSlotId = GetEquipSlotForItem(itemInfo)
	if equipSlotId then
		local loadoutInfo = g_CurrentLoadout or Player.GetCurrentLoadout(g_CurLoadoutType-1)
		Player.RequestSlotGear(loadoutInfo.id, itemInfo.item_sdb_id, itemInfo.itemId, equipSlotId, g_CurLoadoutType-1)
		PRIVATE.ProgressEquipTutorial(equipSlotId)
	end
end

function Liaison_Initalize()
	local funcTable = {
		EquipFromInventory = EquipItemFromInventory,
	}

	Liaison.BindCallTable(funcTable)
end

