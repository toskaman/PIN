
-- ------------------------------------------
-- RepairShop
--   by: Brian Blose
-- ------------------------------------------

require "unicode"
require "math"
require "table"
require "lib/lib_Wallet"
require "lib/lib_DurabilityBar"
require "lib/lib_RowScroller"

require "lib/lib_Items"
require "lib/lib_ItemCard"
require "lib/lib_Debug"
require "./PanelHelper"




Debug.EnableLogging(false)


-- ------------------------------------------
-- CONSTANTS
-- ------------------------------------------
local FRAME = Component.GetFrame("Main")
local FOSTERGROUP = Component.GetWidget("FosterGroup")
local TEMPCONTAINER = Component.GetWidget("TempContainer")
local PROMPTSECTION = Component.GetWidget("PromptSection")
local TOTALCOST = Component.GetWidget("TotalCost")
local ROWSCROLLER
local CHECKALL
local CANCEL_BUTTON
local ACCEPT_BUTTON

local SOUND_CANCEL = "Play_UI_Beep_19"

local c_InventoryGroup = "Inventory"
local c_MaxDurability = 1000
local c_GroupingHeaderHeight = 32
local c_GroupingHeaderPadding = 3

local bp_BattleframeGroup = 
	[[<Group dimensions="left:0; right:100%; top:0; height:32">
		<Group name="header" dimensions="left:1; right:100%-1; top:0; bottom:]]..c_GroupingHeaderHeight..[[" >
			<Border name="plate" dimensions="dock:fill" style="tint:#50575D" class="ButtonSolid"/>
			<Border name="border" dimensions="dock:fill" style="tint:#50575D" class="ButtonBorder"/>
			<Border name="fade" dimensions="dock:fill" style="tint:#1C2023" class="ButtonFade" style="alpha:0.8"/>

			<Group name="icon" dimensions="left:12; center-y:50%; height:75%; width:75t" />
			<Text name="label" dimensions="left:52; right:100%; height:100%" style="halign:left; valign:center; font:UbuntuBold_13; clip:true; wrap:false; bgcolor:40000000"/>
		</Group>
		<ListLayout name="itemlist" dimensions="left:0; right:100%; top:]]..c_GroupingHeaderHeight+c_GroupingHeaderPadding..[[; bottom:100%" />
	</Group>]]

local bp_ItemPlate = 
	[[<Group dimensions="left:0; right:100%; top:0; height:77">
		<StillArt name="backing" dimensions="dock:fill" style="texture:colors; region:white; tint:#111111; alpha:0.3; eatsmice:false;"/>
		<CheckBox name="check" dimensions="left:12; top:27; width:23; height:23" />
		<Group name="card" dimensions="left:51; top:7; width:64; height:64" />
		<Text name="label" dimensions="left:128; right:100%; bottom:33; height:16" style="halign:left; valign:bottom; font:UbuntuMedium_11; clip:true; wrap:false;"/>
		<Group name="pools" dimensions="left:126; top:36; height:20; width:216" />
		<Text name="cost" dimensions="left:330; right:100%-34; top:36; height:16" style="halign:right; valign:center; font:UbuntuMedium_12; clip:false; wrap:false;"/>
		<StillArt dimensions="right:100%-8; top:29; height:26; width:26;" style="texture:purchase_icons; region:ico_garage_crystite" />
	</Group>]]

-- ------------------------------------------
-- VARIABLES
-- ------------------------------------------
local g_LoadoutsDirty = true
local g_Loadouts = {}
local g_EquippedItems = {}
local d_RepairableItems = {}
local g_MyLoadoutId
local g_TotalCost = 0
local g_RepairQueue = {}
local g_IsTutorial = false
local g_encounterID

local w_Groupings = {}
local w_Items = {}

-- ------------------------------------------
-- EVENT FUNCTIONS
-- ------------------------------------------
function OnComponentLoad()
	--Register with PanelHelper
	local panel_info = {
		label_key = "REPAIR_SHOP",
		position = "right",
		mode = "twin",
	}
	PanelHelper.Register(FOSTERGROUP, panel_info)
	PanelHelper.BindEvent("open", OnOpen)
	PanelHelper.BindEvent("close", OnClose)
	Wallet.Subscribe("crystite")
	Wallet.Refresh()
	local rowscrollerWidget = Component.GetWidget("Rowscroller") or (FOSTERGROUP and FOSTERGROUP:GetChild("Rowscroller"))
	if rowscrollerWidget and RowScroller and RowScroller.Create then
		ROWSCROLLER = RowScroller.Create(rowscrollerWidget)
	end
	CHECKALL = Component.GetWidget("CheckAll")
	CHECKALL:BindEvent("OnStateChanged", function()
		local state = CHECKALL:GetCheck()
		for _, ITEM in pairs(w_Items) do
			if ITEM:IsEnabled() and ITEM:GetCheck() ~= state then
				ITEM:Check(state)
			end
		end
	end)
	
	ACCEPT_BUTTON = PROMPTSECTION:GetChild("AcceptButton")
	ACCEPT_BUTTON:Autosize()
	
	CANCEL_BUTTON = PROMPTSECTION:GetChild("CancelButton")
	CANCEL_BUTTON:Autosize()
	CANCEL_BUTTON:BindEvent("OnSubmit", function() 
		local config = {
			show_only_equippable = true,
			show_level_matched = true,
			show_categories = true,
			show_inventory = true,
			only_show_tradable = false,
			show_equipped = false,
			categories = {59,60,3736,61,3623,3625,83,3709},
		}
		Liaison.RemoteCall("Inventory", "RegenerateCards", config)
		PanelHelper.RequestPanel("Loadout") end)
