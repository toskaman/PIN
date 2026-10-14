
--
-- MapMarker Handler
--   by: John Su
--
-- handles incoming requests from lib_MapMarker

--[[
	MapMarkerHandler.OnMessage(method, data)	-- pass in messages here that come from lib_MapMarker
	MapMarkerHandler.Sleep();				-- go into standby, try to release tracking frames
	MapMarkerHandler.WakeUp();				-- go into action
	MapMarkerHandler.ShowZoom(zoom);		-- show/hide markers by comparing their min/max zoom
	MapMarkerHandler.SetFilter(filter);		-- show/hide markers based on the filter function, which is run on RMARKER's.
												Can be 'nil' to show all. If function returns true, RMARKER is shown (within zoom).
												
	MapMarkerHandler.ChangeZone(zoneId);	-- update the active zone (disables/enables markers with different/matching zone ids)
	
	MapMarkerHandler.RestoreEntity(entityId)	-- rebind orphaned MapMarkers
	
	MapMarkerHandler.SetFocus(RMARKER);
	RMARKER = MapMarkerHandler.GetFocus();
	RMARKER = MapMarkerHandler.GetMarker(markerId);
	
	RMARKER:SendEvent(event, args)			-- send an event to the owning MapMarker
	RMARKER:GetBodyPath()					-- get foreign body path
	bool = RMARKER:HasTag(tag);				-- test if a remote marker has a tag (see lib_MapMarker's MapMarker.TAG_*)
	min_zoom, max_zoom = RMARKER:GetZoom()	-- gets the remote marker's min/max zoom
	
	dispatches events:
		"OnRemoteMarkerGetFocus"
		"OnRemoteMarkerLostFocus"
		"OnFocusedMarkerLost"
		"OnSelectMarkerRequest"
		"OnGotHudFocus"
		"OnLostHudFocus"
		"OnHudEdgeTrip"
		"OnDistanceTrip"
--]]

require "lib/lib_Colors";
require "lib/lib_Waypoint";
require "lib/lib_EventDispatcher";
require "lib/lib_Callback2";
require "lib/lib_Liaison";
require "unicode";

MapMarkerHandler = {};

local w_RMARKERS = {};
local w_ORPHANED_RMARKERS = {};
local RMARKER_API = {};
local DISPATCHER = EventDispatcher.Create();
local d_TrailQueue = {};	-- these trails are shown on deactivation
local g_FOCUSED_RMARKER = nil;
local g_awake = false;
local g_zoom = 0;
local g_filterFunc = nil;
local g_prominence = 10;
local g_zoneId = nil;
local g_HighlightCallbacks = {}

local DEFAULT_THEME_COLOR = Component.LookupColor("ui");

-- local functions
local CreateMapMarker;
local GetAndAssertMarker;
local SendRadarMessage;
local RemoteCall_QueryMarkers;

DISPATCHER:Delegate(MapMarkerHandler);

local MARKER_HIGHLIGHT_RECIPE = [[<Group name="Highlight" dimensions="center-x:50%; center-y:50%; width:105; height:105" style="visible:false">
									<Animation id="highlight" name="highlight" dimensions="dock:fill" mesh="rotater" style="texture:map_highlight; alpha:1; exposure:1.0;"/>
								</Group>]]

function MapMarkerHandler.PingMarker(RMARKER, repetitions, duration, reverse, texture)		
	if (RMARKER.WAYPOINT) then
		RMARKER.WAYPOINT:Ping(RMARKER.theme_color);
	end

	-- create a short-lived Ping
	local PING_WIDGET = nil
	if texture then
		PING_WIDGET = Component.CreateWidget('<StillArt dimensions="center-x:50%; center-y:50%; width:0; height:0" style="texture:' .. texture .. '; exposure:1.0"/>', RMARKER.TFRAME);
	else
		PING_WIDGET = Component.CreateWidget('<Arc dimensions="center-x:50%; center-y:50%; width:0; height:0" style="texture:gradients; region:white_up; thickness:16; tessellation:32; start-angle:0; end-angle:360 exposure:1.0"/>', RMARKER.TFRAME);
	end

	Component.FosterWidget(PING_WIDGET, RMARKER.ICON_PATH);
	PING_WIDGET:SetParam("tint", RMARKER.theme_color or "ui");
	local repetitions = repetitions or 1;
	local dur = duration or 1;
	for i=1, repetitions do
		if reverse then
			PING_WIDGET:QueueParam("alpha", .4, 0);
			PING_WIDGET:QueueMove("center-x:50%; center-y:50%; width:100%; height:100%;", 0);
			PING_WIDGET:QueueMove("center-x:_; center-y:_; width:0; height:0;", dur, 0, "ease-in");
			PING_WIDGET:QueueParam("tint", "#FFFFFF", dur*1.2, 0, "ease-in");
			PING_WIDGET:QueueParam("alpha", 0, dur, 0, "ease-in");
		else
			PING_WIDGET:QueueParam("alpha", 1, 0);
			PING_WIDGET:QueueMove("center-x:50%; center-y:50%; width:0; height:0", 0);
			PING_WIDGET:QueueMove("center-x:_; center-y:_; width:100%+32; height:100%+32;", dur, 0, "ease-in");
			PING_WIDGET:QueueParam("alpha", 0, dur, 0, "ease-in");
		end
	end
	Callback2.FireAndForget(function(W)
		if (Component.IsWidget(W)) then
			Component.RemoveWidget(W);
		end
	end, PING_WIDGET, dur * repetitions);
end

function MapMarkerHandler.HighlightMarker(RMARKER, dur)	

	local effectDelay = 0

	--create the highlight
	local HIGHLIGHT = {GROUP = Component.CreateWidget(MARKER_HIGHLIGHT_RECIPE, RMARKER.TFRAME) };
	Component.FosterWidget(HIGHLIGHT.GROUP, RMARKER.ICON_PATH);
	HIGHLIGHT.ICON = HIGHLIGHT.GROUP:GetChild("highlight");
	HIGHLIGHT.ICON:SetParam("tint", "#FFFF88")
	HIGHLIGHT.ICON:Play(0,1,3.5,true);
	HIGHLIGHT.GROUP:Show();

	--intro animation
	local introSpeed = 0.8
	local alphaMax = 0.2
	HIGHLIGHT.ICON:SetParam("alpha", 0)
	HIGHLIGHT.ICON:QueueParam("alpha", alphaMax, introSpeed, effectDelay, "ease-out")
	HIGHLIGHT.ICON:SetDims("center-x:_; center-y_; width:180%; height:180%")
	HIGHLIGHT.ICON:MoveTo("center-x:_; center-y:_; width:80%; height:80%", introSpeed, effectDelay, "ease-out")

	--ensure minimum duration
	if dur < introSpeed then
		dur = introSpeed
	end

	--outro animation
	local numBlinks = 7
	local blinkSpeed = 0.05
	local blinkOffTime = 0.08
	local blinkOnTime = 0.22
	local fadeTime = 0.2
	local outroTime = (numBlinks*(blinkSpeed + blinkOnTime + blinkOffTime)) - fadeTime - introSpeed - effectDelay
	local outroStartTime = dur
	dur = dur + outroTime 
	local alphaMin = 0.01

	HIGHLIGHT.ICON:QueueParam("alpha", alphaMax, 0, outroStartTime)
	for count = 1, numBlinks do
		HIGHLIGHT.ICON:QueueParam("alpha", alphaMin, blinkSpeed/2, blinkOnTime)
		HIGHLIGHT.ICON:QueueParam("alpha", alphaMax, blinkSpeed/2, blinkOffTime)
	end
	HIGHLIGHT.ICON:QueueParam("alpha", 0, fadeTime)

	--schedule outter highlight icon for removal
	local cb_endHighlight = Callback2.Create()
	cb_endHighlight:Bind(function(WIDGET)
							--remove the highlight
							if (Component.IsWidget(WIDGET)) then
								Component.RemoveWidget(WIDGET)
							end

							--remove the callback from the table
							for index, cb in pairs(g_HighlightCallbacks) do
								if cb == cb_endHighlight then
									g_HighlightCallbacks[index] = nil
								end
							end

							end, HIGHLIGHT.GROUP)
	cb_endHighlight:Schedule(dur)
	table.insert(g_HighlightCallbacks, cb_endHighlight)

	--create the pinging effect
	local pingSpeed = 1
	local bigPingspeed = 2
	local pingSize = 32
	local bigPingSize = 400
	local PING_WIDGET = Component.CreateWidget('<Arc dimensions="center-x:50%; center-y:50%; width:0; height:0" style="texture:gradients; region:white_up; thickness:16; tessellation:32; start-angle:0; end-angle:360 exposure:1.0"/>', RMARKER.TFRAME);
	Component.FosterWidget(PING_WIDGET, RMARKER.ICON_PATH);
	PING_WIDGET:SetParam("tint", "#FFFF88");

	--Delay the ping behavior until after the intro
	local pingDelay = effectDelay+introSpeed+0.05
	PING_WIDGET:QueueParam("alpha", 1, 0, pingDelay);
	PING_WIDGET:QueueMove("center-x:50%; center-y:50%; width:"..pingSize.."; height:"..pingSize, 0, pingDelay);

	--The first ping is big and slow
	PING_WIDGET:QueueParam("alpha", 1, 0)
	PING_WIDGET:QueueParam("alpha", 0, bigPingspeed, 0, "ease-out")
	PING_WIDGET:QueueMove("center-x:50%; center-y:50%; width:"..pingSize.."; height:"..pingSize, 0)
	PING_WIDGET:QueueMove("center-x:_; center-y:_; width:200%+"..bigPingSize.."; height:200%+"..bigPingSize, bigPingspeed, 0, "ease-out")

	--now queue the rest of the smaller pings
	local repetitions = ((dur-pingDelay-bigPingspeed)/pingSpeed);
	for i=1, repetitions do
		PING_WIDGET:QueueParam("alpha", 1, 0)
		PING_WIDGET:QueueParam("alpha", 0, pingSpeed, 0, "ease-out")
		PING_WIDGET:QueueMove("center-x:50%; center-y:50%; width:"..pingSize.."; height:"..pingSize, 0)
		PING_WIDGET:QueueMove("center-x:50%; center-y:50%; width:200%+"..pingSize.."; height:200%+"..pingSize, pingSpeed, 0, "ease-out")
	end

	--Schedule ping widget for removal
	local cb_endPing = Callback2.Create()
	cb_endPing:Bind(function(W)
							--remove the ping
							if (Component.IsWidget(W)) then
								Component.RemoveWidget(W);
							end

							--remove the callback from the table
							for index, cb in pairs(g_HighlightCallbacks) do
								if cb == cb_endPing then
									g_HighlightCallbacks[index] = nil
								end
							end

							end, PING_WIDGET)
	cb_endPing:Schedule(dur)
	table.insert(g_HighlightCallbacks, cb_endPing)
end

function MapMarkerHandler.EndHighlightMarker()
	for index, cb in pairs(g_HighlightCallbacks) do
		if cb ~= nil then
			cb:Execute()
		end
	end
end

function MapMarkerHandler.OnMessage(method, data)
	-- returns true if message was for MapMarkers
	data = jsontotable(data);
	if (method == "create_marker") then
		local RMARKER = CreateMapMarker(data);
		RMARKER:UpdateVisibility(0.2);
		
	elseif (method == "destroy_marker") then
		local RMARKER = GetAndAssertMarker(data.id);
		RMARKER:Destroy();
		
	elseif (method == "bind_marker") then
		local RMARKER = GetAndAssertMarker(data.id);
		if (data.entityId) then
			RMARKER.entityId = data.entityId;
			RMARKER.pos = nil;
			RMARKER.zoneId = nil;	-- when bound to an entity, not bound to zone
			RMARKER.ANCHOR:BindToEntity(data.entityId);
			RMARKER.ANCHOR:SetParam("translation", {x=0,y=0,z=0});
			if (RMARKER.WAYPOINT) then
				RMARKER.WAYPOINT:BindToEntity(RMARKER.entityId);
			end
			if (RMARKER.ANCHOR:GetBoundEntity()) then
				w_ORPHANED_RMARKERS[RMARKER.id] = nil;
			end
						
		elseif (data.pos) then
			RMARKER.entityId = nil;
			RMARKER.pos = data.pos;
			RMARKER.zoneId = g_zoneId;
			RMARKER.ANCHOR:BindToWorld(false);
			RMARKER.ANCHOR:SetParam("translation", data.pos);
			if (RMARKER.WAYPOINT) then
				RMARKER.WAYPOINT:BindToPosition(RMARKER.pos);
				-- set trail
				RMARKER:ShowTrail(RMARKER.show_trail);
			end
			w_ORPHANED_RMARKERS[RMARKER.id] = nil;
		else
			RMARKER.zoneId = g_zoneId;
			RMARKER.entityId = nil;
			RMARKER.pos = nil;
			RMARKER.ANCHOR:BindToWorld(true);
			w_ORPHANED_RMARKERS[RMARKER.id] = nil;
		end
		-- forward to radar
		if (RMARKER.cumulative.visibility.radar) then
			SendRadarMessage("bind_marker", data);
		end
	
	elseif (method == "set_title") then
		local RMARKER = GetAndAssertMarker(data.id);
		RMARKER.title_text = data.text;
		RMARKER.TITLE.TEXT:SetText(RMARKER.title_text);
		if (RMARKER.WAYPOINT) then
			RMARKER.WAYPOINT:SetTitle(RMARKER.title_text);
		end
		if (RMARKER.TRAIL) then
			RMARKER.TRAIL:SetTitle(RMARKER.title_text);
		end
		
	elseif (method == "set_subtitle") then
		local RMARKER = GetAndAssertMarker(data.id);
		RMARKER.subtitle_text = data.text;
		RMARKER.TITLE.SUBTEXT:SetText(RMARKER.subtitle_text or "");
		if (RMARKER.subtitle_text and RMARKER.subtitle_text ~= "") then
			RMARKER.TITLE.GROUP:SetDims("center-y:_; height:35");
			RMARKER.TITLE.TEXT:SetDims("top:0%; height:60%");
		else
			RMARKER.TITLE.GROUP:SetDims(RMARKER.TITLE.GROUP:GetInitialDims());
			RMARKER.TITLE.TEXT:SetDims(RMARKER.TITLE.TEXT:GetInitialDims());
		end
	elseif (method == "set_tags") then
		local RMARKER = GetAndAssertMarker(data.id);
		RMARKER.tags = data.tags;
		RMARKER:UpdateVisibility(.2);
		
	elseif (method == "show_worldmarker") then
		local RMARKER = GetAndAssertMarker(data.id);
		RMARKER:ShowOnMap(data.visible, data.min_zoom, data.max_zoom);
		
	elseif (method == "show_hud") then
		local RMARKER = GetAndAssertMarker(data.id);
		RMARKER:ShowOnHud(data.visible);

	elseif (method == "set_icon_anchor") then
		local RMARKER = GetAndAssertMarker(data.id)
		RMARKER:SetIconAnchor(data.visible)
		
	elseif (method == "set_hud_priority") then
		local RMARKER = GetAndAssertMarker(data.id);
		RMARKER.private.hud_priority = data.priority;
		RMARKER:RefreshHudPriority();

	elseif (method == "set_golden_path") then
		local RMARKER = GetAndAssertMarker(data.id)
		RMARKER.isGoldenPath = data.isGoldenPath
		
	elseif (method == "show_radar") then
		local RMARKER = GetAndAssertMarker(data.id);
		RMARKER:ShowOnRadar(data.visible);
		
	elseif (method == "set_radar_edge") then
		local RMARKER = GetAndAssertMarker(data.id);
		RMARKER.private.radar_edge = data.mode;
		RMARKER:RefreshRadarEdge();
		
	elseif (method == "select_marker") then
		local RMARKER = GetAndAssertMarker(data.id);
		DISPATCHER:DispatchEvent("OnSelectMarkerRequest", {RMARKER=RMARKER});
		
	elseif (method == "set_theme_color") then
		local RMARKER = GetAndAssertMarker(data.id);
		RMARKER.theme_color = data.color;
		
		if (RMARKER.TRAIL) then
			RMARKER.TRAIL:SetColor(RMARKER.theme_color);
		end
		
		-- forward to radar
		if (RMARKER.cumulative.visibility.radar) then
			SendRadarMessage("set_theme_color", data);
		end
	
	elseif (method == "set_distance_latch") then
		local RMARKER = GetAndAssertMarker(data.id);
		RMARKER.TFRAME:AddToScene("world");	-- add to the world scene so frame continues to get updates outside of map
		RMARKER.TFRAME:SetDistanceLatch(data.min or (-1), data.max or (1e15));
	
	elseif (method == "ping_marker") then
		local RMARKER = GetMarkerFromEncMarkerId(data.id) or GetAndAssertMarker(data.id)
		if RMARKER ~= nil then
			MapMarkerHandler.PingMarker(RMARKER, data.map_repetitions, data.duration, data.reverse, data.texture);	
		end	

	elseif (method == "ping_marker_type") then
		for k,RMARKER in pairs(w_RMARKERS) do
			--if unicode.find(RMARKER.id, data.id) then
			if RMARKER.markerType == data.id then
				MapMarkerHandler.PingMarker(RMARKER, data.map_repetitions, data.duration, data.reverse, data.texture)
			end
		end

	elseif (method == "highlight_marker") then
		local RMARKER = GetMarkerFromEncMarkerId(data.id)
		if RMARKER ~= nil then
			MapMarkerHandler.HighlightMarker(RMARKER, data.dur)
			if data.shouldFocus == true then
				DISPATCHER:DispatchEvent("OnSelectMarkerRequest", {RMARKER=RMARKER})
			end
		end

	elseif (method == "highlight_marker_at_loc") then
		local dataX = unicode.format("%d", data.x)
		local dataY = unicode.format("%d", data.y)
		local dataZ = unicode.format("%d", data.z)
		for k,marker in pairs(w_RMARKERS) do
			if marker.pos ~= nil then
				local x = unicode.format("%d", marker.pos.x)
				local y = unicode.format("%d", marker.pos.y)
				local z = unicode.format("%d", marker.pos.z)
				if isequal(x,dataX) and isequal(y, dataY) and isequal(z, dataZ) then
					MapMarkerHandler.HighlightMarker(marker, data.dur)
					if data.shouldFocus == true then
						DISPATCHER:DispatchEvent("OnSelectMarkerRequest", {RMARKER=marker})
					end
					break
				end
			end
		end

	elseif (method == "highlight_marker_type") then
		for k,RMARKER in pairs(w_RMARKERS) do
			--if unicode.find(RMARKER.id, data.id) then
			if RMARKER.markerType == data.id then
				MapMarkerHandler.HighlightMarker(RMARKER, data.dur)
			end
		end

	elseif (method == "end_highlight") then
		MapMarkerHandler.EndHighlightMarker()
		
	elseif (method == "show_trail") then
		local RMARKER = GetAndAssertMarker(data.id);
		RMARKER:ShowTrail(data.visible ~= false, data);
		
	elseif (method == "set_trail_color") then
		local RMARKER = GetAndAssertMarker(data.id);
		if (RMARKER.TRAIL) then
			RMARKER.TRAIL:SetColor(data.color);
		end

		-- forward to radar
		if (RMARKER.cumulative.visibility.radar) then
			SendRadarMessage("set_theme_color", data);
		end
		
	-- PROXIES (limited requests to supplement native MapMarker)
	elseif (method == "proxy_create") then
		local RMARKER = GetAndAssertMarker(data.marker_id);
		RMARKER:Proxy_Create(data);
	
	elseif (method == "proxy_destroy") then
		local RMARKER = w_RMARKERS[data.marker_id];
		if (RMARKER) then
			RMARKER:Proxy_Destroy(data.proxy_id);
		end
		
	elseif (method == "proxy_show_worldmap") then
		local RMARKER = GetAndAssertMarker(data.marker_id);
		RMARKER:Proxy_Show_WorldMap(data.proxy_id, data.show, data.min_zoom, data.max_zoom);
	
	elseif (method == "proxy_show_radar") then
		local RMARKER = GetAndAssertMarker(data.marker_id);
		RMARKER.PROXIES[data.proxy_id].visibility.radar = data.show;
		RMARKER:RefreshVisibility("radar");
		
	elseif (method == "proxy_show_hud") then
		local RMARKER = GetAndAssertMarker(data.marker_id);
		RMARKER.PROXIES[data.proxy_id].visibility.hud = data.show;
		RMARKER:RefreshVisibility("hud");
	
	elseif (method == "proxy_radar_edge") then
		local RMARKER = GetAndAssertMarker(data.marker_id);
		RMARKER.PROXIES[data.proxy_id].radar_edge = data.mode;
		RMARKER:RefreshRadarEdge();
	
	elseif (method == "proxy_hud_priority") then
		local RMARKER = GetAndAssertMarker(data.marker_id);
		RMARKER.PROXIES[data.proxy_id].hud_priority = data.priority;
		RMARKER:RefreshHudPriority();
	
	else
		return false;
	end
	
	return true;
end

function MapMarkerHandler.SetFocus(RMARKER)
	if (g_FOCUSED_RMARKER ~= RMARKER) then
		local dur = 0.2;
		if (g_FOCUSED_RMARKER) then
			g_FOCUSED_RMARKER:SendEvent("OnLostFocus");
			
			g_FOCUSED_RMARKER.TITLE.GROUP:ParamTo("alpha", 0, dur);
			g_FOCUSED_RMARKER.BODY:ParamTo("alpha", 0, dur);
		end
		g_FOCUSED_RMARKER = RMARKER;
		if (g_FOCUSED_RMARKER) then
			RMARKER:SendEvent("OnGotFocus");
			
			g_FOCUSED_RMARKER.TITLE.GROUP:ParamTo("alpha", 1, dur);
			g_FOCUSED_RMARKER.BODY:ParamTo("alpha", 1, dur);
		end
	end
end

function MapMarkerHandler.GetFocus()
	return g_FOCUSED_RMARKER;
end

function MapMarkerHandler.GetMarker(markerId)
	return w_RMARKERS[markerId];
end

function MapMarkerHandler.Sleep()
	g_awake = false;
	for k,RMARKER in pairs(w_RMARKERS) do
		RMARKER.TFRAME:Show(false);
	end
	-- execute trail queue
	for TRAIL_ID, pos in pairs(d_TrailQueue) do
		Game.ShowTrailTo(TRAIL_ID, pos.x, pos.y, pos.z);
	end
	d_TrailQueue = {};
end

function MapMarkerHandler.WakeUp()
	g_awake = true;
	local wp_delay = 0.15;
	local wp_dur = 0.2;
	
	local highlight_chain = {};
	
	for k,RMARKER in pairs(w_RMARKERS) do
		if (RMARKER.cumulative.visibility.worldmap) then
			RMARKER.TFRAME:Show(true);
			-- reclaim it from the radar
			Component.FosterWidget(RMARKER.ICON_PATH, RMARKER.ICON);
			-- animate WP_INDICATOR
			if (RMARKER.WP_INDICATOR) then
				highlight_chain[#highlight_chain+1] = RMARKER;
				RMARKER.WP_INDICATOR.GROUP:SetDims("center-x:50%; center-y:50%; width:400%; height:400%");
				RMARKER.WP_INDICATOR.GROUP:SetParam("alpha", 0);
			end
		end
	end
	
	if (#highlight_chain > 0) then
		local function highlight_next()
			local RMARKER = highlight_chain[#highlight_chain];
			if (RMARKER and RMARKER.WP_INDICATOR) then
				System.PlaySound("Play_UI_MapMarker_GetFocus");
				RMARKER.WP_INDICATOR.GROUP:MoveTo("center-x:50%; center-y:50%; width:100%; height:100%", wp_dur, 0, "ease-out");
				RMARKER.WP_INDICATOR.GROUP:ParamTo("alpha", 1, wp_dur, 0, "ease-in");
				RMARKER.WP_INDICATOR.MESH:ParamTo("alpha", 0, 0, wp_dur);
				RMARKER.WP_INDICATOR.MESH:QueueParam("alpha", 1, 0, .05);
				RMARKER.WP_INDICATOR.MESH:QueueParam("alpha", 0, 0, .05);
				RMARKER.WP_INDICATOR.MESH:QueueParam("alpha", 1, 0, .05);
				RMARKER.WP_INDICATOR.MESH:QueueParam("alpha", 0.4, .4, 0, "ease-in");
			end
			highlight_chain[#highlight_chain] = nil;
			if (#highlight_chain > 0) then
				-- queue the next in the chain
				callback(highlight_next, nil, 0.1);
			end
		end
		callback(highlight_next, nil, .15);
	end
end

function MapMarkerHandler.ShowZoom(zoom, dur)
	g_zoom = zoom;
	for k,RMARKER in pairs(w_RMARKERS) do
		RMARKER:UpdateVisibility(dur);
	end
end

function MapMarkerHandler.SetFilter(filterFunc, dur)
	g_filterFunc = filterFunc;
	assert(not filterFunc or (type(filterFunc) == "function"), "filter must be a function (or nil)")
	for k,RMARKER in pairs(w_RMARKERS) do
		RMARKER:UpdateVisibility(dur or 0.2);
	end
end

function MapMarkerHandler.SetSnapRadius(amt)
	g_prominence = amt;
	for k,RMARKER in pairs(w_RMARKERS) do
		if (RMARKER.is_visible) then
			RMARKER.TFRAME:SetParam("prominence", g_prominence);
		end
	end
end

function MapMarkerHandler.ChangeZone(zoneId)
	for k,RMARKER in pairs(w_RMARKERS) do
		RMARKER:ZoneScope(not RMARKER.zoneId or isequal(zoneId, RMARKER.zoneId));
	end
	g_zoneId = zoneId;	
end

function MapMarkerHandler.RestoreEntity(entityId)
	for k,RMARKER in pairs(w_ORPHANED_RMARKERS) do
		if (isequal(entityId, RMARKER.entityId)) then
			RMARKER.ANCHOR:BindToEntity(entityId);
			if (RMARKER.ANCHOR:GetBoundEntity()) then
				w_ORPHANED_RMARKERS[RMARKER.id] = nil;
			end
		end
	end
end

--------------------
-- MISC FUNCTIONS --
--------------------
function CreateMapMarker(data)
	local RMARKER = {
		id	= data.id,
		encounterMarkerId = data.encounterMarkerId,
		markerType = data.markerType,
		COMP = data.COMP,
		ICON_PATH = data.COMP..":"..data.ICON_PATH,
		BODY_PATH = data.COMP..":"..data.BODY_PATH,
		TFRAME = Component.CreateFrame("TrackingFrame");
		theme_color = nil,
		liaison = data.liaison,
		PROXIES = {},
		private = {
			visibility = {
				worldmap = true,
				radar = false,
				hud = false,
			},
			min_zoom = MapMarker.ZOOM_MIN,
			max_zoom = MapMarker.ZOOM_MAX,
			radar_edge = MapMarker.EDGE_NONE,
			hud_priority = 0,
		},
		cumulative = {	-- a blend of private & PROXIES
			visibility = {
				worldmap = true,
				radar = false,
				hud = false,
			},
			min_zoom = MapMarker.ZOOM_MIN,
			max_zoom = MapMarker.ZOOM_MAX,
			radar_edge = MapMarker.EDGE_NONE,
			hud_priority = 0,
		},
		tags = {},
		is_visible = false,	-- visible by means of zoom + filter
		zoneId = nil,
		zone_scoped = true,
		show_trail = false,
		set_icon_anchor = false,
		isGoldenPath = data.isGoldenPath or isequal(markerType, 449)
	};
	RMARKER.ANCHOR = RMARKER.TFRAME:GetAnchor();
	RMARKER.GROUP = Component.CreateWidget("MapMarker", RMARKER.TFRAME);
	RMARKER.ICON = RMARKER.GROUP:GetChild("icon");
	RMARKER.BODY = RMARKER.GROUP:GetChild("body");
	RMARKER.TITLE = {GROUP=RMARKER.GROUP:GetChild("title")};
	RMARKER.TITLE.TEXT = RMARKER.TITLE.GROUP:GetChild("text");	
	RMARKER.TITLE.SUBTEXT = RMARKER.TITLE.GROUP:GetChild("subtext");	
	
	if (g_awake) then
		Component.FosterWidget(RMARKER.ICON_PATH, RMARKER.ICON);
	end
	RMARKER.TFRAME:Show(g_awake and RMARKER.cumulative.visibility.worldmap);
	RMARKER.TFRAME:SetScene("map");
	
	RMARKER.TFRAME:SetParam("alpha", 0);
	RMARKER.TFRAME:SetParam("prominence", g_prominence);
	RMARKER.TFRAME:SetParam("cullalpha", 1);
	--RMARKER.TFRAME:SetScaleRamp(1,1000, .01,10);
	RMARKER.ANCHOR:LookAt("screen");
	
	RMARKER.TFRAME:BindEvent("OnGotFocus", function()
		DISPATCHER:DispatchEvent("OnRemoteMarkerGetFocus", {RMARKER=RMARKER});
	end);
	
	RMARKER.TFRAME:BindEvent("OnLostFocus", function()
		DISPATCHER:DispatchEvent("OnRemoteMarkerLostFocus", {RMARKER=RMARKER});
	end);
	
	RMARKER.ANCHOR:BindEvent("OnTargetLost", function()
		w_ORPHANED_RMARKERS[RMARKER.id] = RMARKER;
		RMARKER.ANCHOR:BindToWorld(true);
	end);
	
	RMARKER.TFRAME:BindEvent("OnDistanceTrip", function(args)
		RMARKER:SendEvent("OnDistanceTrip", args);
	end);
	
	if (w_RMARKERS[RMARKER.id]) then
		error("conflicting claims for map marker id '"..RMARKER.id.."', used by component '"
				..w_RMARKERS[RMARKER.id].COMP.."' and then later by '"..RMARKER.COMP.."'");
	end
	w_RMARKERS[RMARKER.id] = RMARKER;
	
	for k,v in pairs(RMARKER_API) do
		RMARKER[k] = v;
	end
	
	return RMARKER;
end

function GetAndAssertMarker(id)
	local RMARKER = w_RMARKERS[id];
	assert(RMARKER, "could not find mapmarker '"..tostring(id).."'");
	return RMARKER;
end

function GetMarkerFromEncMarkerId(id)
	for key,marker in pairs(w_RMARKERS) do
		if isequal(marker.encounterMarkerId, id) then
			return marker
		end
	end
	return nil
end

function SendRadarMessage(method, data)
	Component.PostMessage("Radar:Main", method, tostring(data));
end

function RemoteCall_QueryMarkers(component, filter_args)
	filter_args = filter_args or {};
	local response = {};

	local VISIBILITY_TESTS = {is_on_hud="hud", is_on_map="worldmap", is_on_radar="radar"};

	for k,RMARKER in pairs(w_RMARKERS) do
		local should_collect = true;
		for filter_key,vis_key in pairs(VISIBILITY_TESTS) do
			if (filter_args[filter_key] ~= nil and filter_args[filter_key] ~= RMARKER.cumulative.visibility[vis_key]) then
				should_collect = false;
				break;
			end
		end
		local myPos = RMARKER.ANCHOR:GetTransform().position;
		if (should_collect and filter_args.position and filter_args.distance) then
			local dPos = {	x=(myPos.x-filter_args.position.x),
							y=(myPos.y-filter_args.position.y) };	-- ignore z
			if ((dPos.x*dPos.x + dPos.y*dPos.y) > filter_args.distance*filter_args.distance) then
				should_collect = false;
			end
		end
		-- do collection
		if (should_collect) then
			response[#response+1] = {
				markerId = RMARKER.id,
				entityId = RMARKER.entityId,
				pos = myPos,
				tags = RMARKER.tags,
			};
		end
	end

	Liaison.RemoteCall(component, "_OnResponse_QueryMarkers", response);
end
Liaison.BindCall("MapMarker_QueryMarkers", RemoteCall_QueryMarkers);

------------------------
-- R(EMOTE)MARKER API --
------------------------

function RMARKER_API.Destroy(RMARKER)
	if (g_FOCUSED_RMARKER == RMARKER) then
		DISPATCHER:DispatchEvent("OnFocusedMarkerLost", {RMARKER=RMARKER});
	end
	
	-- notify proxies
	for k,PROXY in pairs(RMARKER.PROXIES) do
		Component.PostMessage(PROXY.liaison, "lib_MapMarkerProxy_Event", tostring({
			event = "OnMarkerLost",
			id = PROXY.id,
		}));
	end
	
	-- destroy Trail
	if (RMARKER.TRAIL) then
		RMARKER.TRAIL:Destroy();
	end
	
	if (RMARKER.cumulative.visibility.radar) then
		SendRadarMessage("destroy_marker", {id=RMARKER.id} );
	end
	if (RMARKER.WAYPOINT) then
		RMARKER.WAYPOINT:Destroy();
		
		if RMARKER.WP_INDICATOR then
			Component.RemoveWidget(RMARKER.WP_INDICATOR.GROUP);
		end
		RMARKER.WP_INDICATOR = nil;
	end

	-- remove from lookup
	w_RMARKERS[RMARKER.id] = nil;
	w_ORPHANED_RMARKERS[RMARKER.id] = nil;
	
	Component.RemoveWidget(RMARKER.GROUP);
	Component.RemoveFrame(RMARKER.TFRAME);
	
	for k,v in pairs(RMARKER) do
		RMARKER[k] = nil;
	end
end

function RMARKER_API.ZoneScope(RMARKER, zone_scoped)
	if (zone_scoped ~= RMARKER.zone_scoped) then
		RMARKER.zone_scoped = zone_scoped;
		if (zone_scoped) then
			RMARKER:SendEvent("OnScopedIn");
		else
			RMARKER:SendEvent("OnScopedOut");
		end
		RMARKER:RefreshVisibility("worldmap");
		RMARKER:RefreshVisibility("radar");
		RMARKER:RefreshVisibility("hud");
	end
end

function RMARKER_API.ShowOnMap(RMARKER, show, min_zoom, max_zoom)
	RMARKER.private.visibility.worldmap = show;
	RMARKER.private.min_zoom = min_zoom or RMARKER.private.min_zoom;
	RMARKER.private.max_zoom = max_zoom or RMARKER.private.max_zoom;
	-- update visibility
	RMARKER:RefreshVisibility("worldmap");
	RMARKER:RefreshZoom();
end

function RMARKER_API.ShowOnRadar(RMARKER, show)
	RMARKER.private.visibility.radar = show;
	-- update visibility
	RMARKER:RefreshVisibility("radar");
end

function RMARKER_API.ShowOnHud(RMARKER, show)
	RMARKER.private.visibility.hud = show;
	-- update visibility
	RMARKER:RefreshVisibility("hud");
end

function RMARKER_API.SetIconAnchor(RMARKER, show)
	RMARKER.set_icon_anchor = show
	-- update visiblity
	RMARKER:RefreshVisibility("hud");
end

function RMARKER_API.UpdateVisibility(RMARKER, dur)
	local is_visible = (g_zoom >= RMARKER.cumulative.min_zoom and g_zoom <= RMARKER.cumulative.max_zoom and
						(not g_filterFunc or g_filterFunc(RMARKER)));
	if (is_visible ~= RMARKER.is_visible) then
		RMARKER.is_visible = is_visible;
		if (is_visible) then
			RMARKER.TFRAME:SetFocalMode("frame_relative");
			RMARKER.TFRAME:ParamTo("alpha", 1, dur);
			RMARKER.TFRAME:ParamTo("prominence", g_prominence, dur);
		else
			RMARKER.TFRAME:SetFocalMode("none");
			RMARKER.TFRAME:ParamTo("alpha", 0, dur);
			RMARKER.TFRAME:ParamTo("prominence", 0, dur);
		end
	end
end

function RMARKER_API.GetBodyPath(RMARKER)
	return RMARKER.BODY_PATH;
end

function RMARKER_API.HasTag(RMARKER, tag)
	return RMARKER.tags[tag];
end

function RMARKER_API.SendEvent(RMARKER, event, args)
	Component.PostMessage(RMARKER.liaison, "lib_MapMarker_Event", tostring({
		id = RMARKER.id,
		event = event,
		args = args,
	}));
	-- forward to proxies
	for k,PROXY in pairs(RMARKER.PROXIES) do
		Component.PostMessage(PROXY.liaison, "lib_MapMarkerProxy_Event", tostring({
			id = PROXY.id,
			event = event,
			args = args,
		}));
	end
end

function RMARKER_API.ShowTrail(RMARKER, visible, args)
	log("SIN_TRAIL: RMARKER_API.ShowTrail marker="..tostring(RMARKER.id).." visible="..tostring(visible).." refresh_rate="..tostring(args and args.refresh_rate));
	RMARKER.show_trail = visible;
	if (visible) then
		if (not RMARKER.TRAIL) then
			RMARKER.TRAIL = Create_Trail(RMARKER);
		end
		
		-- if there is position, set it
		RMARKER.TRAIL:UpdateGoal();
		args = args or {};
		RMARKER.TRAIL:Show(visible, args.refresh_rate, args.display_dur);
	elseif (RMARKER.TRAIL) then
		-- destroy Trail
		RMARKER.TRAIL:Show(false);
		if (RMARKER.TRAIL) then
			RMARKER.TRAIL:Destroy();
		end
	end
end

function RMARKER_API.SetTrailColor(RMARKER, color)
	if (visible) and RMARKER.TRAIL then
		RMARKER.TRAIL:SetColor(color)
	end
end

---------------------
-- RMARKER PROXIES --
---------------------

function RMARKER_API.Proxy_Create(RMARKER, data)
	local PROXY = {
		id = data.proxy_id,
		COMP = data.COMP,
		liaison = data.liaison,
		visibility = {
			worldmap = false,
			radar = false,
			hud = false,
		},
		min_zoom = MapMarker.ZOOM_MAX,	-- min = max; intentional
		max_zoom = MapMarker.ZOOM_MIN,	-- max = min; intentional
		hud_priority = 0,
		radar_edge = MapMarker.EDGE_NONE,
	}
	assert(not RMARKER.PROXIES[data.proxy_id]);
	RMARKER.PROXIES[data.proxy_id] = PROXY;
end

function RMARKER_API.Proxy_Destroy(RMARKER, id)
	RMARKER.PROXIES[id] = nil;
	-- refresh
	RMARKER:RefreshVisibility("worldmap");
	RMARKER:RefreshVisibility("radar");
	RMARKER:RefreshVisibility("hud");
	RMARKER:RefreshHudPriority();
	RMARKER:RefreshZoom();
	RMARKER:RefreshRadarEdge();
end

function RMARKER_API.Proxy_Show_WorldMap(RMARKER, id, show, min_zoom, max_zoom)
	local PROXY = RMARKER.PROXIES[id];
	assert(PROXY);
	PROXY.visibility.worldmap = show;
	PROXY.min_zoom = min_zoom or PROXY.min_zoom;
	PROXY.max_zoom = max_zoom or PROXY.max_zoom;
	-- refresh
	RMARKER:RefreshVisibility("worldmap");
	RMARKER:RefreshZoom();
end

function RMARKER_API.RefreshVisibility(RMARKER, area)
	local showMe = RMARKER.private.visibility[area] ~= nil and RMARKER.private.visibility[area] ~= false and RMARKER.zone_scoped ~= nil and RMARKER.zone_scoped ~= false
	if (not showMe and RMARKER.zone_scoped) then
		for k,PROXY in pairs(RMARKER.PROXIES) do
			if (PROXY.visibility[area]) then
				showMe = true;
				break;
			end
		end
	end
	if (showMe ~= RMARKER.cumulative.visibility[area]) then
		RMARKER.cumulative.visibility[area] = showMe;
		if (area == "worldmap") then
			RMARKER.TFRAME:Show(g_awake and showMe);
			if (g_awake and showMe) then
				-- reclaim it from the radar, if it was taken
				Component.FosterWidget(RMARKER.ICON_PATH, RMARKER.ICON);
			end
		elseif (area == "radar") then
			if (showMe) then
				SendRadarMessage("create_marker", {
					id			= RMARKER.id,
					COMP		= RMARKER.COMP,
					ICON_PATH	= RMARKER.ICON_PATH,	
					entityId	= RMARKER.entityId,
					pos			= RMARKER.pos
				});
				if (RMARKER.theme_color) then
					SendRadarMessage("set_theme_color", {id=RMARKER.id, color = RMARKER.theme_color});
				end
				if (RMARKER.cumulative.radar_edge ~= MapMarker.EDGE_NONE) then
					SendRadarMessage("set_edge", {id=RMARKER.id, mode=RMARKER.cumulative.radar_edge} );
				end
			else
				SendRadarMessage("destroy_marker", {id=RMARKER.id} );
			end
		elseif (area == "hud") then
			if (showMe) then
				RMARKER.WAYPOINT = Waypoint.Create();
				RMARKER.WAYPOINT:GetIcon():SetTarget(RMARKER.ICON_PATH);
				RMARKER.WAYPOINT:SetMapMarkerId(RMARKER.id)
				RMARKER.WAYPOINT:SetTitle(RMARKER.title_text);
				RMARKER.WAYPOINT:SetBody(RMARKER.subtitle_text);
				if (RMARKER.pos) then
					RMARKER.WAYPOINT:BindToPosition(RMARKER.pos);
				elseif (RMARKER.entityId) then
					RMARKER.WAYPOINT:BindToEntity(RMARKER.entityId);
				end
				if (RMARKER.TRAIL) then
					RMARKER.TRAIL:UpdateWaypoint();
				end

				-- set color
				if isequal(RMARKER.markerType, 449) then
					RMARKER.WAYPOINT:SetThemeColor(mission)
					RMARKER.isGoldenPath = true
				elseif (RMARKER.theme_color) then
					RMARKER.WAYPOINT:SetThemeColor(RMARKER.theme_color)
				end
				
				RMARKER.WAYPOINT:SetPriority(RMARKER.cumulative.hud_priority);
				RMARKER.WAYPOINT:SetGoldenPath(RMARKER.isGoldenPath)
				RMARKER.WAYPOINT:SetIconAnchor(RMARKER.set_icon_anchor)
				
				-- forward waypoint events
				RMARKER.WAYPOINT:AddHandler("OnGotFocus", function(args)
					RMARKER:SendEvent("OnGotHudFocus", args);
				end);
				RMARKER.WAYPOINT:AddHandler("OnLostFocus", function(args)
					RMARKER:SendEvent("OnLostHudFocus", args);
				end);
				RMARKER.WAYPOINT:AddHandler("OnEdgeTrip", function(args)
					RMARKER:SendEvent("OnHudEdgeTrip", args);
				end);
				
				-- create WaypointIndicator
				RMARKER.WP_INDICATOR = {GROUP=Component.CreateWidget("WaypointIndicator", RMARKER.ICON)};
				RMARKER.WP_INDICATOR.MESH = RMARKER.WP_INDICATOR.GROUP:GetChild("mesh");
				RMARKER.WP_INDICATOR.MESH:Play(1,0, 4, true);
				RMARKER.ICON:MoveTo("center-x:50%; center-y:50%; width:30; height:30", 0.2);
				
			else
				
				RMARKER.WAYPOINT:Destroy();
				RMARKER.WAYPOINT = nil;
				
				RMARKER.ICON:MoveTo(RMARKER.ICON:GetInitialDims(), 0.2);
				Component.RemoveWidget(RMARKER.WP_INDICATOR.GROUP);
				RMARKER.WP_INDICATOR = nil;
				
				RMARKER:ShowTrail(false);
			end
		end
	end
end

function RMARKER_API.RefreshZoom(RMARKER)
	local min_zoom = RMARKER.private.min_zoom;
	local max_zoom = RMARKER.private.max_zoom;
	for k,PROXY in pairs(RMARKER.PROXIES) do
		min_zoom = math.min(min_zoom, PROXY.min_zoom);
		max_zoom = math.max(max_zoom, PROXY.max_zoom);
	end
	if (min_zoom ~= RMARKER.cumulative.min_zoom or
		max_zoom ~= RMARKER.cumulative.max_zoom) then
		RMARKER.cumulative.min_zoom = min_zoom;
		RMARKER.cumulative.max_zoom = max_zoom;
		
		-- update worldmap scope
		RMARKER:UpdateVisibility(0.2);
	end
end

function RMARKER_API.RefreshRadarEdge(RMARKER)
	local radar_edge = RMARKER.private.radar_edge or MapMarker.EDGE_NONE
	for k,PROXY in pairs(RMARKER.PROXIES) do
		radar_edge = math.max(radar_edge, PROXY.radar_edge);
	end
	if (radar_edge ~= RMARKER.cumulative.radar_edge) then
		RMARKER.cumulative.radar_edge = radar_edge;
		
		if (RMARKER.cumulative.visibility.radar) then
			SendRadarMessage("set_edge", {
				id=RMARKER.id,
				mode=RMARKER.cumulative.radar_edge
			});
		end
	end
end

function RMARKER_API.RefreshHudPriority(RMARKER)
	local hud_priority = RMARKER.private.hud_priority;
	for k,PROXY in pairs(RMARKER.PROXIES) do
		hud_priority = math.max(hud_priority, PROXY.hud_priority);
	end
	if (hud_priority ~= RMARKER.cumulative.hud_priority) then
		RMARKER.cumulative.hud_priority = hud_priority;
		
		if (RMARKER.WAYPOINT) then
			RMARKER.WAYPOINT:SetPriority(RMARKER.cumulative.hud_priority);
		end
	end
end

------------
-- TRAILS --
------------

local TRAIL_API = {};
local TRAIL_METATABLE = {
	__index = function(t,key) return TRAIL_API[key] end,
}

function Create_Trail(RMARKER)
	local handle = Game.GetFreeTrailHandle();
	log("SIN_TRAIL: Create_Trail marker="..tostring(RMARKER.id)..", handle="..tostring(handle));
	local TRAIL = {
		RMARKER = RMARKER,
		trail_id = handle,
		refresh_rate = 15,
		display_dur = 0,
		CB2_Destroy = Callback2.Create(),
		CB2_UpdateGoal = Callback2.Create(),
	};
	setmetatable(TRAIL, TRAIL_METATABLE)
	
	TRAIL.CB2_Destroy:Bind(TRAIL_API.Destroy, TRAIL);
	TRAIL.CB2_UpdateGoal:Bind(TRAIL_API.UpdateGoal, TRAIL);
	
	-- inherit RMARKER properties
	if (RMARKER.theme_color ~= nil and TRAIL.trail_id ~= nil and TRAIL.trail_id ~= 0) then
		TRAIL:SetColor(RMARKER.theme_color);
	end
	if (TRAIL.trail_id ~= nil and TRAIL.trail_id ~= 0) then
		TRAIL:UpdateWaypoint();
		TRAIL:SetTitle(RMARKER.title_text);
	end
	
	return TRAIL;
end

function TRAIL_API.Destroy(TRAIL)
	TRAIL.RMARKER.TRAIL = nil;
	d_TrailQueue[TRAIL.trail_id] = nil;
	if (TRAIL.trail_id and TRAIL.trail_id ~= 0) then
		Game.ClearTrail(TRAIL.trail_id);
	end
	
	TRAIL.CB2_Destroy:Release();
	TRAIL.CB2_UpdateGoal:Release();
	
	for k,v in pairs(TRAIL) do
		TRAIL[k] = nil;
	end
end

function TRAIL_API.SetColor(TRAIL, color)
	local color = Colors.sRGBtoLinear(color)
	if (TRAIL.trail_id and TRAIL.trail_id ~= 0) then
		Game.SetTrailColor(TRAIL.trail_id, color.r, color.g, color.b);
	end
end

function TRAIL_API.SetTitle(TRAIL, text)
	if (TRAIL.trail_id and TRAIL.trail_id ~= 0) then
		Game.SetTrailTitle(TRAIL.trail_id, text);
	end
end

function TRAIL_API.UpdateGoal(TRAIL)
	local RMARKER = TRAIL.RMARKER;
	if (not TRAIL.trail_id or TRAIL.trail_id == 0) then
		TRAIL.trail_id = Game.GetFreeTrailHandle();
		log("SIN_TRAIL: UpdateGoal reacquired trail handle="..tostring(TRAIL.trail_id));
		if (TRAIL.trail_id ~= nil and TRAIL.trail_id ~= 0) then
			if (RMARKER.theme_color ~= nil) then
				TRAIL:SetColor(RMARKER.theme_color);
			end
			TRAIL:UpdateWaypoint();
			TRAIL:SetTitle(RMARKER.title_text);
			if (TRAIL.refresh_rate) then
				Game.SetTrailRefreshRate(TRAIL.trail_id, TRAIL.refresh_rate);
			end
		end
	end

	if (RMARKER.pos ~= nil or RMARKER.entityId ~= nil) then
		local trailTarget;
		if (RMARKER.entityId) then
			trailTarget = Game.GetTargetBounds(RMARKER.entityId);
			TRAIL.CB2_UpdateGoal:Reschedule(5);	-- update position once every 5 seconds
		elseif (RMARKER.pos) then
			trailTarget = RMARKER.pos;
			TRAIL.CB2_UpdateGoal:Cancel();
		end
		
		if (trailTarget) then
			log("SIN_TRAIL: UpdateGoal target=("..tostring(trailTarget.x)..","..tostring(trailTarget.y)..","..tostring(trailTarget.z)..") trail_id="..tostring(TRAIL.trail_id));
			if (TRAIL.trail_id and TRAIL.trail_id ~= 0) then
				if (Game.IsWorldMapVisible()) then
					-- queue for later, when we can actually see it
					d_TrailQueue[TRAIL.trail_id] = trailTarget;
				else
					Game.ShowTrailTo(TRAIL.trail_id, trailTarget.x, trailTarget.y, trailTarget.z, false);
				end
			else
				log("SIN_TRAIL: trail_id is 0/nil, rescheduling UpdateGoal retry in 1s");
				TRAIL.CB2_UpdateGoal:Reschedule(1);
			end
		end
	end
end

function TRAIL_API.UpdateWaypoint(TRAIL)
	local RMARKER = TRAIL.RMARKER;
	if (RMARKER.WAYPOINT and TRAIL.trail_id and TRAIL.trail_id ~= 0) then
		Liaison.RemoteCall("Waypoints", "OnLiaisonMessage", "set_trail_id", {id=RMARKER.WAYPOINT.id, trailID=TRAIL.trail_id});
	end
end

function TRAIL_API.Show(TRAIL, visible, refresh_rate, display_dur)
	log("SIN_TRAIL: TRAIL_API.Show trail_id="..tostring(TRAIL.trail_id).." visible="..tostring(visible).." refresh_rate="..tostring(refresh_rate));
	TRAIL.CB2_Destroy:Cancel();
	if (visible) then
		if (display_dur) then
			refresh_rate = refresh_rate or 5;
			TRAIL.CB2_Destroy:Reschedule(display_dur);
		end
		if (refresh_rate) then
			TRAIL.refresh_rate = refresh_rate;
		end
		if (TRAIL.trail_id and TRAIL.trail_id ~= 0) then
			Game.SetTrailRefreshRate(TRAIL.trail_id, TRAIL.refresh_rate or 0);
		end
	else
		if (TRAIL.trail_id and TRAIL.trail_id ~= 0) then
			Game.SetTrailRefreshRate(TRAIL.trail_id, 0);
		end
	end
end
