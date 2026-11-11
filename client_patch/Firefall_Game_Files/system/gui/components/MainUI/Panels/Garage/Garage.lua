
--
-- Garage
--   by: James Harless
--

require "math"
require "table"
require "unicode"
require "lib/lib_math"
require "lib/lib_Slash"
require "lib/lib_Liaison"
require "lib/lib_PanelManager"
require "lib/lib_ScriptedTutorial"
require "lib/lib_PlayerContextualMenu"
require "lib/lib_Debug"
require "lib/lib_Attract"






Debug.EnableLogging(false)


-- ------------------------------------------
-- CONSTANTS
-- ------------------------------------------
-- Frames / Widgets
local MAIN = Component.GetFrame("main")

local PANES = Component.GetWidget("panes")
local LEFT_WINDOW = Component.GetWidget("left")
local RIGHT_WINDOW = Component.GetWidget("right")
local FULL_WINDOW = Component.GetWidget("full_pane")

local w_WINDOWFOSTER = {
	LEFT_WINDOW:GetChild("container"),
	RIGHT_WINDOW:GetChild("container"),
	FULL_WINDOW:GetChild("container"),
}

local MODE_OFF = 0
local MODE_SINGLE = 1
local MODE_TWIN = 2
local MODE_FULL = 3

local WINDOW_LEFT = 1
local WINDOW_RIGHT = 2
local WINDOW_FULL = 3

local c_FADE_DUR	= 0.2
local c_PANEL_DUR	= 0

local c_WIDTH_WIDE = 1000
local c_WIDTH_LEFT = 405
local c_WIDTH_RIGHT = c_WIDTH_WIDE - c_WIDTH_LEFT

local c_DIMS_STRING = "right:_; top:_; height:_; width:%s"

local c_DEFAULT_PRIORITY = 10

local c_WINDOW_MODE_LOOKUP = {
	single = MODE_SINGLE,
	twin = MODE_TWIN,
	full = MODE_FULL,
}

local c_WINDOW_STRING_LOOKUP = {
	left = WINDOW_LEFT,
	right = WINDOW_RIGHT,
	full = WINDOW_FULL,
}

local cb_activeClose = nil

-- ------------------------------------------
-- VARIABLES
-- ------------------------------------------

local g_Open = false
local g_Mode = MODE_OFF
local d_interaction_guid
local g_WindowWidth = c_WIDTH_WIDE
local g_ShowLeftPanel = true
local g_RightPanelFull = false
local g_ActivePanel = {
	[WINDOW_LEFT] = nil,
	[WINDOW_RIGHT] = nil,
	[WINDOW_FULL] = nil,
}
local g_ActivePage = {
	[WINDOW_LEFT] = nil,
	[WINDOW_RIGHT] = nil,
	[WINDOW_FULL] = nil,
}
local g_ActiveFoster = {
	[WINDOW_LEFT] = nil,
	[WINDOW_RIGHT] = nil,
	[WINDOW_FULL] = nil,
}

local g_RegisteredPanels = {}

local g_TerminalId
local g_NPEGliderTrainingId
local g_PlayerName
local g_Locked = false
local g_subTutorial = false
local g_IsNonGarageTutorial = false
local g_tutorialEncounterID
-- ------------------------------------------
-- EVENTS
-- ------------------------------------------
function OnComponentLoad()





















	
	local bounds = w_WINDOWFOSTER[1]:GetBounds()
	w_WINDOWFOSTER[1]:SetDims("left:_; width:"..bounds.width)
	
	Liaison_Initalize()
	
	PanelManager.RegisterFrame(MAIN, ToggleWindow, {show=false})

	--Temporarily removing inpect element when right clicking on players until this feature is fully implemented
	--PlayerMenu.BindOnShow(OnInspectPlayer)
	OnNameChanged()
end	

function OnNameChanged()
	g_PlayerName = Player.GetInfo()
end