end

function OnPlayerReady()
end

function OnLoadoutsChanged()
	Debug.Event(args)
	local g_LoadoutsDirty = true
end

function OnOpen(args)
	Debug.Event(args)
	CHECKALL:SetCheck(false)
	UpdateLoadouts()
	UpdateItemData()
	PopulateItemSection()
	UpdateTotalPrice()
	UpdateCheckAll(true)
	local config = {
		sort_by = "required_level",
		show_only_equippable = false,
		show_level_matched = false,
		show_categories = true,
		show_inventory = true,
		only_show_tradable = false,
		categories = {59,60,61,3623},
	}
	Component.PostMessage("InventoryContainer:main", "inventory_set_and_regen", tostring(config))
end

function OnClose(args)
	Debug.Event(args)
	for _, ITEM in pairs(w_Items) do
		ITEM:Remove()
	end
	for _, GROUPING in pairs(w_Groupings) do
		GROUPING:Remove()
	end
end

function OnTutorialStart(args)
	g_IsTutorial = true
	ACCEPT_BUTTON:Pulse()
	CANCEL_BUTTON:Enable(false)
	g_encounterID = args.encounterID
end

function OnTutorialCancellation(args)
	if g_IsTutorial == true then
		EndTutorial(false)
		Component.GenerateEvent("ON_UI_ENCOUNTER_RESPONSE", {Success=false})
	end
end

-- ------------------------------------------
-- GENERAL FUNCTIONS
-- ------------------------------------------
function EndTutorial(success)
	local didSucceed = success
	if didSucceed == nil then
		didSucceed = true
	end
	g_IsTutorial = false
	ACCEPT_BUTTON:EndPulse()
	CANCEL_BUTTON:Enable(true)
	Game.SendUIMessageToEncounter(g_encounterID, "RepairComplete", tostring({success = didSucceed}))
	Component.GenerateEvent("END_REPAIR_TUTORIAL")

end

function UpdateLoadouts()
	g_MyLoadoutId = tostring(Player.GetCurrentLoadout().id)
	if not g_LoadoutsDirty then return nil end
	g_LoadoutsDirty = false
	g_Loadouts = {}
	g_EquippedItems = {}
	local loadouts = Player.GetLoadoutList()
	for _, loadout in ipairs(loadouts) do
		local loadoutId = tostring(loadout.id)
		g_Loadouts[loadoutId] = {
			loadout = loadout,
			frameInfo = Game.GetItemInfoByType(loadout.item_types.chassis),
		}
		--get equipped guids and flag which loadout they are equipped in
		for _, tbl in pairs(loadout.modules) do
			for _, item in pairs(tbl) do
				if item.item_guid then
					g_EquippedItems[tostring(item.item_guid)] = loadoutId
				end
			end
		end
		for _, item in pairs(loadout.items) do
			if item.item_guid then
				g_EquippedItems[tostring(item.item_guid)] = loadoutId
			end
		end
	end
end

function UpdateItemData()
	d_RepairableItems = {}
	local inventory = Player.GetItemIdList("gear")
	for _, item_guid in ipairs(inventory) do
		local itemInfo = Player.GetItemInfo(item_guid)
		if itemInfo and itemInfo.durability then
			if itemInfo.durability.current < c_MaxDurability then
				local data = {}
				local guid_str = tostring(item_guid)
				d_RepairableItems[guid_str] = data
				data.itemInfo = itemInfo
				data.item_guid = item_guid
				data.guid_str = guid_str
				data.loadoutId = g_EquippedItems[guid_str] or c_InventoryGroup
				data.checked = data.loadoutId == g_MyLoadoutId
			end
		end
	end
end

