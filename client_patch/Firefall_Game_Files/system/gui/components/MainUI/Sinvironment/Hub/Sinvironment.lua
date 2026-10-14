
--
-- Sinvironment - the hub of operations for the digital environment
--   by: John Su
--

require "unicode";
require "math";
require "lib/lib_PanelManager"
require "lib/lib_HudManager"

-- CONSTANTS
local FRAME			= Component.GetFrame("main");
local WARNING		= Component.GetWidget("warning");

local LOADOUT_PVP = 2
local LOADOUT_PVE = 1

local c_CAIS_msg_delay = 5 --controls frequency of CAIS messages if player is repeatedly attempting to open this screen while prevented by CAIS

-- PAGES
local PAGES = {
	["main"]		= {zone=nil},
	["treasury"]	= {zone=nil},
	["newyou"]		= {zone="default", component="newyou",
						disconnect_warning=
							Component.LookupText("MISSION_COMMENCING").."\n"..
							Component.LookupText("AUTOCLOSE_NEWYOU_WARNING")},
	["crafting"]				= {zone="default", component="MPU",	-- PIN: was zone=nil (black
									-- void, no environment); "default" is the same backdrop
									-- "newyou" and "paintshop" load below.
									disconnect_warning=
										Component.LookupText("MISSION_COMMENCING").."\n"..
										Component.LookupText("AUTOCLOSE_CRAFTING_WARNING")},
	["paintshop"]	= {zone="default", component="battleframegarage"},






}

local TERMINALS = {
	["NEWYOU"]		= "newyou",
	["WORKBENCH"]	= "crafting",
	["PHOTOBOOTH"]	= "photobooth",
}

-- VARIABLES

local g_active = false;
local g_page = nil;
local g_playerReady = false;
local g_last_CAIS_msg

-- EVENTS
function OnComponentLoad()
	PanelManager.RegisterFrame(FRAME, OpenPage, nil)
	CloseSinvironment();
end

function OnPlayerReady()
	g_playerReady = true;
end

function OnToggled(args)
	g_active = Sinvironment.IsActive();
	if (g_active) then
		FRAME:Show(true);
		HudManager.HideRequest("sinvironment", true)
		-- shut down mainframe UI when entering
		Component.PostMessage("Mainframe:Main", "default", "close");
		Component.SetInputMode("cursor");
	else
		OpenPage(nil, nil);
		FRAME:Show(false);
		HudManager.HideRequest("sinvironment", false)
		Component.SetInputMode(nil);
	end
end

function OnMessage(args)
	local page_name = args.data;

	if (args.type == "activate") then
		TogglePage(page_name, nil);
	elseif (args.type == "activatePvE") then
		TogglePage(page_name, LOADOUT_PVE);
	elseif (args.type == "activatePvP") then
		TogglePage(page_name, LOADOUT_PVP);
	end
end

function OnMatchQueueUpdate(args)
	local foundMatch = Game.GetFoundMatch();
	if (foundMatch and foundMatch.state == "Launching" and g_page and g_page.disconnect_warning) then
		local timeout = 15;
		WARNING:SetText(g_page.disconnect_warning);
		WARNING:Show(true);
		WARNING:SetParam("alpha", 0);
		for i=1,math.ceil(timeout/2) do
			WARNING:QueueParam("alpha", 1, .8);
			WARNING:QueueParam("alpha", 0, 1, .2);
		end
		WARNING:Show(false, timeout);
	end
end

function OnExitZone(args)
	OpenPage(nil, nil);
end

function OnWheelSubmit(args)
end

function OnWheelScroll(args)
end

function OnWheelExit(args)
	OpenPage(nil, nil);
end

function OnCAISChange(args)
	local state, remaining_secs = Player.GetCAISStatus()
	if state == "FATIGUED" or state == "UNHEALTHY" then
		--CAIS is shutting down crafting
		CloseSinvironment()
	end
end

-- FUNCTIONS

function TogglePage(page_name, world_type)
	if (g_active and page_name and PAGES[page_name] == g_page) then
		-- toggle off
		OpenPage(nil, world_type);
	else
		-- HACK: ignore toggles triggered by status effects being applied on log in
		if (not g_playerReady) then
			warn("Player not ready; ignoring request to load '"..tostring(page_name).."'");
			return;
		end
		Component.GenerateEvent("MY_WORLD_MAP_TOGGLE_REQUEST", {hide=true});
		OpenPage(page_name, world_type);
	end
end

function OpenPage(page_name, world_type)
	local state, remaining_secs = Player.GetCAISStatus()
	local c_var_world_type = LOADOUT_PVE

	if world_type ~= nil then
		c_var_world_type = world_type - 1
	end

	if page_name == "crafting" and (state == "UNHEALTHY" or state == "FATIGUED") then
		--CAIS system is preventing this from opening
		local cur_time = System.GetLocalUnixTime()
		if g_last_CAIS_msg == nil or (cur_time - g_last_CAIS_msg) > c_CAIS_msg_delay then
			--inform the player via announcer
			Component.GenerateEvent("MY_NOTIFY", {text=Component.LookupText("CAIS_CRAFTING_RESTRICTION"), dur=4, level=2, color="hostile"});
			g_last_CAIS_msg = cur_time
		end
		page_name = nil
	end

	local page = nil;
	if (page_name) then
		page = PAGES[page_name];
	end
	if (page ~= g_page) then
		if (g_page and g_page.component) then
			Component.PostMessage((g_page.component)..":Main", "default", "close");
		end
		g_page = page;
		if (not g_page and g_active) then
			CloseSinvironment();
		elseif (g_page and not g_active) then
			-- switching pages
			Sinvironment.Activate(true, c_var_world_type);
		end
	elseif (g_page and not g_active) then
		-- turning on for the first time
		Sinvironment.Activate(true, c_var_world_type);	
	end
	if (g_page) then
		-- load up sinvironment zone
		-- TODO: make page->zoneName table lookup
		if (g_page.component) then
			Component.PostMessage((g_page.component)..":Main", "default", "open");
		end
		PanelManager.OnShow(FRAME)
		Sinvironment.LoadZone(g_page.zone);
	elseif (Sinvironment.IsActive()) then
		Sinvironment.LoadZone(false);
	end
	
	Sinvironment.SetManualCamera({x=0,y=-4,z=3.2}, {x=0,y=0,z=2.75}, 3);
end

function CloseSinvironment()
	if (Sinvironment.IsActive()) then
		System.PlaySound("Stop_SFX_NewYou_IntoAndLoop");
		Sinvironment.Activate(false);
		PanelManager.OnHide(FRAME)
	end
end

function OnTerminalAuth(arg)
	local pagename = TERMINALS[arg.terminal_type];
	OpenPage(pagename, nil);
end
