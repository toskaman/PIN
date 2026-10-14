
--
-- Activities
--

--[[ Interface through Liaison Remote calls:
	
	--Register a panel to show in nav panel
	RegisterPanel({
		id, - unique id
		component, - name of the component
		foster, - string used to foster panel
		title, - name shown in nav bar
		sort_order, - number used for nav panel sorting
		bf_updates, -optional, bool indicating this panel wants selected battelframe updates
	})

	--Shows a panel 
	ShowPanel(panelId)

	Expected panel interface. These will be called via liason remote calls
	-OnOpenPanel(id) called when panel id is selected
	-OnClosePanel(id) called when panel is closed
	-OnBattleframeSelected({id(chassisSdbId), name, web_icon, level}) Battleframe selection has changed. Only if bf_updates is true
]]

require "table"
require "unicode"
require "lib/lib_Liaison"
require "lib/lib_Debug"









-- ------------------------------------------
-- FRAMES/WIDGETS
-- ------------------------------------------

local CONTENT = Component.GetWidget("Activities")

local ACTIVITIES_GRP = Component.GetWidget("ButtonList.ActivitiesGrp")
local SUB_LIST = ACTIVITIES_GRP:GetChild("SubList")

local BF_MENU_GROUP =  Component.GetWidget("BFMenuGroup")
local BF_MENU = Component.GetWidget("battleFrameDropdownHolder")

local BF_ART = MultiArt.Create(Component.GetWidget("BFMenuGroup.SubFrameIcon"))

-- ------------------------------------------
-- CONSTANTS
-- ------------------------------------------

local c_SubAnimTime = 0.2
local c_ButtonHeight = 38
local c_SubButtonHeight = 28

-- ------------------------------------------
-- VARIABLES
-- ------------------------------------------

local g_PlayerFrames = {}
local g_ActiveFrameIndex = 0
local g_SelectedFrame = nil

local g_Panels = {}
local g_ActivePanel = nil

local g_SubBtns = {}
local g_FrameBtns = {}

-- ------------------------------------------
-- EVENTS
-- ------------------------------------------

function Act_Initialize()	



	InitializeInterface()
end

function Act_OnPlayerReady()
	UpdateFrameInfo()
	UpdateBattleFrameMenu()
	if g_SelectedFrame then
		BF_ART:SetIcon(g_SelectedFrame.web_icon)
	end
	BF_MENU:SetFocusable(false)
	--g_ActiveFrameIndex
end

