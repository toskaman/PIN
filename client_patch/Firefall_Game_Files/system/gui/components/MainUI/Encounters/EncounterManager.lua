
--
-- Encounter Manager
--   by: John Su
--

require "math"
require "unicode"
require "lib/lib_MultiArt"
require "lib/lib_MapMarker"
require "lib/lib_NavWheel"
require "lib/lib_ContextWheel"
require "lib/lib_TextFormat"
require "lib/lib_ScriptedTutorial"
require "lib/lib_Callback2"
require "lib/lib_ConColor"
require "lib/lib_Debug"

Debug.EnableLogging(false);

-- CONSTANTS

local FRAME				= Component.GetFrame("main");
local MAP_INSPECT		= Component.GetWidget("map_inspect");
local DESCRIPTION_TEXT	= MAP_INSPECT:GetChild("description");
local DETAILS_TEXT		= MAP_INSPECT:GetChild("details");

local w_MAPINSPECT

local c_ResourceVeinMarkerType = 67
local c_CraftingServiceMarkerType = 77
local c_ArcStepMarkerType = 214

local c_EventMarkers = {
	[371] = true, --chose sniper
	[33] = true, --drop pod
	[53] = true, --incursion
	[55] = true, --strike team
	[253] = true, --chosen attack
	[326] = true, --thumper
	[101] = true, --Chosen invasion
}

local c_EventIconColor = "#FF0000"

-- VARIABLES
local o_ENCMARKERS = {};	-- indexed by map marker id
local o_ENCMARKER_byEncId = {};	-- o_ENCMARKER_byEncId[encounterId] = ENCMARKER
local d_pendingWaypoints = {};
local d_encounterPublicInfo = {};	-- d_encounterPublicInfo[encoutnerId] = public info (ON_ENCOUNTER_INFO)
local cb_RefreshWaypoints;
local g_markerFilter = nil;	-- set in OnTutorialFilterMarkers
local g_LiveEventActive = false

-- EVENTS
function OnComponentLoad()





































	
	-- spawn encounter custom map markers
	local markers = Game.GetMapMarkerList();
	for i,marker in ipairs(markers) do
	 	--og(tostring(_encounterId).." "..tostring(_markerId))
	 	if (marker.encounterId) then
	 		OnMapMarkerAdd({markerId=marker.markerId, encounterId=marker.encounterId, markerType=marker.markerType, encounterMarkerId=marker.encounterMarkerId});
	 	end
	end
	
	MapInspect_Create();
	
	ScriptedTutorial.AddFlagHandler("filter_markers", OnTutorialFilterMarkers);
end

function OnComponentUnload()
	for _,MARKER in pairs(o_ENCMARKERS) do
		MARKER:Destroy()
	end
end

function OnLevelChanged()
	for _, ENCMARKER in pairs(o_ENCMARKERS) do
		ENCMARKER:UpdatePublicInfo()
	end
end

function OnEncounterScopeIn(args)
	if args.encounterType == "liveEvent" then
		g_LiveEventActive = true
		for _, ENCMARKER in pairs(o_ENCMARKERS) do
			ENCMARKER:UpdateInfo()
		end
	end
end

function OnEncounterUpdate(args)
	local shadowfieldsTable = Game.GetEncounterUiFields(args.encounterId)

	if shadowfieldsTable.hideGlobalMarkerWaypoint ~= nil then
		local ENCMARKER = ENCMARKER_GetFromEncounterId(args.encounterId)
		if ENCMARKER then
			ENCMARKER:ActivateWaypoint(not shadowfieldsTable.hideGlobalMarkerWaypoint)
		end
	end
end

function OnEncounterScopeOut(args)
	if args.encounterType == "liveEvent" then
		g_LiveEventActive = false
		for _, ENCMARKER in pairs(o_ENCMARKERS) do
			ENCMARKER:UpdateInfo()
		end
	end
end

function OnEncounterPublicInfo(args)
	Debug.Log(args);
	local encounterId = tostring(args.encounter);
	d_encounterPublicInfo[encounterId] = args.data;
	local ENCMARKER = o_ENCMARKER_byEncId[encounterId];
	if (ENCMARKER) then
		ENCMARKER:UpdatePublicInfo();
	end
end