function OnInspectPlayer(name)
	if g_PlayerName and not namecompare(g_PlayerName, name) then
		PlayerMenu:AddButton({label_key="INSPECT", id="inspect_gear"}, function()
			OnOpenInspector({
				show = true,
				inspect = true,
				recipient = name,
			})
		end)
	end
end

function OnOpenInspector(args)
	if (args.show == true) then
		Player.RequestPlayerGearInfo(args.recipient);
	end
end

function OnPlayerLoadoutRecieved(args)
	ToggleWindow({show=true})
	Panel_Request("RemoteLoadout", nil, 0)
	Component.GenerateEvent("MY_INSPECT_PLAYER", args);
end

function OnPlayerReady()
end

function OnResolutionChanged()
end

function OnTerminalAuthorized(args)
	if args.terminal_type == "GARAGE" then
		-- Open directly to loadout with garage guid
		-- PIN: prod-1962 hands terminal_obj_guid over as an entity id (userdata); tonumber() of it is nil, which left
		-- the loadout without terminal authority ("Garage Required" on Repair at a real garage). Keep its string form.
		g_TerminalId = tonumber(args.terminal_obj_guid) or (args.terminal_obj_guid ~= nil and tostring(args.terminal_obj_guid)) or nil
		ToggleWindow()
		Panel_Request("Loadout", nil, 0)
		log("Garage open requested by Terminal: "..tostring(g_TerminalId))
	elseif args.terminal_type == "NONE" and g_Open then
		g_TerminalId = nil
		if g_subTutorial == true then
			OnSubTutorialEnd()
			Unlock()
			Component.GenerateEvent("CANCEL_TUTORIAL")
		else 
			ToggleWindow({show=false})
		end
		
		log("Garage closure requested.")
	end
end

function OnGarageToggle(args)
	if (not g_TerminalId and not g_IsNonGarageTutorial) or args.forced then
		ToggleWindow(args)
		Panel_Request("Loadout", args, 0)
	end
end

function OnOpen()
	g_Open = true
	PanelManager.OnShow(MAIN)
	Component.SetInputMode("cursor")
	System.PlaySound("Play_UI_Beep_06")
end

function OnClose()
	g_Open = false
	g_TerminalId = nil
	PanelManager.OnHide(MAIN)
	Component.SetInputMode(nil)
	System.PlaySound("Play_UI_Beep_08")
	
	Panel_ActiveClose()

	local name, faction, race, sex, player_guid = Player.GetInfo();
	Game.SendUIMessageToEncounter(g_NPEGliderTrainingId, "garage_closed", tostring({player_guid = player_guid}));
	MAIN:PulseXBtn(false)
end

function OnEscape()
	ToggleWindow({show=false})
end

-- handles NavWheel open requests, see MainUI\HUD\NavWheel\NavWheel.lua, CreateDevNodes()
function OnMessage(args)
	if (args.type == "activate") then
		ToggleWindow()
		local requestedPanel = args.data;
		Panel_Request(requestedPanel, nil, 0)
	end
end

function OnUIEncounterMessage(args)
	if (args.messageName == "NPE_GLIDER_TRAINING") then
		g_NPEGliderTrainingId = args.encounterID
	end
end

function OnArrowRequest(args)
	Attract.ShowArrows(PANES, {x = args.startPosX, y = args.startPosY}, {x = args.endPosX, y = args.endPosY}, 1, args.delay or 1.6)
end

function OnEndArrowRequest(args)
	Attract.HideArrows()
end 

function OnSubTutorialStart(args)
	g_subTutorial = true
	g_tutorialEncounterID = args.encounterID
end

function OnSubTutorialEnd()
	g_subTutorial = false
end

function OnRemoteTutorial()
	g_IsNonGarageTutorial = true
end

function OnRemoteTutorialEnd()
	g_IsNonGarageTutorial = false
end

-- ------------------------------------------
-- FUNCTIONS
-- ------------------------------------------
-- Panels
function Panel_Register(data)
	local label
	if data.label_key then
		label = Component.LookupText(data.label_key)
	else
		label = data.label
	end
	local priority = data.priority or c_DEFAULT_PRIORITY
	
	local panelInfo = {
		label=label,
		foster=data.foster,
		path=data.path,
		position=data.position,
		component=data.component,
		mode = data.mode,
		dur = data.dur or data.duration,
	}
	g_RegisteredPanels[data.component] = panelInfo
