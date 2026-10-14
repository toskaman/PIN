
--
-- End Of Match - Stats
--

require "lib/lib_Liaison"
require "lib/lib_RowScroller"


-- ------------------------------------------
-- FRAMES/WIDGETS
-- ------------------------------------------

-- PIN 2026-09-28: the widgets were never looked up (GAMEMODE_DD/TIME_DD were nil -> "attempt to index a nil value
-- (field 'GAMEMODE_DD')" in OnComponentLoad) and EOMStats.xml names the foster group "foster_container".
local FOSTER_WIDGET = Component.GetWidget("foster_container")
local GAMEMODE_DD = Component.GetWidget("gamemode_dd")
local TIME_DD = Component.GetWidget("time_dd")

MODE_ALL = 0
MODE_TDM = 1
MODE_FFA = 2
MODE_HUNTER = 3
MODE_JETBALL = 4

-- ------------------------------------------
-- CONSTANTS
-- ------------------------------------------


c_GameModeOptions = {
	{key="ALL", value=MODE_ALL},
	{key="TEAM_DEATHMATCH", value=MODE_TDM},
	{key="FREE_FOR_ALL", value=MODE_FFA},
	{key="HUNTER", value=MODE_HUNTER},
	{key="JETBALL", value=MODE_JETBALL},
}

TIME_ALL = 0
TIME_YEAR = 1
TIME_QUARTER = 2
TIME_MONTH = 3
TIME_WEEK = 4
TIME_DAY = 5

c_TimeOptions = {
	{key="ALL_TIME", value=TIME_ALL},
	{key="THIS_YEAR", value=TIME_YEAR},
	{key="THIS_QUARTER", value=TIME_QUARTER},
	{key="THIS_MONTH", value=TIME_MONTH},
	{key="THIS_WEEK", value=TIME_WEEK},
	{key="THIS_DAY", value=TIME_DAY},
}

-- ------------------------------------------
-- VARIABLES
-- ------------------------------------------
g_Stats = {}


-- ------------------------------------------
-- EVENTS
-- ------------------------------------------

function OnComponentLoad()

	local listingWidget = Component.GetWidget("listing") or RS_STATS
	if RowScroller and RowScroller.Create and listingWidget then
		RS_STATS = RowScroller.Create(listingWidget)
		RS_STATS:SetSliderMargin(25, 0)
		RS_STATS:SetSpacing(2)
		RS_STATS:UpdateSize()
	end


	GAMEMODE_DD:SetTitle(Component.LookupText("GAME_TYPE"))
	
	for _, option in ipairs(c_GameModeOptions) do
		GAMEMODE_DD:AddItem(Component.LookupText(option.key))
	end
	GAMEMODE_DD:BindEvent("OnSelect", RefreshInfo)

	TIME_DD:SetTitle(Component.LookupText("TIME"))
	for _, option in ipairs(c_TimeOptions) do
		TIME_DD:AddItem(Component.LookupText(option.key))
	end
	TIME_DD:BindEvent("OnSelect", QueryStats)


	InitializeInterface()
end

-- ------------------------------------------
-- EOM INTERFACE
-- ------------------------------------------

function OnShow(args)
	QueryStats()
end

function OnHide(args)
end

function InitializeInterface()
--[[	Liaison.BindCallTable({
		OnShow=OnShow,
		OnHide=OnHide,
	})
	Liaison.RemoteCall("EndOfMatch", "RegisterSection", 
		{
			id="STATS", 
			widget=Component.GetInfo()..":"..FOSTER_WIDGET:GetInfo(), 
			component=Component.GetInfo()
		})]]
end

-- ------------------------------------------
-- GENERAL FUNCTIONS
-- ------------------------------------------

function QueryStats()
	local mode = select(2, TIME_DD:GetSelected())
	if mode > 0 then
		mode = c_TimeOptions[mode].value
	end

	--ask for time period via web call
	g_Stats = {
		{
			gamestat = "tdm",
			gamestat_title = "Game Stat for Team Deathmatch",
			statgroups = {
				{
					header = "Header 1",
					stats = {
						{
							name = "stat1",
							value= 1
						},
						{
							name = "stat2",
							value= 12
						},
					}
				},
				{
					header = "Header 2",
					stats = {
						{
							name = "stat3",
							value= 2
						},
						{
							name = "stat4",
							value= 23
						},
						{
							name = "stat5",
							value= 234
						},
					}
				},
				{
					header = "Header 3",
					stats = {
						{
							name = "stat6",
							value= 3
						},
						{
							name = "stat7",
							value= 34
						},
						{
							name = "stat8",
							value= 345
						},
					}
				},

			},
		},
		{
			gamestat = "ffa",
			gamestat_title = "Game Stat for Free For All",
			statgroups = {
				{
					header = "Header 1",
					stats = {
						{
							name = "stat1",
							value= 4
						},
						{
							name = "stat2",
							value= 45
						},
					}
				},
				{
					header = "Header 2",
					stats = {
						{
							name = "stat3",
							value= 5
						},
						{
							name = "stat4",
							value= 56
						},
						{
							name = "stat5",
							value= 567
						},
					}
				},
				{
					header = "Header 3",
					stats = {
						{
							name = "stat6",
							value= 6
						},
						{
							name = "stat7",
							value= 67
						},
						{
							name = "stat8",
							value= 678
						},
					}
				},

			},
		},
		{
			gamestat = "hunter",
			gamestat_title = "Game Stat for Hunter",
			statgroups = {
				{
					header = "Header 1",
					stats = {
						{
							name = "stat1",
							value= 7
						},
						{
							name = "stat2",
							value= 78
						},
					}
				},
				{
					header = "Header 2",
					stats = {
						{
							name = "stat3",
							value= 8
						},
						{
							name = "stat4",
							value= 89
						},
						{
							name = "stat5",
							value= 890
						},
					}
				},

			},
		},
		{
			gamestat = "jetball",
			gamestat_title = "Game Stat for Jetball",
			statgroups = {
				{
					header = "Header 1",
					stats = {
						{
							name = "stat1",
							value= 9
						},
						{
							name = "stat2",
							value= 90
						},
					}
				},
			},
		},

	}
	RefreshInfo()

end

function RefreshInfo()

	ClearAll_StatPlates()

	local mode = select(2, GAMEMODE_DD:GetSelected())
	if mode > 0 then
		mode = c_GameModeOptions[mode].value
	end

	for _, stat in ipairs(g_Stats) do
		if mode == MODE_ALL then
			AddInfo(stat)
		elseif stat.gamestat == "tdm" and mode == MODE_TDM then
			AddInfo(stat)
		elseif stat.gamestat == "ffa" and mode == MODE_FFA then
			AddInfo(stat)
		elseif stat.gamestat == "hunter" and mode == MODE_HUNTER then
			AddInfo(stat)
		elseif stat.gamestat == "jetball" and mode == MODE_JETBALL then
			AddInfo(stat)
		end
	end
end

function AddInfo(info)

	local PLATE = StatPlate_Create()
	PLATE:SetStat(info)
end


function StatPlate_Create()
	local GROUP = Component.CreateWidget("GameStatPlate", FOSTER_CONTAINER)
	local PLATE = {
		-- Widgets
		GROUP = GROUP,
		TITLE = GROUP:GetChild("title"),
		NAME = GROUP:GetChild("title"):GetChild("text"),
		HEADERS = GROUP:GetChild("headers"),		

		selected = false,
		STATS = nil,

		-- Functions
		SetStat = StatPlate_SetStat,
		Refresh = StatPlate_Refresh,
		Destroy = StatPlate_Destroy,
	
	}


	PLATE.ROW = RS_STATS:AddRow(GROUP)
	PLATE.ROW:UpdateSize({height=PLATE.TITLE:GetBounds().height})
		
	table.insert(w_STATPLATES, PLATE)

	return PLATE
end

function StatPlate_Destroy(PLATE)
	if PLATE.ROW then
		PLATE.ROW:Remove()
	end
	Component.RemoveWidget(PLATE.GROUP)
	
	PLATE = nil
end

function StatPlate_SetStat(PLATE, info)
	--warn(tostring(info))

	PLATE.STATS = info

	PLATE:Refresh()
end

function StatPlate_Refresh(PLATE)
	--warn(tostring(PLATE.STAT))

	PLATE.NAME:SetText(PLATE.STATS.gamestat_title)

	local totalHeight = PLATE.TITLE:GetBounds().height

	for _, statgroup in ipairs(PLATE.STATS.statgroups) do
		local HEADER_GROUP = Component.CreateWidget("StatGroupPlate", PLATE.HEADERS)
		HEADER_GROUP:GetChild("header"):GetChild("text"):SetText(statgroup.header)

		local totalHeaderHeight = HEADER_GROUP:GetChild("header"):GetBounds().height
		--warn(tostring(totalHeaderHeight))

		for id, stat in ipairs(statgroup.stats) do
			local STAT = Component.CreateWidget("StatPlate", HEADER_GROUP:GetChild("stats"))
			if id % 2 == 0 then
				STAT:GetChild("stat"):GetChild("stat_background"):SetParam("tint", "112025")
			end
			STAT:GetChild("stat"):GetChild("stat_name"):SetText(stat.name)
			STAT:GetChild("stat"):GetChild("stat_value"):SetText(tostring(stat.value))

			totalHeaderHeight = totalHeaderHeight + STAT:GetChild("stat"):GetBounds().height
		end

		HEADER_GROUP:SetDims("height:"..totalHeaderHeight)
		totalHeight = totalHeight + totalHeaderHeight
	end
	--warn(tostring(totalHeight))
	PLATE.GROUP:SetDims("height:"..totalHeight)
	PLATE.ROW:UpdateSize({height=totalHeight})
	--refresh all stats

end


function ClearAll_StatPlates()
	for i=1, #w_STATPLATES do
		w_STATPLATES[i]:Destroy()
	end
	w_STATPLATES = {}
end











