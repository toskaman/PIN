
--
-- InfoPane
--   by: John Su
--

require "table";
require "unicode";
require "math";
require "lib/lib_HudManager"

-- CONSTANTS
local FRAME				= Component.GetFrame("Main");
local PANES				= Component.GetWidget("Panes");
local PLACER			= Component.GetWidget("Placer");

local GENERIC_ENCOUNTER = {
	id=nil,
	name="generic",
	type="none",
	teams=0,
	pois={},
}

local PANE_SPACING		= 60;
local PANE_COLLAPSED_INDENT = 50;
local PANE_MIN_HEIGHT	= 0;
local PANE_MISC_HEIGHT	= 40;

-- VARIABLES
local w_Panes			= {};	-- holds PANEs

local d_EncInfo			= nil;	-- holds encounter info
local d_Modules			= {};	-- holds module info

local g_spectating		= false;

local cb_OnGameTypeUpdate;

-- EVENTS

function OnComponentLoad()
	HudManager.WhitelistReasons({"worldMap", "tab", "end_splash", "endscreen"})
	HudManager.BindOnShow(OnHudShow)
end

function OnPlayerReady()
	if (not cb_OnGameTypeUpdate) then
		cb_OnGameTypeUpdate = callback(OnGameTypeUpdate, nil, 0.1);
	end
end

function OnHudShow(show, dur)
	if show then
		FRAME:MoveTo("right:100%; width:_", dur);
	else
		FRAME:MoveTo("left:100%+20; width:_", dur);
	end
end

function OnSpectatorMode(args)
	local spectating = Player.IsSpectating();
	if (g_spectating ~= spectating) then
		g_spectating = spectating;
		if (spectating) then
			if (not cb_OnGameTypeUpdate) then
				cb_OnGameTypeUpdate = callback(OnGameTypeUpdate, nil, 0.1);
			end
			FRAME:MoveTo("left:100%+20; width:_", 0.2);
		else
			FRAME:MoveTo("right:100%; width:_", 0.2);
		end
	end
end

