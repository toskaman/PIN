
--
-- MissionManager
--   by: John Su
--

require "unicode";
require "math";
require "lib/lib_MapMarker";

-- CONSTANTS
local MAP_INFO = Component.GetWidget("MAP_INFO");
local INFO_MISSION_NAME = Component.GetWidget("mission_name");
local INFO_OBJ_NAME = Component.GetWidget("objective_name");
local INFO_OBJ_DESC = Component.GetWidget("objective_description");

-- VARIABLES
local d_MISSIONS = {};	-- d_MISSIONS[missionId] = {info, status, ACTIVITIES={[objectiveIdx]={MARKER}}}

local g_CampaignMissionIds = {}
local g_TutorialMissionIds = {}

-- EVENTS

function OnPlayerReady()
	UpdateMissionIds()
	-- handle existing missions
	local missionIds = Player.GetMissionIds();
	for i,missionId in ipairs(missionIds) do
		local missionDat = Player.GetMissionInfo(missionId);
		OnMissionStatusUpdate({missionId=missionId, status=missionDat.status});
	end
end

function OnMissionStatusUpdate(arg)
	-- arg = {missionId=(guid), status=(string)}
	local info = Player.GetMissionInfo(arg.missionId);
	if (not info) then
		error("invalid mission id: "..tostring(arg.missionId));
	end
	
	local want_this = (not info.isAchievement and (arg.status == "engaged"));
	local MISSION = MISSION_Find(arg.missionId);
	
	if (not want_this and MISSION) then
		-- remove entry
		MISSION:Destroy();
	elseif (want_this and not MISSION) then
		-- add entry
		MISSION = MISSION_Init(arg.missionId);
		-- update objectives
		for obj_idx, obj in ipairs(info.objectives) do
			OnMissionObjectiveUpdate({
				missionId = arg.missionId,
				objectiveIdx = obj_idx,
				completed = obj.completed,
				name = obj.name,
			});
		end
	elseif (want_this and MISSION) then
		MISSION.info = info;
		for obj_idx, obj in ipairs(info.objectives) do
			OnMissionObjectiveUpdate({
				missionId = arg.missionId,
				objectiveIdx = obj_idx,
				completed = obj.completed,
				name = obj.name,
			});
		end
	end
end

function OnMissionObjectiveUpdate(arg)
	-- args = { missionId=(GUID), objectiveIdx=(int), completed=(bool), name=(string)}
	local MISSION = MISSION_Find(arg.missionId);
	if (MISSION) then
		-- update info, since the objective fields will have changed
		MISSION.info = Player.GetMissionInfo(MISSION.missionId);
		-- update the associated ACTIVITY
		local ACTIVITY = MISSION.ACTIVITIES[arg.objectiveIdx] or ACTIVITY_Init(MISSION, arg.objectiveIdx);
		ACTIVITY:Refresh();
	end 
end

function OnObjectiveWaypointUpdate(arg)
	-- args = same as OnMissionObjectiveUpdate, except fires if internal waypoint is active
	OnMissionObjectiveUpdate(arg);
end

function OnShowMissionWaypoints(args)
	local missionIdKey = tostring(args.missionId)
	if args.missionId and d_MISSIONS[missionIdKey] then
		for obj_idx,ACTIVITY in ipairs(d_MISSIONS[missionIdKey].ACTIVITIES) do
			if d_MISSIONS[missionIdKey].info.objectives[obj_idx].active then
				if (ACTIVITY.MARKER) then
					if args.show then
						ACTIVITY.MARKER:ShowOnHud(args.show);
					else
						ACTIVITY.MARKER:ShowOnHud(true);
					end
				end
			end
		end
	end
end

function OnExitZone()
	-- clear out all current missions
	for k,MISSION in pairs(d_MISSIONS) do
		MISSION:Destroy();
	end
end

function OnEnterZone()
	-- re-pull valid missions
	if Player.IsReady() then
		OnPlayerReady();
	end
end

-- FUNCTIONS

function UpdateMissionIds()
	local campaignMissions = Player.GetCampaignMissionIds();
	for i, episode in pairs(campaignMissions) do
		for j, campMission in pairs(episode.missions) do
			g_CampaignMissionIds[campMission.id] = true;
		end
	end
	local tutorialMissions = Game.GetTutorialChainInfo();
	for i, tutMission in pairs(tutorialMissions) do
		g_TutorialMissionIds[tutMission.missionId] = true;
	end