function OnMapMarkerAdd(args)
	--og("OnMapMarkerAdd args: "..tostring(args))
	if (not args.encounterId) then
		warn("ignoring marker; not part of an encounter");
		return;
	end
	local encounterId = tostring(args.encounterId);

	if args.markerType == c_ResourceVeinMarkerType or markerType == c_CraftingServiceMarkerType then
		warn("not handled, wrong type")
		return;
	end

	local ENCMARKER = ENCMARKER_Create(args.markerId, encounterId, args.isPersonalMarker, args.encounterMarkerId, args.markerType);
	Encounter.RequestPublicInfo(encounterId);

	-- Encounters are designated by Global markers, so we want to ignore most Personal markers.  Arcstep markers are an exception, as they are both personal and encounter-designating.
	if not args.isPersonalMarker or args.markerType == c_ArcStepMarkerType then
		Component.GenerateEvent("MY_ENCOUNTER_ADDED", {markerId=ENCMARKER.id, markerIdString=ENCMARKER.MARKER:GetId(), encounterId=encounterId, markerType=args.markerType, encounterMarkerId=args.encounterMarkerId});
	end

end

function OnEncounterWaypointShow(args)
	--og("show waypoint for markerID: "..tostring(args.markerId))
	local ENCMARKER = ENCMARKER_GetFromMapMarkerId(args.markerId);
	if (ENCMARKER) then
		ENCMARKER:ActivateWaypoint(true);
	else
		-- ENCMARKER not present yet; hold off until later
		local idx = tostring(args.markerId);
		args.retries = 3;
		d_pendingWaypoints[idx] = args;
		if (not cb_RefreshWaypoints) then
			cb_RefreshWaypoints = callback(RefreshWaypoints, nil, 1);
		end
	end
end

function OnEncounterWaypointHide(args)
	--og("hide waypoint for markerID: "..tostring(args.markerId))
	local ENCMARKER = ENCMARKER_GetFromMapMarkerId(args.markerId);
	if (ENCMARKER) then
		ENCMARKER:ActivateWaypoint(false);
	else
		-- remove from pending activation, if present
		local idx = tostring(args.markerId);
		d_pendingWaypoints[idx] = nil;
	end
end

function OnMapMarkerUpdate(args)
	--og("OnMapMarkerUpdate id:"..tostring(args.markerId))
	local ENCMARKER = ENCMARKER_GetFromMapMarkerId(args.markerId);
	local markerInfo = Game.GetMapMarkerInfo(args.markerId);

	if (not ENCMARKER) then
		if (markerInfo and markerInfo.encounter) then
			OnMapMarkerAdd({markerId=args.markerId, encounterId=markerInfo.encounter, markerType=markerInfo.markerType, encounterMarkerId=markerInfo.encounterMarkerId});
		end
		return;
	end

	if markerInfo and markerInfo.encounter and tostring(ENCMARKER.encounterId) ~= tostring(markerInfo.encounter) then
		warn("Received a map marker update for a marker with a different encounterId. Reconstructing marker");
		OnMapMarkerRemove({markerId=args.markerId});
		OnMapMarkerAdd({markerId=args.markerId, encounterId=markerInfo.encounter, markerType=markerInfo.markerType, encounterMarkerId=markerInfo.encounterMarkerId});
		return;
	end

	ENCMARKER:UpdateInfo();
	Component.GenerateEvent("MY_ENCOUNTER_UPDATED", {markerId=ENCMARKER.id, markerIdString=ENCMARKER.MARKER:GetId()});
end

function OnMapMarkerRemove(args)
	--og("OnMapMarkerRemove id:"..tostring(args.markerId))
	local ENCMARKER = ENCMARKER_GetFromMapMarkerId(args.markerId);
	if (ENCMARKER) then
		Component.GenerateEvent("MY_ENCOUNTER_REMOVED", {markerId=ENCMARKER.id, markerIdString=ENCMARKER.MARKER:GetId()});
		ENCMARKER:Destroy();
	end
end