function PopulateItemSection()
	local count = 0
	for guid_str, data in pairs(d_RepairableItems) do
		local GROUPING = w_Groupings[data.loadoutId]
		if not GROUPING then
			GROUPING = CreateGrouping(data.loadoutId)
			w_Groupings[data.loadoutId] = GROUPING
			count = count + 1
		end
		local ITEM = CreateItemPlate(data, GROUPING)
		w_Items[guid_str] = ITEM
	end
	for loadoutId, GROUPING in pairs(w_Groupings) do
		if loadoutId == g_MyLoadoutId then
			GROUPING.ROW:MoveTo(1)
		elseif loadoutId == c_InventoryGroup then
			GROUPING.ROW:MoveTo(count)
		end
	end
end

function RepairSelected(accepted)
	local funds = Wallet.GetFunds()
	if not accepted and g_TotalCost / funds[Wallet.CRYSTITE_ID] >= 0.25 then --prompt for confirmation if the repair is going to cost a large pct
		Wallet.PromptCurrencySpend({{type="crystite", cost=g_TotalCost}}, Component.LookupText("REPAIR_PURCHASE"), function(resp)
			if resp then
				RepairSelected(true)
			end
		end)
	else
		-- submit request
		local ids = GetCheckedIds()
		if #ids > 100 then
			for i = #ids, 101, -1 do
				table.insert(g_RepairQueue, ids[i])
				table.remove(ids, i)
			end
		end
		Player.RequestRepairItems(ids)
		ACCEPT_BUTTON:Disable()
		System.PlaySound("Play_SFX_UI_GeneralConfirm14_v2")
	end
end

function OnRepairResponse(args)
	ACCEPT_BUTTON:Enable()
	if (args.success) then
		Debug.Log("OnSuccess:", tostring(args))
		local total = #g_RepairQueue
		if total > 0 then
			local ids = {}
			for i = total, math.max(total-99, 1), -1 do
				table.insert(ids, g_RepairQueue[i])
				table.remove(g_RepairQueue, i)
			end
			Player.RequestRepairItems(ids)
		else
			if g_IsTutorial == true then
				EndTutorial()
			end
			ReturnToLoadout()
		end
	else
		Debug.Log("OnError:", tostring(args))
	end
end

function ReturnToLoadout()
	System.PlaySound(SOUND_CANCEL)
	PanelHelper.RequestPanel("Loadout")
end

function OnInventoryChanged()
	-- update price (maybe they just got some crystite)
	if next(w_Items) then
		UpdateTotalPrice()
	end
end

-- ------------------------------------------
-- GROUPING FUNCTIONS
-- ------------------------------------------
local GROUPING_API = {};
function CreateGrouping(loadoutId)
	local WIDGET = Component.CreateWidget(bp_BattleframeGroup, TEMPCONTAINER)
	local GROUPING = {
		GROUP = WIDGET,
		ICON = MultiArt.Create(WIDGET:GetChild("header.icon")),
		LABEL = WIDGET:GetChild("header.label"),
		LIST = WIDGET:GetChild("itemlist"),
		loadoutId = loadoutId,
		itemCount = 0,
	}
	for k, v in pairs(GROUPING_API) do
		GROUPING[k] = v
	end
	GROUPING.ROW = ROWSCROLLER:AddRow(loadoutId)
	GROUPING.ROW:SetWidget(WIDGET)
	if loadoutId == c_InventoryGroup then
		GROUPING.LABEL:SetTextKey("INVENTORY")
		GROUPING.ICON:SetTexture("icons", "armory")
	else
		GROUPING.LABEL:SetText(g_Loadouts[loadoutId].loadout.name)
		GROUPING.ICON:SetIcon(g_Loadouts[loadoutId].frameInfo.web_icon_id)
	end
	return GROUPING
end

function GROUPING_API.Remove(GROUPING)
	GROUPING.ROW:Remove()
	Component.RemoveWidget(GROUPING.GROUP)
	w_Groupings[GROUPING.loadoutId] = nil
	for k, _ in pairs(GROUPING) do
		GROUPING[k] = nil
	end
end

function GROUPING_API.RefreshHeight(GROUPING)
	GROUPING.ROW:UpdateSize({height=GROUPING.LIST:GetLength() + c_GroupingHeaderHeight + c_GroupingHeaderPadding})
end