end

function StackText(TEXT_Above, TEXT_Below, padding)
	local tdims_Above = TEXT_Above:GetTextDims();
	local dims_Above = TEXT_Above:GetDims();
	local dims_Below = TEXT_Below:GetDims();
	
	dims_Below.top = dims_Above.top;
	dims_Below.top.offset = dims_Below.top.offset + tdims_Above.height + (padding or 0);
	TEXT_Below:SetDims(dims_Below);
end

-- 'MISSION' class

local MISSION_API = {};

function MISSION_Init(mission_id)
	local info = Player.GetMissionInfo(mission_id);
	
	local MISSION = {
		missionId = tostring(mission_id),
		info = info,
		status = info.status,
		ACTIVITIES = {
			-- ACTIVITIES[objectiveIdx] = ACTIVITY
		},
	};
	
	-- bind API	
	for k,v in pairs(MISSION_API) do
		MISSION[k] = v;
	end
	
	-- register
	d_MISSIONS[MISSION.missionId] = MISSION;
	
	return MISSION;
end

function MISSION_Find(mission_id)	
	return d_MISSIONS[tostring(mission_id)];
end

function MISSION_API.Destroy(MISSION)
	-- unregister
	d_MISSIONS[MISSION.missionId] = nil;
	-- remove markers
	for obj_idx, ACTIVITY in pairs(MISSION.ACTIVITIES) do
		ACTIVITY:Destroy();
	end
	-- empty members
	for k,v in pairs(MISSION) do
		MISSION[k] = nil;
	end
end


-- 'ACTIVITY' class; tied to a mission objective, and may or may not have a MapMarker
local ACTIVITY_API = {};

function ACTIVITY_Init(MISSION, objective_idx)
	local ACTIVITY = {
		MISSION = MISSION,
		objective_idx = objective_idx,
		MARKER = nil,
	};
	
	for k,v in pairs(ACTIVITY_API) do
		ACTIVITY[k] = v;
	end
	MISSION.ACTIVITIES[objective_idx] = ACTIVITY;
	
	return ACTIVITY;
end

function ACTIVITY_API.Destroy(ACTIVITY)
	local MISSION = ACTIVITY.MISSION;
	MISSION.ACTIVITIES[ACTIVITY.objective_idx] = nil;
	if (ACTIVITY.MARKER) then
		ACTIVITY.MARKER:Destroy();
	end
	
	for k,v in pairs(ACTIVITY) do
		ACTIVITY[k] = nil;
	end
end