function OnMapPing(args)
	-- args = {x, y, z, type};
	local TEMP_MARKER = MapMarker.Create();
	TEMP_MARKER:ShowOnRadar(true);
	TEMP_MARKER:ShowOnWorldMap(true);
	TEMP_MARKER:ShowOnHud(false);
	TEMP_MARKER:SetRadarEdgeMode(MapMarker.EDGE_ALWAYS);
	TEMP_MARKER:BindToPosition({x=args.x, y=args.y, z=args.z});
	TEMP_MARKER:SetTitle(Component.LookupText("ALERT"));

	local color = "#FFFFFF"
	if args.type == "normal" then
		color =  "#FFB040"
	elseif args.type == "dynamic" then
		color = "#A880D4"
	end

	TEMP_MARKER:SetThemeColor(color);
	TEMP_MARKER:GetIcon():SetTexture("icons", "alert");
	TEMP_MARKER:GetIcon():SetParam("tint", color);
	TEMP_MARKER:GetIcon():SetParam("exposure", 0.5);
	TEMP_MARKER:Ping(3);

	-- clean up
	local timeout = 5;
	TEMP_MARKER:GetIcon():ParamTo("alpha", 0, 1, timeout-1);
	Callback2.FireAndForget(function()
		TEMP_MARKER:Destroy();
	end, nil, timeout);
end

--------------------
-- MISC FUNCTIONS --
--------------------

function RefreshWaypoints()
	cb_RefreshWaypoints = nil;
	
	for k,args in pairs(d_pendingWaypoints) do
		local ENCMARKER = ENCMARKER_GetFromMapMarkerId(args.markerId);
		if (ENCMARKER) then
			ENCMARKER:ActivateWaypoint(true);
			args.retries = 0;
		else
			args.retries = args.retries - 1;
		end
		if (args.retries <= 0) then
			d_pendingWaypoints[k] = nil;
		end
	end
end

---------------------------------------
-- ENCMARKER (Encounter Map Markers) --
---------------------------------------
local ENCMARKER_API = {};

function ENCMARKER_Create(mapMarkerId, encounterId, personal, encounterMarkerId, markerType)
	local WIDGET = Component.CreateWidget("DetailedMarker", FRAME);
	WIDGET:SetDims("center-x:50%; center-y:50%; width:140%; height:140%");
	local ENCMARKER = {
		GROUP = WIDGET,
		ICON = MultiArt.Create(WIDGET:GetChild("icon_group")),
		GAUGES = {
			GROUP = WIDGET:GetChild("gauges"),
			LEFT = WIDGET:GetChild("gauges.left"),
			RIGHT = {
				WIDGET:GetChild("gauges.right.1"),
				WIDGET:GetChild("gauges.right.2"),
				WIDGET:GetChild("gauges.right.3"),
				WIDGET:GetChild("gauges.right.4"),
				WIDGET:GetChild("gauges.right.5"),
			},
		},
		GROUP_CONTENT_ICON = WIDGET:GetChild("group_icon"),
		EVENT_PLATE = WIDGET:GetChild("event_backplate"),
		DOT = WIDGET:GetChild("dot"),
		CASING = WIDGET:GetChild("casing"),
		TIMER = WIDGET:GetChild("timer"),
		
		mapMarkerId = mapMarkerId,
		markerInfo = nil,
		encounterId = encounterId,
		personal = personal,
		MARKER = MapMarker.Create(nil, encounterMarkerId, markerType),
		WAYPOINT = nil,
		publicInfo = nil,
		hasFocus = false,
		active = false,	-- set in ActivateWaypoint
		CONTEXT_COMMANDS = {},	-- navwheel context commands
	};
	ENCMARKER.id = tostring(mapMarkerId);
	
	ENCMARKER.MARKER:GetIcon():Foster(WIDGET);
	ENCMARKER.MARKER:ShowOnWorldMap(true, MapMarker.ZOOM_OBJECTIVE_MIN, MapMarker.ZOOM_OBJECTIVE_MAX);
	
	-- color gear stage gauge
	for i = 1, #ENCMARKER.GAUGES.RIGHT do
		ENCMARKER.GAUGES.RIGHT[i]:SetParam("tint", ConColor.GetStageColor(i));
	end
	
	o_ENCMARKERS[ENCMARKER.id] = ENCMARKER;
	if (ENCMARKER.encounterId) then
		o_ENCMARKER_byEncId[ENCMARKER.encounterId] = ENCMARKER;
	end
	for k,v in pairs(ENCMARKER_API) do
		ENCMARKER[k] = v;
	end
	
	ENCMARKER.CONTEXT_COMMANDS.DECLINE = NavWheel.CreateNode();
	ENCMARKER.CONTEXT_COMMANDS.DECLINE:GetIcon():SetTexture("icons", "waypoint_cancel");
	ENCMARKER.CONTEXT_COMMANDS.DECLINE:SetTitle(Component.LookupText("CLEAR_WAYPOINT"));	-- formerly "DECLINE", but this is all it really does
	ENCMARKER.CONTEXT_COMMANDS.DECLINE:SetAction(function()
		ENCMARKER:ActivateWaypoint(false);
		-- TODO: Feedback to Otto?
		NavWheel.Close();
	end);
	
	ENCMARKER:UpdateInfo();
	ENCMARKER:UpdatePublicInfo();
	
	ENCMARKER.MARKER:AddHandler("OnGotHudFocus", function()
		ENCMARKER.CONTEXT_COMMANDS.HUD_CONTEXT:Activate(true);
	end);
	ENCMARKER.MARKER:AddHandler("OnLostHudFocus", function()
		ENCMARKER.CONTEXT_COMMANDS.HUD_CONTEXT:Activate(false);
	end);
	ENCMARKER.MARKER:AddHandler("OnHudEdgeTrip", function(args)
		if (args.onscreen) then
			Component.GenerateEvent("MY_MARKER_ENTERED_SCREEN", {markerId = ENCMARKER.mapMarkerId});
		else
			Component.GenerateEvent("MY_MARKER_EXITED_SCREEN", {markerId = ENCMARKER.mapMarkerId});
		end
	end);
	
	ENCMARKER.MARKER:AddHandler("OnGotFocus", function(args)
		ENCMARKER.hasFocus = true;
		ENCMARKER:ShowMapDetails();
	end);
	ENCMARKER.MARKER:AddHandler("OnLostFocus", function(args)
		ENCMARKER.hasFocus = false;
	end);
	
	return ENCMARKER;