function Act_Open(id)
	BF_ART:Show(true)
	BF_MENU:Show(true)
	assert(#g_Panels > 0, "No panels registered for activities!")
	--Do we have registrered panels that don't have buttons?
	if #g_Panels ~= #g_SubBtns then
		SortPanels()
		AddPanelButtons()
	end

	if not id or id == "DEFAULT" then
		id = g_Panels[1].id --default to the first(highest priority)
	end

	SelectPanel(id)
	HighlightSubButtonText(id)
	OpenActivitiesList()
end

function Act_Close()
	BF_ART:Show(false)
	BF_MENU:Show(false)

	CloseActivitiesList()
	CloseActivePanel()
end

function Act_GetPanel()
	if g_Panels[g_ActivePanel] then
		return g_Panels[g_ActivePanel].id
	end
end

function Act_GetDefaultPanel()
	if g_Panels[1] then
		return g_Panels[1].id
	end
end

-- ------------------------------------------
-- GENERAL FUNCTIONS
-- ------------------------------------------

function InitializeInterface()
	local funcTable = {
		RegisterPanel = function(args)
			local index = RegisterPanel(args)
			--if this panel is registered after we have a selected bf, notify it
			if index and g_ActiveFrameIndex and args.bf_updates then
				local frame = g_PlayerFrames[g_ActiveFrameIndex]
				local panel = g_Panels[index]
				Liaison.RemoteCall(panel.component, "OnBattleframeSelected", frame)
			end
		end,
		ShowPanel=function(id)
			--TODO: Open dashboard to activities section
			SelectPanel(id)
		end,
	}

	Liaison.BindCallTable(funcTable)
end

-- ------------------------------------------
-- SUB LIST FUNCTIONS
-- ------------------------------------------

function OpenActivitiesList()
	local bounds = ACTIVITIES_GRP:GetContentBounds()
	ACTIVITIES_GRP:MoveTo(unicode.format("top:_; left:_; right:_; height:%d", bounds.height), c_SubAnimTime)
end

function CloseActivitiesList()
	ACTIVITIES_GRP:MoveTo(unicode.format("top:_; left:_; right:_; height:%d", c_ButtonHeight), c_SubAnimTime)
end

function Act_OnSubSelect(args)
	local WIDGET = args.widget
	local id = WIDGET:GetTag()

	if id then
		SelectPanel(id)
		HighlightSubButtonText(WIDGET)
	end
end

function Act_OnSubEnter(args)
	local BUTTON = args.widget
	local bg = BUTTON:GetChild("bg")
	bg:ParamTo("alpha", 0.2, 0.1)
end

function Act_OnSubLeave(args)
	local BUTTON = args.widget
	local bg = BUTTON:GetChild("bg")
	bg:ParamTo("alpha", 0.03, 0.1)
end

function AddSubBtn(id, title)
	local GROUP = Component.CreateWidget("SubItemBtn", SUB_LIST)
	GROUP:SetDims(unicode.format("top:_; left:_; right:_; height:%d", c_SubButtonHeight))
	local bounds = SUB_LIST:GetContentBounds()
	SUB_LIST:SetDims(unicode.format("top:_; left:_; right:_; height:%d", bounds.height))

	local WIDGET = GROUP:GetChild(1)
	WIDGET:SetTag(id)

	local TEXT = WIDGET:GetChild("text")
	TEXT:SetText(title)

	table.insert(g_SubBtns, WIDGET)
end

function FindSubButton(id)
	for _, WIDGET in ipairs(g_SubBtns) do
		if WIDGET:GetTag() == id then
			return WIDGET
		end
	end

	warn("Could not find sub button with id "..tostring(id))
	return nil
end

function HighlightSubButtonText(H_BTN)
	if type(H_BTN) ~= "FocusBox" then
		local id = tostring(H_BTN)
		H_BTN = FindSubButton(id)
	end

	local id = H_BTN:GetTag()
	--highlight specified button
	local BUTTON_TEXT = H_BTN:GetChild("text")
	BUTTON_TEXT:SetTextColor("dim_blue")

	--unhighlight all others
	for _, BUTTON in ipairs(g_SubBtns) do
		if BUTTON:GetTag() ~= id then
			BUTTON_TEXT = BUTTON:GetChild("text")
			BUTTON_TEXT:SetTextColor("white")
		end
	end
end

function ClearButtons()
	for _, WIDGET in ipairs(g_SubBtns) do
		Component.RemoveWidget(WIDGET)
	end

	g_SubBtns = {}
end

--clears then adds every panel has a button
function AddPanelButtons()
	ClearButtons()
	for _, panel in ipairs(g_Panels) do
		AddSubBtn(panel.id, panel.title)
	end
end
-- ------------------------------------------
-- BATTLEFRAME FUNCTIONS
-- ------------------------------------------

function InitializeBattleFrameMenu()
	BF_BUTTON:BindEvent("OnMouseDown", ShowBattleFrameMenu)
	BF_BUTTON:BindEvent("OnMouseEnter", function() BF_ART:ParamTo("alpha",   1, 0.1) end)
	BF_BUTTON:BindEvent("OnMouseLeave", function() BF_ART:ParamTo("alpha", 0.5, 0.1) end)
end

function GetBattleframeIds()
	local bfIds = {}
	local loadouts = Player.GetLoadoutList()
	for _, loadout in ipairs(loadouts) do
		if loadout and loadout.item_types and loadout.item_types.chassis then
			table.insert(bfIds, loadout.item_types.chassis)
		end
	end

	return bfIds
end

function GetPlayerFrames()
	local ids = GetBattleframeIds()
	local tbl = {}

	for _, id in ipairs(ids) do
		local info = Game.GetItemInfoByType(id)
		local progression = Player.GetProgressionXpForFrame(id)
		local level = progression and progression.level or 0
		if info and progression then
			table.insert(tbl, {id=id, name=info.name, web_icon=info.web_icon_id, level=level or 0})
		end
	end

	table.sort(tbl, function(A, B)
		return A.name < B.name
	end)

	return tbl
end

function GetEquippedFrameIndex()
	local currentLoadout = Player.GetCurrentLoadout()
	local currentId = 0
	if currentLoadout then
		currentId = currentLoadout.items.chassis or 0
	end

	for index, frame in ipairs(g_PlayerFrames) do
		if frame.id == currentId then
			return index
		end
	end

	return 0 --may not be wearing a frame
end

function UpdateFrameInfo()
	g_PlayerFrames = GetPlayerFrames()
	local index  = GetEquippedFrameIndex()
	SetActiveBattleframe(index)
	g_SelectedFrame = g_PlayerFrames[index]
end

function SetActiveBattleframe(index)
	g_ActiveFrameIndex = index
	local frame = g_PlayerFrames[g_ActiveFrameIndex]
	if frame then
		NotifyBattleframeSelection(frame.id)
	end
end

function UpdateBattleFrameMenu()
	BF_MENU:ClearItems()
	local frames = g_PlayerFrames
	local menuIds = {}
	local selectIndex = 1

	--Add selected frame info to dropdown first
	for _,frame in pairs(frames) do
		if g_SelectedFrame and g_SelectedFrame.id == frame.id then
			BF_MENU:AddItem(frame.name.."("..tostring(frame.level)..")", "#FFFFFF", frame.web_icon)
			menuIds[selectIndex] = frame.id
			selectIndex = selectIndex + 1
		end
	end

	--Add other frames second
	for _,frame in pairs(frames) do
		if not g_SelectedFrame or g_SelectedFrame.id ~= frame.id then
			BF_MENU:AddItem(frame.name.."("..tostring(frame.level)..")", "#FFFFFF", frame.web_icon)
			menuIds[selectIndex] = frame.id
			selectIndex = selectIndex + 1
		end
	end

	BF_MENU:BindEvent("OnSelect", function() OnSelectBFDropButton(menuIds) end);

	--Don't forget the icon
	if g_SelectedFrame then
		BF_ART:SetIcon(g_SelectedFrame.web_icon)
	end
end

function OnSelectBFDropButton(menuIds)
	local selectIndex = select(2,BF_MENU:GetSelected())
	for _,frame in pairs(g_PlayerFrames) do
		if frame.id == menuIds[selectIndex] then
			g_SelectedFrame = frame
			BF_ART:SetIcon(frame.web_icon)
			UpdateBattleFrameMenu()
			NotifyBattleframeSelection(frame.id) 
		end
	end

end

-- ------------------------------------------
-- PANEL FUNCTIONS
-- ------------------------------------------

function RegisterPanel(panelInfo)
	if not (type(panelInfo) == "table" and panelInfo.id and panelInfo.title 
			and panelInfo.component and panelInfo.sortOrder and panelInfo.foster) then
		warn("Invalid panelInfo for RegisterPanel: "..tostring(panelInfo))
		return nil
	end

	table.insert(g_Panels, {
		id = panelInfo.id,
		title = panelInfo.title,
		component = panelInfo.component,
		foster = panelInfo.foster,
		sortOrder = panelInfo.sortOrder,
		bf_updates = panelInfo.bf_updates or false, --does this panel care about battleframe selection?
	})

	return #g_Panels
end


function SelectPanel(panelId)
	CloseActivePanel()

	for index, panel in ipairs(g_Panels) do
		if panel.id == panelId then
			g_ActivePanel = index
			Liaison.RemoteCall(panel.component, "OnOpenPanel", panel.id)
			Component.FosterWidget(panel.foster, CONTENT)
			break
		end
	end

	if not g_ActivePanel and panelId ~= nil then
		warn("Could not find panel with id "..tostring(panelId))
	end
end

function CloseActivePanel()
	if g_ActivePanel then
		local panel = g_Panels[g_ActivePanel]
		if panel then
			Liaison.RemoteCall(panel.component, "OnClosePanel", panel.id)
			Component.FosterWidget(panel.foster, nil)
		else
			warn("Could not close active panel, not found")
		end

		g_ActivePanel = nil
	end
end

function NotifyBattleframeSelection(bfInfo)
	for _, panel in ipairs(g_Panels) do
		if panel.bf_updates then
			Liaison.RemoteCall(panel.component, "OnBattleframeSelected", bfInfo)
		end
	end
end

function SortPanels()
	table.sort(g_Panels, function(a,b)
		if a.sortOrder == b.sortOrder then
			return a.title < b.title
		end

		return a.sortOrder < b.sortOrder
	end)
end