function OnResolutionChanged(dimsReady)
	-- update positions of all modules
	if (#w_Panes == 0) then
		return;
	end
	local dur = 0;
	--RearrangePanes(dur);
end

function OnModuleEvent(args)
	local module = d_Modules[args.component];
	if (args.command == "register") then
		-- args = {myEvent, encType, fosterChild}
		-- register this module
		module = {component=args.component, myEvent=args.myEvent, encType=args.encType};
		if (args.fosterChild) then
			module.child = (args.component..":"..args.fosterChild)
		end
		d_Modules[args.component] = module;
	elseif (args.command == "open") then	-- module wants to open/redefine an infopane
		-- args = {height, header, [subHeader]}
		if (not module.PANE) then
			module.PANE = Pane_Init();
			module.PANE.module = module;
		end
		Pane_DisplayModule(module.PANE, args);
		RearrangePanes();
	elseif (args.command == "rename") then	-- module wants to rename its panel
		-- args = {header, [subHeader]}
		if (not module.PANE) then
			warn("Pane for "..(args.component).." unavailable");
			return;
		end
		Pane_Rename(module.PANE, args);
	elseif (args.command == "resize") then	-- module wants to resize an infopane
		-- args = {height}
		module.PANE.contentHeight = args.height;
		RearrangePanes(args.dur);
	elseif (args.command == "set_divider") then
		-- args = {idx, pos, [from, dur, delay]}
		local DIVIDER = module.PANE.DIVIDERS[args.idx];
		if (not DIVIDER) then
			DIVIDER = Divider_Init(module.PANE, args.idx);
		end
		local dur = args.dur;
		local delay = args.delay;
		if (not dur) then dur = 0; end
		if (not delay) then delay = 0; end
		if (args.pos) then
			if (args.from) then
				DIVIDER.GROUP:SetDims(args.from);
			end
			DIVIDER.GROUP:MoveTo(args.pos, dur, delay);
		else
			Divider_Finalize(DIVIDER);
		end		
	elseif (args.command == "close") then	-- module is ready to release infopane
		if (not args.dur) then
			args.dur = 1.0;
		end
		Pane_Kill(module.PANE, args.dur);
		module.PANE = nil;
	end
end

-- Pane Functions

function Pane_Init()
	local PANE = {GROUP=Component.CreateWidget("Pane", PANES)};
	
	PANE.BACK = PANE.GROUP:GetChild("back");
	PANE.TOP_DIV = {GROUP=PANE.GROUP:GetChild("top")};
	PANE.TOP_DIV.STICK = PANE.TOP_DIV.GROUP:GetChild("stick");
	PANE.TOP_DIV.LONG_SLASH = PANE.TOP_DIV.STICK:GetChild("longSlash");
	PANE.TOP_DIV.SHORT_SLASH = PANE.TOP_DIV.STICK:GetChild("shortSlash");
	PANE.TOP_DIV.END_BAR = PANE.TOP_DIV.STICK:GetChild("endBar");
	PANE.BOT_DIV = {GROUP=PANE.GROUP:GetChild("bottom")};
	PANE.BOT_DIV.STICK = PANE.BOT_DIV.GROUP:GetChild("stick");
	PANE.BOT_DIV.LONG_SLASH = PANE.BOT_DIV.STICK:GetChild("longSlash");
	PANE.BOT_DIV.SHORT_SLASH = PANE.BOT_DIV.STICK:GetChild("shortSlash");
	PANE.BOT_DIV.END_BAR = PANE.BOT_DIV.STICK:GetChild("endBar");
	PANE.WIPER = {GROUP=PANE.GROUP:GetChild("wiper")};
	PANE.WIPER.SOLID = PANE.WIPER.GROUP:GetChild("solid");
	PANE.WIPER.GRADIENT = PANE.WIPER.GROUP:GetChild("gradient");
	PANE.BODY = PANE.GROUP:GetChild("body");
	
	PANE.ANCHOR = {GROUP=PANE.BODY:GetChild("anchor")};
	PANE.ANCHOR.ICON = PANE.ANCHOR.GROUP:GetChild("icon");
	PANE.ANCHOR.FRAMING = PANE.ANCHOR.GROUP:GetChild("framing");
	PANE.HEADER = {GROUP=PANE.BODY:GetChild("header")};
	PANE.HEADER.TEXT = PANE.HEADER.GROUP:GetChild("text");
	PANE.SUBHEADER = {GROUP=PANE.BODY:GetChild("subHeader")};
	PANE.SUBHEADER.TEXT = PANE.SUBHEADER.GROUP:GetChild("text");
	PANE.CONTENTS = PANE.BODY:GetChild("content");
	PANE.BACK = PANE.GROUP:GetChild("back");
	PANE.DIVIDERS = {};
	
	PANE.contentHeight = 0;
	Pane_Collapse(PANE, 0);
	
	-- set up starting dims
	local offset = 0;
	for i = 1, #w_Panes do
		if (w_Panes[i].expanded) then
			offset = offset + w_Panes[i].contentHeight + PANE_MISC_HEIGHT + PANE_SPACING;
		else
			--offset = offset + PANE_MIN_HEIGHT + PANE_SPACING;
		end
	end
	PANE.GROUP:SetDims("bottom:"..(-offset).."+100%; height:"..PANE_MIN_HEIGHT);
	w_Panes[#w_Panes+1] = PANE;
	
	return PANE;
end

function Pane_Kill(PANE, dur)
	if (PANE.cb_Pane_Finalize) then
		return;
	end
	Pane_Collapse(PANE, dur);	
	
	PANE.cb_Pane_Finalize = callback(Pane_Finalize, PANE, dur);
	callback(RearrangePanes, nil, dur);
end

function Pane_Finalize(PANE, dur)
	for idx,DIVIDER in pairs(PANE.DIVIDERS) do
		Divider_Finalize(DIVIDER);
	end
	PANE.DIVIDERS = nil;
	
	Component.RemoveWidget(PANE.GROUP);
	PANE.GROUP = nil;
	PANE.ANCHOR = nil;
	PANE.HEADER = nil;
	PANE.CONTENTS = nil;
	
	for i = 1, #w_Panes do
		if (w_Panes[i] == PANE) then
			table.remove(w_Panes, i);	
			break;
		end
	end
end

function Pane_Expand(PANE, dur)
	PANE.expanded = true;
	System.PlaySound("Play_UI_SlideNotification");
	
	local divDur = dur;
	
	PANE.TOP_DIV.GROUP:MoveTo("right:100%; width:_;", divDur*.2, 0, "linear");
	PANE.TOP_DIV.GROUP:QueueMove("bottom:0; height:_", divDur*.24, divDur*.16);
	PANE.TOP_DIV.LONG_SLASH:MoveTo("bottom:100%; left:100%-58; height:_; width:_", divDur*.16, divDur*.2, "linear");
	PANE.TOP_DIV.SHORT_SLASH:MoveTo("left:100%-55; width:_;", divDur*.2, divDur*.68, "linear");
	PANE.TOP_DIV.SHORT_SLASH:QueueMove("right:100%-47; width:_; bottom:100%; height:_", divDur*.12, 0, "linear");
	PANE.TOP_DIV.END_BAR:MoveTo("right:_; left:0", divDur*.24, divDur*.52, "ease-out");
	
	PANE.BOT_DIV.GROUP:MoveTo("right:100%; width:_;", divDur*.2, 0, "linear");
	PANE.BOT_DIV.GROUP:QueueMove("top:100%; height:_", divDur*.24, divDur*.16);
	PANE.BOT_DIV.LONG_SLASH:MoveTo("top:0%; left:100%-58; height:_; width:_", divDur*.16, divDur*.2, "linear");
	PANE.BOT_DIV.SHORT_SLASH:MoveTo("left:100%-55; width:_;", divDur*.2, divDur*.68, "linear");
	PANE.BOT_DIV.SHORT_SLASH:QueueMove("right:100%-47; width:_; top:0%; height:_", divDur*.12, 0, "linear");
	PANE.BOT_DIV.END_BAR:MoveTo("right:_; left:0", divDur*.24, divDur*.52, "ease-out");
	
	PANE.WIPER.GROUP:ParamTo("alpha", 0.6, divDur*.24);
	PANE.WIPER.GROUP:MoveTo("left:100%-58; width:5;", divDur*.24);
	PANE.WIPER.GROUP:QueueMove("height:100%-6; center-y:_;", divDur*.24, divDur*.12);
	PANE.WIPER.GROUP:QueueMove("left:0; width:10", divDur*.28);	
	PANE.WIPER.GROUP:QueueMove("left:100%+10; width:200%", divDur*.28, 0, "ease-out");
	PANE.WIPER.SOLID:ParamTo("alpha", 0, divDur*.1, divDur*.8);
	PANE.WIPER.GRADIENT:ParamTo("alpha", 1, divDur*.15, divDur*.7);
	PANE.WIPER.GROUP:QueueParam("alpha", 0, divDur*.4, divDur*.6);
	
	PANE.BACK:MoveTo("left:0; width:_;", divDur*.28, divDur*.48);
	PANE.TOP_DIV.GROUP:QueueMove("left:100%+60; width:_", divDur*.4, divDur*.5, "ease-out");
	PANE.BOT_DIV.GROUP:QueueMove("left:100%+60; width:_", divDur*.4, divDur*.5, "ease-out");
	
	local bodyDur = dur*.3;
	PANE.BODY:ParamTo("alpha", 1.0, bodyDur, divDur*.6);
	PANE.BODY:MoveTo("left:0%; right:100%", bodyDur, divDur*.6);
	PANE.CONTENTS:MoveTo("bottom:100%; top:_", bodyDur, divDur*.36);
	
	--PANE.ANCHOR.GROUP:ParamTo("alpha", 1.0, dur);
	PANE.GROUP:ParamTo("alpha", 1.0, dur);
	PANE.CONTENTS:MoveTo("top:_; bottom:100%", dur);
	PANE.CONTENTS:ParamTo("alpha", 1.0, dur);
	PANE.ANCHOR.GROUP:MoveTo("height:40; width:40; center-x:_; center-y:_", dur);
	PANE.ANCHOR.FRAMING:ParamTo("alpha", 1.0, dur);
	PANE.HEADER.TEXT:SetFont("Narrow_15B");
	PANE.SUBHEADER.GROUP:ParamTo("alpha", 1.0, dur);
	PANE.SUBHEADER.TEXT:MoveTo("left:0; right:100%", dur, 0, "ease-in");
	--RearrangePanes(dur);
end

function Pane_Collapse(PANE, dur)
	PANE.expanded = false;
	--PANE.ANCHOR.GROUP:ParamTo("alpha", 0.6, dur);
	--PANE.GROUP:ParamTo("alpha", 0.0, dur);
	
	local bodyDur = dur*.4;
	PANE.BODY:ParamTo("alpha", 0, bodyDur);
	PANE.BODY:MoveTo("left:100%; width:_", bodyDur);
	PANE.GROUP:MoveTo("center-y:_; height:0", dur-bodyDur, bodyDur);
	PANE.CONTENTS:MoveTo("top:_; height:0", dur-bodyDur, bodyDur);
	
	local delay = 0;
	local divDur = dur;
	PANE.TOP_DIV.GROUP:MoveTo("bottom:50%-3; height:_", divDur*.24, bodyDur, delay);
	PANE.TOP_DIV.GROUP:QueueMove("right:100%+60; width:_", divDur*.2, divDur*.10, "linear");
	PANE.TOP_DIV.SHORT_SLASH:MoveTo("left:100%-55; width:_; bottom:40%; height:_", divDur*.12, delay, "linear");
	PANE.TOP_DIV.SHORT_SLASH:QueueMove("left:100%; width:_", divDur*.2, 0, "linear");
	PANE.TOP_DIV.LONG_SLASH:MoveTo("bottom:20%; height:_; left:100%-20-100t; width:_", divDur*.16, divDur*.2+bodyDur+delay, "linear");
	PANE.TOP_DIV.END_BAR:MoveTo("right:_; width:0", bodyDur, "ease-in");
	
	PANE.BOT_DIV.GROUP:MoveTo("top:50%+3; height:_", divDur*.24, bodyDur, delay);
	PANE.BOT_DIV.GROUP:QueueMove("right:100%+60; width:_", divDur*.2, divDur*.10, "linear");
	PANE.BOT_DIV.SHORT_SLASH:MoveTo("left:100%-55; width:_; top:60%; height:_", divDur*.12, delay, "linear");
	PANE.BOT_DIV.SHORT_SLASH:QueueMove("left:100%; width:_", divDur*.2, 0, "linear");
	PANE.BOT_DIV.LONG_SLASH:MoveTo("top:80%; height:_; left:100%-20-100t; width:_", divDur*.16, divDur*.2+bodyDur+delay, "linear");
	PANE.BOT_DIV.END_BAR:MoveTo("right:_; width:0", bodyDur, "ease-in");
	
	PANE.BACK:MoveTo("left:100%; width:_;", divDur*.28, 0, "ease-out");
	PANE.WIPER.GROUP:ParamTo("alpha", 0, divDur*.25);
	PANE.WIPER.SOLID:ParamTo("alpha", 1, divDur*.25);
	PANE.WIPER.GRADIENT:ParamTo("alpha", 0, divDur*.25);
	PANE.WIPER.GROUP:MoveTo("center-y:50%; height:3; left:100%-80; width:5", divDur*.25);
	
	PANE.CONTENTS:MoveTo("top:_; height:0", dur);
	PANE.CONTENTS:ParamTo("alpha", 0, dur);
	PANE.ANCHOR.GROUP:MoveTo("height:30; width:30; center-x:_; center-y:_", dur);
	PANE.ANCHOR.FRAMING:ParamTo("alpha", 0.0, dur);
	PANE.HEADER.TEXT:SetFont("Narrow_10B");
	PANE.SUBHEADER.GROUP:ParamTo("alpha", 0.0, dur);
	PANE.SUBHEADER.TEXT:MoveTo("left:0; width:0%", dur, 0, "ease-out");
	--RearrangePanes(dur);
end

function RearrangePanes(dur)
	if (not dur) then
		dur = 0.4;
	end
	local offset = 0;
	if (#w_Panes > 0) then
		for i = 1, #w_Panes do
			local PANE = w_Panes[i];
			if (not PANE.cb_Pane_Finalize) then
				local height = PANE_MIN_HEIGHT;
				local indent = PANE_COLLAPSED_INDENT;
				if (PANE.expanded) then
					height = PANE.contentHeight + PANE_MISC_HEIGHT;
					indent = 0;
				end
				PANE.GROUP:MoveTo("bottom:"..(-offset).."+100%; height:"..height.."; left:"..indent.."; right:100%", dur);
				PLACER:SetDims("relative:parent; bottom:"..(-offset-3).."+100%; height:"..(height-40).."; left:"..(indent+48).."; right:100%");
				PANE.contentBounds = PLACER:GetBounds();
				offset = offset + height + PANE_SPACING;
			end
		end
		if (not g_spectating) then
			FRAME:MoveTo("right:100%; width:_", dur);
		end
	else
		FRAME:MoveTo("left:100%+20; width:_", dur);
	end
	if (offset == 0) then
		FRAME:ParamTo("alpha", 0, dur);
	else
		FRAME:ParamTo("alpha", 1.0, dur);
	end
end

-- Divider Functions
function Divider_Init(PANE, idx)
	local DIVIDER = {GROUP=Component.CreateWidget("topDivider", PANE.CONTENTS)};
	DIVIDER.PANE = PANE;
	DIVIDER.idx = idx;
	PANE.DIVIDERS[idx] = DIVIDER; 
	return DIVIDER;
end

function Divider_Finalize(DIVIDER)
	Component.RemoveWidget(DIVIDER.GROUP);
	DIVIDER.PANE.DIVIDERS[DIVIDER.idx] = nil; 
	DIVIDER.PANE = nil;
	DIVIDER.idx = nil;
end

-- Waypoint Functions

function Waypoint_Init(waypoint, idx)
	-- waypoint = {name, x, y, z}
	
	local WAYPOINT = {idx=idx, name=waypoint.name, x=waypoint.x, y=waypoint.y, z=waypoint.z};
	local args = {command="create", idx=WAYPOINT.idx, label=WAYPOINT.name, x=WAYPOINT.x, y=WAYPOINT.y, z=WAYPOINT.z};
	Component.GenerateEvent("MY_WAYPOINT_EVENT", args);
	
	return WAYPOINT;
end

function Waypoint_Finalize(WAYPOINT)
	local args = {from=WAYPOINT.from, handle=WAYPOINT.handle, command="remove"};
	Component.GenerateEvent("MY_WAYPOINT_EVENT", args);
end

function Waypoint_Activate(WAYPOINT, active, dur)
	local args = {from=WAYPOINT.from, handle=WAYPOINT.handle, command="fade"};
	if (active) then
		args.alpha = 1.0;
	else
		args.alpha = 0.0;
	end
	args.dur = dur;
	Component.GenerateEvent("MY_WAYPOINT_EVENT", args);
end

-- Encounter Events

function OnGameTypeUpdate(args)
	if (args and args.gameType and cb_OnGameTypeUpdate) then
		cancel_callback(cb_OnGameTypeUpdate);
	end
	cb_OnGameTypeUpdate = nil;
	-- don't update until we're done loading the zone
	local load_pct, load_complete, load_total = Game.GetLoadingProgress();
	if (load_pct < 1) then
		cb_OnGameTypeUpdate = callback(OnGameTypeUpdate, {wasLoading=true}, 1.0);
		return;
	elseif (args and args.wasLoading) then
		-- one more second delay, for good measure
		cb_OnGameTypeUpdate = callback(OnGameTypeUpdate, nil, 1.0);
		return;
	end
	
	local encInfo = Encounter.GetEncounterInfo();
	if (d_EncInfo and d_EncInfo ~= GENERIC_ENCOUNTER) then
		-- communicate to encounter specific UI to close, if available
		for ref,module in pairs(d_Modules) do
			if (module.encType == d_EncInfo.type) then
				Component.GenerateEvent(module.myEvent, {command="end"});
			end
		end
	end
	if (encInfo) then
		d_EncInfo = encInfo;
		-- cue to encounter specific UI to open, if available
		for ref,module in pairs(d_Modules) do
			if (module.encType == d_EncInfo.type) then
				Component.GenerateEvent(module.myEvent, {command="begin"});
			end
		end
	else
		d_EncInfo = GENERIC_ENCOUNTER;
	end
end

function OnEncounterWaypoint(arg)
	if (not d_EncInfo.Waypoints) then
		d_EncInfo.Waypoints = {};		
	end
	local idx = tostring(arg.markerId);
	local wp = d_EncInfo.Waypoints[idx];
	if (wp) then
		log("Overwrite "..idx);
		Waypoint_Finalize(wp.WAYPOINT);
	end
	local markerInfo = Game.GetMapMarkerInfo(arg.markerId);
	local wpArgs = {name=markerInfo.ToolTip, x=markerInfo.x, y=markerInfo.y, z=markerInfo.z};
	wp = {markerId=arg.markerId, WAYPOINT=Waypoint_Init(wpArgs, Component.GetInfo().."."..tostring(arg.markerId)) };
	d_EncInfo.Waypoints[idx] = wp;
	log("Introducing "..idx.." ("..wpArgs.name..") @ "..markerInfo.x..", "..markerInfo.y..", "..markerInfo.z);
end

function OnMapMarkerRemoved(arg)
	if (d_EncInfo and d_EncInfo.Waypoints) then
		local idx = tostring(arg.markerId);
		if (d_EncInfo.Waypoints[idx]) then
			log("Removed "..idx);
			Waypoint_Finalize(d_EncInfo.Waypoints[idx].WAYPOINT);
			d_EncInfo.Waypoints[idx] = nil;
		end
	end
end

-- Encounter Functions

function Pane_DisplayModule(PANE, modInfo)
	PANE.contentHeight = modInfo.height;
	Pane_Expand(PANE, 1.0);
	
	-- communicate to module actual dims
	if (PANE.module.child) then
		Component.FosterWidget(PANE.module.child, PANE.CONTENTS);
	end
	if (modInfo.texture) then
		PANE.ANCHOR.ICON:SetParam("tint", "FFFFFF");
		PANE.ANCHOR.ICON:SetTexture(modInfo.texture);
	end
	
	PANE.HEADER.TEXT:SetText(modInfo.header);
	PANE.SUBHEADER.TEXT:SetText(modInfo.subHeader);
end

function Pane_Rename(PANE, args)
	if (args.header) then
		PANE.HEADER.TEXT:SetText(args.header);
	end
	if (args.subHeader) then
		PANE.SUBHEADER.TEXT:SetText(args.subHeader);
	end
end