end

function ENCMARKER_GetFromMapMarkerId(mapMarkerId)
	-- note: game mapMarkerId, not UI MapMarker id
	local id = tostring(mapMarkerId);
	return o_ENCMARKERS[id];
end

function ENCMARKER_GetFromEncounterId(encounterId)
	for idx, encMarker in pairs(o_ENCMARKERS) do
		if encMarker.markerInfo and tostring(encMarker.markerInfo.encounter) == tostring(encounterId) then
			return o_ENCMARKERS[idx]
		end
	end
end

function ENCMARKER_API.Destroy(ENCMARKER)
	if ENCMARKER.WAYPOINT then
		ENCMARKER.WAYPOINT:Destroy();
	end
	ENCMARKER.ICON:Destroy();
	Component.RemoveWidget(ENCMARKER.GROUP);
	
	ENCMARKER.MARKER:Destroy();
	o_ENCMARKERS[ENCMARKER.id] = nil;
	if ENCMARKER.encounterId then
		o_ENCMARKER_byEncId[ENCMARKER.encounterId] = nil;
	end
	
	for k,NODE in pairs(ENCMARKER.CONTEXT_COMMANDS) do
		NODE:Destroy();
	end
	
	for k,v in pairs(ENCMARKER) do
		ENCMARKER[k] = nil;
	end
end