end

-- Pages
function Page_RequestFocus()


end

function Page_ReleaseFocus()

end

function Panel_Request(panelid, args, dur)
	assert(panelid, "Must request a panel by name.")
	panelid = unicode.lower(panelid) --Component.GetInfo gives the component in lowercase
	local panel = g_RegisteredPanels[panelid]
	assert(panel, "Invalid Panel Name ("..panelid..")")
	local panelPos = panel.position
	local oldPanel = g_ActivePanel[panelPos]

	if oldPanel ~= panelid or (oldPanel == "moduleslotting" and panelid == "moduleslotting") then
		if args and args.remoteForcedOpen then
			--Happens when a panel request is sent outside of the garage.
			if not MAIN:IsVisible() then
				ToggleWindow()
				Liaison.RemoteCall("Garage", "ShowPanel", "InventoryContainer")
			end
		end


		if g_ActiveFoster[panelPos] then
			Component.FosterWidget(g_ActiveFoster[panelPos], nil)
		end

		if oldPanel then
			local oldPanelInfo = g_RegisteredPanels[oldPanel]
			Liaison.RemoteCall(oldPanelInfo.component, "close")

		end
		g_ActivePanel[panelPos] = panelid
		g_ActiveFoster[panelPos] = panel.foster
		Component.FosterWidget(g_ActiveFoster[panelPos], w_WINDOWFOSTER[panelPos], "full")
		
		if not args then
			args = { }
		end
		args.terminal_id = g_TerminalId
		callback(function() Liaison.RemoteCall(panel.component, "open", args) end, nil, 0.001) --to ensure the old panel closes before the new one opens
		
		if panel.mode then
			local newMode = c_WINDOW_MODE_LOOKUP[unicode.lower(panel.mode)]
			ChangeMode(newMode, dur or panel.dur)
		end
		if panelPos ~= WINDOW_LEFT then
			MAIN:SetTitle(panel.label or " ")
		end
	end
	
	--[[
	if g_ActivePage[panelIndex] ~= args.id then
		g_ActivePage[panelIndex] = args.id
		Component.PostMessage(panel.message, "page", tostring({panel=args.panel, id=args.id}))
	end
	--]]
end

function Panel_ActiveClose()
	if (cb_activeClose) then
		cancel_callback(cb_activeClose);
	end
	
	cb_activeClose = callback(function()
		for position,panelId in pairs(g_ActivePanel) do
			local panel = g_RegisteredPanels[panelId]
			Liaison.RemoteCall(panel.component, "close")
			g_ActivePanel[position] = nil
		end
	end, nil, c_FADE_DUR)
	ChangeMode(MODE_OFF)
end

function ToggleWindow(args)
	if ScriptedTutorial.HasFlag("disable") or g_Locked == true then
		return
	end
	
	local show = false
	if (args and args.show ~= nil) then
		show = args.show
	else
		show = not MAIN:IsVisible()
	end

	if (not show and g_subTutorial ~= true) then
		Component.PostMessage("InventoryContainer:MAIN", "close_salvage");
		MAIN:ParamTo("alpha", 0, c_FADE_DUR)
		MAIN:Show(false, c_FADE_DUR)
	else
		if (cb_activeClose) then
			cancel_callback(cb_activeClose);
		end
		
		MAIN:Show(true);
		MAIN:SetParam("alpha", 0)
		MAIN:ParamTo("alpha", 1, c_FADE_DUR)
	end
end