-- ------------------------------------------
-- ITEM ENTRY FUNCTIONS
-- ------------------------------------------
local ITEM_API = {}
function CreateItemPlate(data, GROUPING)
	local WIDGET = Component.CreateWidget(bp_ItemPlate, GROUPING.LIST);
	local ITEM = {
		GROUPING		= GROUPING,
		GROUP			= WIDGET,
		BACKING			= WIDGET:GetChild("backing"),
		CARD			= ItemCard.Create(WIDGET:GetChild("card")),
		POOLS			= DurabilityBar.Create(WIDGET:GetChild("pools")),
		LABEL			= WIDGET:GetChild("label"),
		COST			= WIDGET:GetChild("cost"),
		CHECK			= WIDGET:GetChild("check"),
		itemInfo		= data.itemInfo,
		guid_str		= data.guid_str,
		durability		= data.itemInfo.durability.current,
		repair_cost		= GetRepairCost(data.itemInfo),
	}
	for k,v in pairs(ITEM_API) do
		ITEM[k] = v
	end
	GROUPING.itemCount = GROUPING.itemCount + 1
	ITEM.BACKING:SetParam("exposure", GROUPING.itemCount%2*2-1)
	ITEM.CARD:LoadItem(data.itemInfo)
	local itemColor = LIB_ITEMS.GetItemColor(data.itemInfo)
	ITEM.LABEL:SetText(data.itemInfo.name)
	ITEM.LABEL:SetTextColor(itemColor)
	ITEM.POOLS:EnableTooltip(false)
	ITEM.POOLS:SetItemName(data.itemInfo.name)
	ITEM.POOLS:SetItemColor(itemColor)
	ITEM.COST:SetText(_math.MakeReadable(ITEM.repair_cost))
	ITEM:Check(data.checked)
	ITEM.CHECK:BindEvent("OnStateChanged", function()
		UpdateCheckAll(ITEM.CHECK:GetCheck())
		UpdateTotalPrice()
		ITEM:UpdateDurabilityBar()
	end)
	ITEM:UpdateDurabilityBar()
	GROUPING:RefreshHeight()
	return ITEM
end

function ITEM_API.Remove(ITEM)
	ITEM.CARD:Destroy()
	ITEM.POOLS:Destroy()
	Component.RemoveWidget(ITEM.GROUP)
	ITEM.GROUPING:RefreshHeight()
	w_Items[ITEM.guid_str] = nil
	for k,_ in pairs(ITEM) do
		ITEM[k] = nil
	end
end

function ITEM_API.UpdateDurabilityBar(ITEM)
	if ITEM:IsEnabled() and ITEM:GetCheck() then
		ITEM.POOLS:SetDurability(ITEM.durability, c_MaxDurability)
		--ITEM.POOLS:SetPool(repair.pool, ITEM.durability.pool, ITEM.durability.base_pool)
	else
		ITEM.POOLS:SetDurability(ITEM.durability)
		--ITEM.POOLS:SetPool(ITEM.durability.pool, ITEM.durability.pool, ITEM.durability.base_pool)
	end
end

function ITEM_API.Check(ITEM, to_check)
	if (not ITEM.CHECK:IsVisible()) then
		return;
	end
	if (to_check == nil) then
		to_check = true;
	end
	ITEM.CHECK:SetCheck(to_check);
end

function ITEM_API.Uncheck(ITEM)
	ITEM.CHECK:SetCheck(false);
end

function ITEM_API.GetCheck(ITEM)
	return ITEM.CHECK:GetCheck();
end

function ITEM_API.IsEnabled(ITEM)
	return ITEM.CHECK:IsEnabled()
end

-- ------------------------------------------
-- UTILITY/RETURN FUNCTIONS
-- ------------------------------------------
function GetRepairCost(itemInfo)
	local dura_pct = 1 - (itemInfo.durability.current / c_MaxDurability)
	local itemRepairCost = Game.GetItemRepairCost(itemInfo.itemTypeId, dura_pct)
	Debug.Log("RepairCostInfo SDB_ID:", itemInfo.itemTypeId, "RepairCost:", itemRepairCost)
	return itemRepairCost
end

function GetCheckedIds()
	local tbl = {};
	for guid_str, ITEM in pairs(w_Items) do
		if ITEM:IsEnabled() and ITEM:GetCheck() then
			table.insert(tbl, guid_str)
		end
	end
	return tbl
end

function UpdateTotalPrice()
	local g_TotalCost = 0
	for guid_str, ITEM in pairs(w_Items) do
		if ITEM:IsEnabled() and ITEM:GetCheck() then
			g_TotalCost = g_TotalCost + ITEM.repair_cost
		end
	end
	TOTALCOST:SetText(g_TotalCost)
	local funds = Wallet.GetFunds()
	local permissions = Player.GetPermissions()
	if funds[Wallet.CRYSTITE_ID] < g_TotalCost and not permissions.free_repairs then
		TOTALCOST:SetTextColor("hostile")
		ACCEPT_BUTTON:Disable()
	else
		TOTALCOST:SetTextColor("#FFFFFF")
		ACCEPT_BUTTON:Enable()
	end
end

function UpdateCheckAll(state)
	for guid_str, ITEM in pairs(w_Items) do
		if ITEM:IsEnabled() and ITEM:GetCheck() ~= state then
			return nil
		end
	end
	CHECKALL:SetCheck(state)
end

function Round(num)
	return math.floor(num + 0.5)
end