function ENCMARKER_API.UpdateInfo(ENCMARKER)
	--og("ENCMARKER_API.UpdateInfo")
	local info = Game.GetMapMarkerInfo(ENCMARKER.mapMarkerId);
	--og(tostring(info))
	if not info then
		warn("Could not get mapmarker info for mapmarker id "..tostring(ENCMARKER.mapMarkerId));
		return false;
	end
	ENCMARKER.markerInfo = info;
	local pos = {	x = info.x,
					y = info.y,
					z = info.z	};
	
	local color;
	local hud_priority = 2;
	if (ENCMARKER.personal) then
		hud_priority = math.max(3.5, hud_priority);
	end

	--handle case where the icon should not display the casing (grey circle and dot)
	if info.hideCasing == true then
		ENCMARKER.CASING:Hide()
		ENCMARKER.DOT:Hide()
	else
		ENCMARKER.CASING:Show()
		ENCMARKER.DOT:Show()
	end
	
	if info.icon_id then
		ENCMARKER.ICON:SetIcon(info.icon_id);
		color = info.icon_tint;
	else
		ENCMARKER.ICON:SetTexture("icons", "alert");
		color = Component.LookupColor("DynamicEvent");
	end
	ENCMARKER.ICON:SetParam("tint", color);
	ENCMARKER.ICON:SetParam("shadow", 0.25);
	
	if IsEventMarker(info.markerType) and IsGlobalEventActive() then
		ENCMARKER.EVENT_PLATE:SetParam("alpha", 1);
		ENCMARKER.ICON:SetDims("width:100%-6; height:100%-6")
		ENCMARKER.ICON:SetParam("tint", c_EventIconColor)
		ENCMARKER.GAUGES.GROUP:SetParam("alpha", 0);
		ENCMARKER.GROUP_CONTENT_ICON:SetParam("alpha", 0);
		ENCMARKER.DOT:SetParam("alpha", 0);
		ENCMARKER.CASING:SetParam("alpha", 0);
	end
	
	if info.remainingSecs then
		ENCMARKER.TIMER:StartTimer(info.remainingSecs, true)
		ENCMARKER.TIMER:Show()
	elseif ENCMARKER.TIMER:IsVisible() then
		ENCMARKER.TIMER:StopTimer()
		ENCMARKER.TIMER:Hide()
	end

	ENCMARKER.MARKER:SetThemeColor(color);
	ENCMARKER.MARKER:SetHudPriority(hud_priority);
	ENCMARKER.CONTEXT_COMMANDS.DECLINE:GetIcon():SetParam("tint", color);
	
	ENCMARKER.MARKER:SetTitle(info.ToolTip);
	ENCMARKER.MARKER:BindToPosition(pos);
	
	ENCMARKER:ActivateWaypoint(info.showWaypoint);
	
	ENCMARKER.CONTEXT_COMMANDS.HUD_CONTEXT = ContextWheel.Create("hud");
	ENCMARKER.CONTEXT_COMMANDS.MAP_CONTEXT = ContextWheel.Create("map");
	
	return true;
end

function ENCMARKER_API.UpdatePublicInfo(ENCMARKER)
	local info = d_encounterPublicInfo[ENCMARKER.encounterId];
	ENCMARKER.publicInfo = info;
	if (ENCMARKER.hasFocus) then
		ENCMARKER:ShowMapDetails();
	end
	
	if (ENCMARKER.publicInfo) then
		if (ENCMARKER.publicInfo.gearStage) then
			ENCMARKER.GAUGES.GROUP:Show(true);
			local stage = ConColor.GetStage(ENCMARKER.publicInfo.gearStage)
			for i=1,#ENCMARKER.GAUGES.RIGHT do
				if (i <= stage) then
					ENCMARKER.GAUGES.RIGHT[i]:SetParam("tint", ConColor.GetStageColor(i));
					ENCMARKER.GAUGES.RIGHT[i]:SetParam("alpha", 1);
				else
					ENCMARKER.GAUGES.RIGHT[i]:SetParam("tint", "#FFFFFF");
					ENCMARKER.GAUGES.RIGHT[i]:SetParam("alpha", 0.2);
				end
			end
			ENCMARKER.GAUGES.LEFT:SetParam("tint", ConColor.GetStageColor(stage));
		else
			ENCMARKER.GAUGES.GROUP:Show(false);
		end
		
		ENCMARKER.GROUP_CONTENT_ICON:Show(ENCMARKER.publicInfo.groupContent);
	else
		ENCMARKER.GAUGES.GROUP:Show(false);
		ENCMARKER.GROUP_CONTENT_ICON:Show(false);
	end
	
	if (g_markerFilter) then
		Tutorial_ApplyFilter(ENCMARKER, g_markerFilter);
	end
end