function ACTIVITY_API.Refresh(ACTIVITY)
	local info = ACTIVITY.MISSION.info.objectives[ACTIVITY.objective_idx];
	local should_mark = info.active and info.waypoint and info.waypoint.is_in_current_zone;
	local marker_id = "mission-"..tostring(ACTIVITY.MISSION.missionId).."-"..tostring(ACTIVITY.objective_idx);
	log("SIN_TRAIL: Refresh obj="..tostring(ACTIVITY.objective_idx).." active="..tostring(info.active).." has_wp="..tostring(info.waypoint ~= nil).." in_zone="..tostring(info.waypoint and info.waypoint.is_in_current_zone).." wp_coords="..tostring(info.waypoint and (info.waypoint.x..","..info.waypoint.y..","..info.waypoint.z)));
	if (should_mark and not ACTIVITY.MARKER) then
		-- add a marker
		-- this is important: WorldMap will find you by this formula: id = "mission-%missionId-%objectiveIdx"
		ACTIVITY.MARKER = MapMarker.Create(marker_id);

		if #g_CampaignMissionIds <= 0 or #g_TutorialMissionIds <= 0 then
			UpdateMissionIds()
		end

		--notify marker and waypoint if this is a golden path mission
		for missionID,_ in pairs(g_CampaignMissionIds) do
			if isequal(missionID, ACTIVITY.MISSION.missionId) then
				ACTIVITY.MARKER:SetGoldenPath(true)
				break
			end
		end
		if ACTIVITY.MARKER.isGoldenPath == false then
			for missionID,_ in pairs(g_TutorialMissionIds) do
				if isequal(missionID, ACTIVITY.MISSION.missionId) then
					ACTIVITY.MARKER:SetGoldenPath(true)
					break
				end
			end
		end

		local pos = info.waypoint;
		
		local ICON = ACTIVITY.MARKER:GetIcon();
		if ACTIVITY.MISSION.info.web_icon_id then
			ICON:SetIcon(ACTIVITY.MISSION.info.web_icon_id);
		else
			ICON:SetTexture("icons", "mission_waypoint");
			ICON:SetParam("tint", "mission");
		end

		ACTIVITY.MARKER:SetThemeColor("sideMission");
		
		ACTIVITY.MARKER:BindToPosition({x=pos.x, y=pos.y, z=pos.z});
		ACTIVITY.MARKER:SetTitle(info.waypoint.name);
		ACTIVITY.MARKER:SetSubtitle(ACTIVITY.MISSION.info.name);

		if (not ACTIVITY.MISSION.info.isDaily) then
			ACTIVITY.MARKER:SetRadarEdgeMode(MapMarker.EDGE_CULLED);
			log("Showing "..marker_id.." on HUD");
			ACTIVITY.MARKER:ShowOnHud(true);
			ACTIVITY.MARKER:Ping();
		else
			-- remain hidden, but registered so the WorldMap can give it focus when mousing over the mission area
			ACTIVITY.MARKER:ShowOnRadar(false);
			ACTIVITY.MARKER:ShowOnWorldMap(false);
		end
		
		ACTIVITY.MARKER:AddHandler("OnGotFocus", function()
			Component.FosterWidget(MAP_INFO, ACTIVITY.MARKER:GetBody());
			
			INFO_MISSION_NAME:SetText(ACTIVITY.MISSION.info.name);
			INFO_OBJ_NAME:SetText(info.name);
			INFO_OBJ_DESC:SetText(info.description);
			
			--StackText(INFO_MISSION_NAME, INFO_OBJ_NAME, 10);
			--StackText(INFO_OBJ_NAME, INFO_OBJ_DESC, 20);
			StackText(INFO_OBJ_NAME, INFO_MISSION_NAME, 10);
			StackText(INFO_MISSION_NAME, INFO_OBJ_DESC, 20);
		end);
		
		-- PIN RECONSTRUCTION FIX (2026-09-16):
		-- info.waypoint.showTrail is set by the server via MissionObjectiveUpdated.
		-- In prod-1962 reconstruction, the server stores ShowSINTrail in ObjectiveProgress
		-- but does not transmit it in the protocol message, so the flag is always nil/false
		-- on the client. In original Firefall, showTrail was true for all story missions
		-- that had a waypoint (non-daily). Using info.waypoint as the sole condition is
		-- safe here because should_mark (line ~213) already guarantees waypoint is non-nil
		-- and is_in_current_zone is true before this code is reached.
		ACTIVITY._last_wp_pos = {x=pos.x, y=pos.y, z=pos.z};
		if (not ACTIVITY.MISSION.info.isDaily and info.waypoint) then
			log("SIN_TRAIL: New marker created, calling ShowTrail for "..marker_id);
			ACTIVITY.MARKER:ShowTrail(true, {refresh_rate=10});
		end
		
	elseif (should_mark and ACTIVITY.MARKER) then
		-- Marker already exists; only re-bind and re-assert trail if position has changed
		local pos = info.waypoint;
		local posChanged = not ACTIVITY._last_wp_pos 
			or ACTIVITY._last_wp_pos.x ~= pos.x 
			or ACTIVITY._last_wp_pos.y ~= pos.y 
			or ACTIVITY._last_wp_pos.z ~= pos.z;
		if (posChanged) then
			ACTIVITY._last_wp_pos = {x=pos.x, y=pos.y, z=pos.z};
			ACTIVITY.MARKER:BindToPosition(ACTIVITY._last_wp_pos);
			if (not ACTIVITY.MISSION.info.isDaily and info.waypoint) then
				log("SIN_TRAIL: Existing marker position updated, asserting ShowTrail for "..marker_id);
				ACTIVITY.MARKER:ShowTrail(true, {refresh_rate=10});
			end
		end

	elseif (not should_mark and ACTIVITY.MARKER) then
		-- remove the marker
		ACTIVITY.MARKER:Destroy();
		ACTIVITY.MARKER = nil;
		ACTIVITY._last_wp_pos = nil;
	end
end