function ChangeMode(newMode, dur)
	local oldMode = g_Mode
	local dur = dur or c_FADE_DUR
	
	if oldMode ~= newMode then
		g_Mode = newMode
		if oldMode == MODE_OFF then
			d_interaction_guid = math.random(100000000);
			HTTP.IssueRequest(System.GetOperatorSetting("clientapi_host").."/api/v3/ui_actions", "POST", {{screen="garage", action="open", screen_reference_id=d_interaction_guid}});
		elseif oldMode == MODE_SINGLE then
		elseif oldMode == MODE_TWIN then
		elseif oldMode == MODE_FULL then
		end

		if newMode == MODE_OFF then
			if g_tutorialEncounterID ~= nil then
				--let the tutorial know that the garage is closing
				Game.SendUIMessageToEncounter(g_tutorialEncounterID, "PanelClosing", "")
				g_tutorialEncounterID = nil
			end
			HTTP.IssueRequest(System.GetOperatorSetting("clientapi_host").."/api/v3/ui_actions", "POST", {{screen="garage", action="close", screen_reference_id=d_interaction_guid}});
		elseif newMode == MODE_SINGLE then
			PanelTransition(MODE_SINGLE, dur)
		elseif newMode == MODE_TWIN then
			PanelTransition(MODE_TWIN, dur)
		elseif newMode == MODE_FULL then
			PanelTransition(MODE_FULL, dur)
		end
	end
end

function PanelTransition(style, dur)
	local windowWidth = g_WindowWidth
	local showLeftPanel = g_ShowLeftPanel
	local rightFull = g_RightPanelFull

	if style == MODE_SINGLE then
		-- Single Panel, min width, Left Hidden
		windowWidth = c_WIDTH_RIGHT
		showLeftPanel = false
		rightFull = true
	elseif style == MODE_TWIN then
		-- Show Both Panels at max width
		windowWidth = c_WIDTH_WIDE
		showLeftPanel = true
		rightFull = false
	elseif style == MODE_FULL then
		-- One large super panel at max width
		windowWidth = c_WIDTH_WIDE
		showLeftPanel = false
		rightFull = true
	end
	
	
	if windowWidth ~= g_WindowWidth then
		g_WindowWidth = windowWidth
		local dims = unicode.format(c_DIMS_STRING, g_WindowWidth)
		MAIN:MoveTo(dims, dur, "smooth")
	end
	
	if showLeftPanel ~= g_ShowLeftPanel then
		g_ShowLeftPanel = showLeftPanel
		
		local alpha = 0
		local dims
		if showLeftPanel then
			alpha = 1
			dims = "left:0; top:0; bottom:100%; width:"..tostring(c_WIDTH_LEFT)
		else
			dims = "left:0; top:0; bottom:100%; width:0"
		end
		LEFT_WINDOW:MoveTo(dims, dur)
		LEFT_WINDOW:ParamTo("alpha", alpha, dur, "smooth")
	end
	
	if rightFull ~= g_RightPanelFull then
		g_RightPanelFull = rightFull
		local dims
		if rightFull then
			dims = "left:0; top:0; bottom:100%; right:100%"
		else
			dims = "left:"..tostring(c_WIDTH_LEFT).."; top:0; bottom:100%; right:100%"
		end
		RIGHT_WINDOW:MoveTo(dims, dur, "smooth")
	end
end

function Lock()
	g_Locked = true
	MAIN:EnableClose(false)
	MAIN:SetTutorialFreeze(true)
end

function Unlock()
	MAIN:PulseXBtn(g_Locked)
	g_Locked = false
	MAIN:EnableClose(true)
	MAIN:SetTutorialFreeze(false)
end

-- Liaison
function Liaison_Initalize()
	local funcTable = {
		SetTitle = function(text)
			MAIN:SetTitle(text)
		end,
		SetMode = function(mode)
			local newMode = c_WINDOW_MODE_LOOKUP[unicode.lower(mode)]
			if newMode then
				ChangeMode(newMode)
			else
				warn("Mode: "..mode.." is invalid!")
			end
		end,
		ShowPanel = function(id, args)
			Debug.Log("Requested PanelId:", id)
			Panel_Request(id, args)
		end,
		RegisterPanel = function(args)
			Debug.Log(args)
			local data = jsontotable(args)
			Panel_Register(data)
		end,
	}

	Liaison.BindCallTable(funcTable)
end