function ENCMARKER_API.ShowMapDetails(ENCMARKER)
	Component.FosterWidget(MAP_INSPECT, ENCMARKER.MARKER:GetBody());
	
	local ShowGroupIcon = false
	local ShowAdditionalInfo = false
	local stage = 1
	if (ENCMARKER.publicInfo) then
		if ENCMARKER.publicInfo.groupContent then
			w_MAPINSPECT.READOUTS.GROUP:GetChild("text"):SetTextKey("ENC_GROUP_TRUE")
		else
			w_MAPINSPECT.READOUTS.GROUP:GetChild("text"):SetTextKey("ENC_GROUP_FALSE")
		end
		if (ENCMARKER.publicInfo.description) then
			DESCRIPTION_TEXT:SetText(ENCMARKER.publicInfo.description);
		else
			DESCRIPTION_TEXT:SetText("");
		end
		
		if (ENCMARKER.publicInfo.gearStage) then
			w_MAPINSPECT.GAUGES.GROUP:Show(true);
			stage = ConColor.GetStage(ENCMARKER.publicInfo.gearStage)
			w_MAPINSPECT.READOUTS.DIFFICULTY:GetChild("text"):SetText(ENCMARKER.publicInfo.gearStage)
			
			ShowAdditionalInfo = true
		end
		
		ShowGroupIcon = ENCMARKER.publicInfo.groupContent
	else
		DESCRIPTION_TEXT:SetText("");
	end
	
	--override description if one is set
	if(ENCMARKER.markerInfo.Description and unicode.len(ENCMARKER.markerInfo.Description)>0) then
		DESCRIPTION_TEXT:SetText(ENCMARKER.markerInfo.Description);
	end

	for i = 1, #w_MAPINSPECT.GAUGES.RIGHT do
		if (i <= stage) then
			w_MAPINSPECT.GAUGES.RIGHT[i]:SetParam("tint", ConColor.GetStageColor(i));
			w_MAPINSPECT.GAUGES.RIGHT[i]:SetParam("alpha", 1);
		else
			w_MAPINSPECT.GAUGES.RIGHT[i]:SetParam("tint", "#FFFFFF");
			w_MAPINSPECT.GAUGES.RIGHT[i]:SetParam("alpha", 0.2);
		end
	end
	if stage >= 1 then
		w_MAPINSPECT.GAUGES.LEFT:SetParam("tint", ConColor.GetStageColor(stage));
		w_MAPINSPECT.GAUGES.LEFT:SetParam("alpha", 1);
	else
		w_MAPINSPECT.GAUGES.LEFT:SetParam("tint","#FFFFFF");
		w_MAPINSPECT.GAUGES.LEFT:SetParam("alpha", 0.2);
	end
		
	if (ENCMARKER.markerInfo.ToolTip) then
		w_MAPINSPECT.READOUTS.NAME:SetText(ENCMARKER.markerInfo.ToolTip);
	else
		w_MAPINSPECT.READOUTS.NAME:SetText("");
	end
	
	local color;
	local hud_priority = 2;
	if (ENCMARKER.personal) then
		hud_priority = math.max(3.5, hud_priority);
	end
	
	if (ENCMARKER.markerInfo.icon_id) then
		w_MAPINSPECT.ICON:SetIcon(ENCMARKER.markerInfo.icon_id);
		color = ENCMARKER.markerInfo.icon_tint;
	else
		w_MAPINSPECT.ICON:SetTexture("icons", "alert");
		color = Component.LookupColor("DynamicEvent");
	end
	w_MAPINSPECT.ICON:SetParam("tint", color);
	w_MAPINSPECT.ICON:SetParam("shadow", 0.25);
	
	
	w_MAPINSPECT.GROUP_CONTENT_ICON:Show(ShowGroupIcon);
	w_MAPINSPECT.READOUTS.DIFFICULTY:Show(ShowAdditionalInfo)
	w_MAPINSPECT.READOUTS.GROUP:Show(ShowAdditionalInfo)
	
	MAP_INSPECT:Show(true);
end

function ENCMARKER_API.ActivateWaypoint(ENCMARKER, active)
	if (ENCMARKER.active ~= active) then
		ENCMARKER.active = active;
		ENCMARKER.MARKER:ShowOnHud(active);
		ENCMARKER.MARKER:Ping();
		if (active) then
			ENCMARKER.MARKER:SetRadarEdgeMode(MapMarker.EDGE_ALWAYS);
			ENCMARKER.MARKER:SetContextNodes( { ENCMARKER.CONTEXT_COMMANDS.DECLINE } );
			ENCMARKER.MARKER:ShowTrail(ENCMARKER.markerInfo.showNavigation);
		else
			ENCMARKER.MARKER:SetRadarEdgeMode(MapMarker.EDGE_NONE);
			ENCMARKER.MARKER:SetContextNodes( nil );
		end
	end
end

-- ----
-- World Map Detail
-- ----
function MapInspect_Create()
	local WIDGET = MAP_INSPECT:GetChild("detail")
	w_MAPINSPECT = {
		WIDGET = WIDGET,
		ICON = MultiArt.Create(WIDGET:GetChild("icon_group")),
		GAUGES = {
			GROUP = WIDGET:GetChild("gauges"),
			LEFT = WIDGET:GetChild("gauges.left"),
			RIGHT = {
				WIDGET:GetChild("gauges.right.1"),
				WIDGET:GetChild("gauges.right.2"),
				WIDGET:GetChild("gauges.right.3"),
				WIDGET:GetChild("gauges.right.4"),
				WIDGET:GetChild("gauges.right.5"),
			},
		},
		READOUTS ={
			NAME = MAP_INSPECT:GetChild("readouts.name"),
			DIFFICULTY = MAP_INSPECT:GetChild("readouts.difficulty"),
			GROUP = MAP_INSPECT:GetChild("readouts.group"),
		},
		GROUP_CONTENT_ICON = WIDGET:GetChild("group_icon"),
	}
	
	w_MAPINSPECT.READOUTS.DIFFICULTY:GetChild("type"):SetTextKey("ENC_DIFFICULTY")
	w_MAPINSPECT.READOUTS.GROUP:GetChild("type"):SetTextKey("ENC_GROUP")
	
	local diff_bounds = w_MAPINSPECT.READOUTS.DIFFICULTY:GetChild("type"):GetTextDims()
	local group_bounds = w_MAPINSPECT.READOUTS.GROUP:GetChild("type"):GetTextDims()
	w_MAPINSPECT.READOUTS.DIFFICULTY:GetChild("text"):SetDims("left:".. diff_bounds.width)
	w_MAPINSPECT.READOUTS.GROUP:GetChild("text"):SetDims("left:".. group_bounds.width)
end


-- for Scripted Tutorial

function OnTutorialFilterMarkers(args)
	local filter = {max_stage=10, show_group=false};
	local filter_type = args.val;
	if (filter_type == "none") then
		-- show nothing
		filter.max_stage = -1;
	elseif (filter_type == "newb_lgv_thumper") then
		-- show stage 1 non-group Crashed LGV and Crashed Thumpers
		filter.max_stage = 1;
		filter.markerType_whitelist = {
			["24"] = true,	-- crashed LGV
			["25"] = true,	-- crashed thumper
			["104"] = true, -- copa mountain base ares encounter.
		};
	elseif (filter_type == "newb_chosen") then
		-- Show Stage1/non-group Chosen Executioners and Chosen Drop Pods
		filter.max_stage = 1;
		filter.markerType_whitelist = {
			["32"] = true,	-- Encounter - Generic Chosen
			["33"] = true,	-- Chosen Drop Pod
			["55"] = true,	-- chosen Strike Team
		};
	elseif (filter_type == "solo_stage_2") then
		filter.max_stage = 2;
	else
		filter = nil;
	end
	
	g_markerFilter = filter;
	
	for _, ENCMARKER in pairs(o_ENCMARKERS) do
		Tutorial_ApplyFilter(ENCMARKER, g_markerFilter);
	end
end

function Tutorial_ApplyFilter(ENCMARKER, filter)
	local show = true;
	if (filter) then
		local info = ENCMARKER.publicInfo;
		if (not info or not info.gearStage) then
			return;
		end
		show = (info.gearStage <= filter.max_stage);
		if (show and not filter.show_group and info.groupContent) then
			show = false;
		end
		if (show and filter.markerType_whitelist and not filter.markerType_whitelist[tostring(ENCMARKER.markerInfo.markerType)]) then
			show = false;
		end
	end
	ENCMARKER.MARKER:ShowOnWorldMap(show, MapMarker.ZOOM_OBJECTIVE_MIN, MapMarker.ZOOM_OBJECTIVE_MAX);
end

function IsEventMarker(markerType)
	if c_EventMarkers[markerType] then
		return true
	else
		return false
	end
end

function IsGlobalEventActive()
	return g_LiveEventActive
end
