
-- ------------------------------------------
-- OptionSection
--   by: Brian Blose
-- ------------------------------------------

-- ------------------------------------------
-- CONSTANTS
-- ------------------------------------------
local OPTION_WINDOW			= Component.GetWidget("Option_Window")
local OPTION_LIST			= Component.GetWidget("Option_List")
local OPTION_SCROLLBAR		= Component.GetWidget("Option_Scrollbar")

local d_DefaultParams	= {}

local c_GroupSpacerHeight = 18
local c_GroupSpacerBlueprint = [=[<Group dimensions="left:0; right:100%; top:0; height:]=]..c_GroupSpacerHeight..[=[;"/>]=]

-- ------------------------------------------
-- VARIABLES
-- ------------------------------------------
local w_ActiveOptions = {}						--All the currently displayed option widgets
local d_AllOptions = {}							--Entire table of all option data for all tabs, no widgets
local g_ActiveTab = {}							--The tree tag table of the active tab
local w_OptionParent = {CHILDLIST=OPTION_LIST}	--The parent of the options, will change when using groups
local g_GroupHeight = nil
local g_TotalSpacerHeight = 0
local g_ScrollAmount = 0
local g_ListHeight = 0
local g_WindowHeight = 0
local w_WidgetInFocus = nil

-- ------------------------------------------
-- EVENT FUNCTIONS
-- ------------------------------------------
function Option_OnTreeSelection(tag_table, dur)
	g_TotalSpacerHeight = 0
	g_ScrollAmount = 0
	g_ActiveTab = tag_table
	OPTION_WINDOW:ParamTo("alpha", 0, dur)
	callback(Option_ShowNextList, dur, dur)
end

function Option_ShowNextList(dur)
	Option_ClearOptionList()
	Tree_SetDebugHeader()
	Option_CreateOptionList()
	Option_UpdateScrollbar()
	OPTION_WINDOW:ParamTo("alpha", 1, dur)
end

function Option_OnMouseEnter(args) --all widgets use this for OnMouseEnter events
	local OPTION = Option_GetParentOfWidget(args.widget or args.target.GROUP)
	local ov = Option_GetOptionData(OPTION)
	OPTION.mouseover = true
	if OPTION.Update then
		OPTION:Update(C_MouseoverDuration)
	end
	if not ov.disabled then
		PlayMouseoverSound()
		if ov.tooltip then
			Popup_ShowOptionTooltip(ov)
		end
	end
end

function Option_OnMouseLeave(args) --all widgets use this for OnMouseLeave events
	local OPTION = Option_GetParentOfWidget(args.widget or args.target.GROUP)
	local ov = Option_GetOptionData(OPTION)
	OPTION.mouseover = nil
	if OPTION.Update then
		OPTION:Update(C_MouseoverDuration)
	end
	if ov.tooltip then
		Popup_HideTooltip(ov.id)
	end
end

function Option_OnValueChange(ov) --all widgets run this if they get a new value
	if ov.OnChange then
		ov:OnChange()
	end
	if ov.OnSave then
		ov:OnSave()
	end
end

-- ------------------------------------------
-- RESTORE DEFAULTS BUTTON FUNCTIONS
-- ------------------------------------------
function Option_Default_OnClick()
	local second_question_delay = 0.1
	local question = {
		Text = Component.LookupText("OPTIONS_DEFAULT_TAB_OR_ALL"),
		[1] = {
			Label = Component.LookupText("CANCEL"),
			TintPlate = "#9C9C9C",
			OnClick = nil, --don't need to do anything
		},
		[2] = {
			Label = Component.LookupText("OPTIONS_DEFAULT_ALL_OPTIONS"),
			TintPlate = "#0E7192",
			OnClick = function() callback(Option_Default_EverythingVerify, nil, second_question_delay) end,
		},
		[3] = {
			Label = Component.LookupText("OPTIONS_DEFAULT_THIS_TAB"),
			TintPlate = "#0E7192",
			OnClick = function() callback(Option_Default_SectionVerify, nil, second_question_delay) end,
		},
		OnEscape = 1,
	}
	Popup_ShowQuestion(question)
end

function Option_Default_SectionVerify()
	local tag_table = _table.copy(g_ActiveTab) 
	local params = d_DefaultParams[g_ActiveTab[1]]
	assert(params, tostring(g_ActiveTab[1]).." Option Tab was not setup to support the default button")
	while #tag_table > params.start do
		table.remove(tag_table, #tag_table)
	end
	local question = {
		[1] = {
			Label = Component.LookupText("CANCEL"),
			TintPlate = "#9C9C9C",
			OnClick = nil, --don't need to do anything
		},
		[2] = {
			Label = Component.LookupText("ACCEPT"),
			TintPlate = "#629E0A",
			OnClick = Options_ApplyDefaultsToSection,
		},
		OnEscape = 1,
	}
	if Tree_HasChildren(tag_table) then
		question.Text = Component.LookupText("OPTIONS_DEFAULT_WITH_CHILDREN", Tree_GetTabLabel(tag_table))
	else
		question.Text = Component.LookupText("OPTIONS_DEFAULT_WITHOUT_CHILDREN", Tree_GetTabLabel(tag_table))
	end
	Popup_ShowQuestion(question)
end

function Option_Default_EverythingVerify()
	local question = {
		Text = Component.LookupText("OPTIONS_DEFAULT_EVERYTHING_QUESTION"),
		[1] = {
			Label = Component.LookupText("CANCEL"),
			TintPlate = "#9C9C9C",
			OnClick = nil, --don't need to do anything
		},
		[2] = {
			Label = Component.LookupText("ACCEPT"),
			TintPlate = "#629E0A",
			OnClick = Options_ApplyDefaultsToEverything,
		},
		OnEscape = 1,
	}
	Popup_ShowQuestion(question)
end

function Options_ApplyDefaultsToSection()
	--Looping function for applying defaults to
	local ApplyDefaults --needs to be inited first due to the looping nature
	ApplyDefaults = function(tbl, IncludeChildren)
		for key, ov in pairs(tbl) do
			if type(key) == "number" then --this is an option
				if ov.OnDefault then
					ov:OnDefault()
				else
					Debug.Log("Unsupport Option for Defaulting:", ov.id)
				end
			elseif IncludeChildren then
				ApplyDefaults(ov, true)
			end
		end
	end
	
	local params = d_DefaultParams[g_ActiveTab[1]]
	local start_tbl = d_AllOptions
	for i = 1, params.start do
		start_tbl = start_tbl[g_ActiveTab[i]]
	end
	ApplyDefaults(start_tbl, params.children)
	if params.OnDefault then
		params.OnDefault(g_ActiveTab)
	end
	g_TotalSpacerHeight = 0
	Option_ShowNextList(0)
end

function Options_ApplyDefaultsToEverything()
	local ApplyDefaults --needs to be inited first due to the looping nature
	ApplyDefaults = function(tbl)
		for key, ov in pairs(tbl) do
			if type(key) == "number" then --this is an option
				if ov.OnDefault then
					ov:OnDefault()
				else
					Debug.Log("Unsupport Option for Defaulting:", ov.id)
				end
			else
				ApplyDefaults(ov)
			end
		end
	end
	
	ApplyDefaults(d_AllOptions)
	for _, tbl in pairs(d_DefaultParams) do
		if tbl.OnDefault then
			tbl.OnDefault()
		end
	end
	g_TotalSpacerHeight = 0
	Option_ShowNextList(0)
end

-- ------------------------------------------
-- SCROLLBAR FUNCTIONS
-- ------------------------------------------
function Option_Scrollbar_OnScroll(args)
	local pct = (g_ScrollAmount + (args.amount * C_PixelsPerScroll)) / (g_ListHeight - g_WindowHeight)
	OPTION_SCROLLBAR:ParamTo("percent", pct, C_ScrollSpeed)
end

function Option_Scrollbar_OnChange(args)
	local diff = math.max(0, g_ListHeight - g_WindowHeight)
	g_ScrollAmount = OPTION_SCROLLBAR:GetPercent() * diff
	OPTION_LIST:MoveTo("height:_; top:"..-g_ScrollAmount, C_ScrollSpeed)
end
OPTION_SCROLLBAR:BindEvent("OnStateChanged", Option_Scrollbar_OnChange)

function Option_UpdateScrollbar()
	g_WindowHeight = OPTION_WINDOW:GetBounds().height
	g_ListHeight = g_TotalSpacerHeight
	for id, OPTION in pairs(w_ActiveOptions) do
		if OPTION.height and OPTION.GROUP:IsVisible() then
			g_ListHeight = g_ListHeight + OPTION.height
		end
		if OPTION.childrenHeight and not OPTION.collapsed and OPTION.GROUP:IsVisible() then
			g_ListHeight = g_ListHeight + OPTION.childrenHeight
		end
	end
	
	local pct = 1
	if g_ListHeight ~= 0 then
		pct = math.min(1, g_WindowHeight/g_ListHeight)
	end
	if pct == 1 then
		OPTION_SCROLLBAR:Hide(C_HideScrollBar)
		OPTION_SCROLLBAR:ParamTo("thumbsize", 1, C_AnimSpeed)
		OPTION_SCROLLBAR:SetPercent(0)
	else
		OPTION_SCROLLBAR:Show()
		local diff = g_ListHeight - g_WindowHeight
		g_ScrollAmount = math.min(g_ScrollAmount, diff)
		local steps = diff / C_PixelsPerScroll + 1
		OPTION_SCROLLBAR:ParamTo("thumbsize", math.max(0.05, pct), C_AnimSpeed)
		OPTION_SCROLLBAR:SetPercent(g_ScrollAmount / diff)
		OPTION_SCROLLBAR:SetJumpSteps(steps)
		OPTION_SCROLLBAR:SetScrollSteps(steps)
	end
	Option_Scrollbar_OnChange()
end

-- ------------------------------------------
-- INITING FUNCTIONS
-- ------------------------------------------
function Option_RegisterForDefault(ENTRY, tbl)
	d_DefaultParams[ENTRY.tag] = tbl
end

function Option_AddOption(tag_table, ov)
	--find location in d_AllOptions, and add ov in there
	local tbl = d_AllOptions
	for i, tag in ipairs(tag_table) do
		if not tbl[tag] then
			tbl[tag] = {} 
		end
		tbl = tbl[tag]
	end
	local index = #tbl+1
	tag_table.index = index
	ov.tag_table = _table.copy(tag_table)
	tbl[index] = ov
	-- Generic ov init setup
	if not ov.id then -- lets us stream line the option init table by letting the label double for the id
		if ov.label_key then
			ov.id = ov.label_key
		else
			ov.id = ov.label
		end
	end
	if ov.tooltip_key then --translate key and remove it as it is now unneeded
		ov.tooltip = Component.LookupText(ov.tooltip_key)
		ov.tooltip_key = nil
	end
	if ov.tooltip == "" then --no need to display a tooltip if the tip is an empty string
		warn("Tooltip: "..ov.id.." - is an empty string")
		ov.tooltip = nil
	end
	if ov.label_key then --translate key and remove it as it is now unneeded
		ov.label = Component.LookupText(ov.label_key)
		ov.label_key = nil
	end







	-- Setup functions for the different save_types if they don't already have a special one
	if ov.save_type == "misc" then
		if ov.OnInit == nil then ov.OnInit = Option_CvarsMisc_OnInit end
		if ov.OnInitDelay == nil and ov.OnChange then ov.OnInitDelay = ov.OnChange end
		if ov.OnSave == nil then ov.OnSave = Option_CvarsMisc_OnSave end
	elseif ov.save_type == "cvar_manu" then
		if ov.OnInit == nil then ov.OnInit = Option_CvarsMisc_OnInit end
		if ov.OnInitDelay == nil then
			if ov.OnChange then
				ov.OnInitDelay = ov.OnChange
			else
				ov.OnInitDelay = Option_Cvars_OnChange
			end
		end
		if ov.OnShow == nil then ov.OnShow = Option_Cvars_OnShow end
		if ov.OnChange == nil then ov.OnChange = Option_Cvars_OnChange end
		if ov.OnSave == nil then ov.OnSave = Option_CvarsMisc_OnSave end
	elseif ov.save_type == "cvar_auto" then
		if ov.OnShow == nil then ov.OnShow = Option_Cvars_OnShow end
		if ov.OnChange == nil then ov.OnChange = Option_Cvars_OnChange end
	elseif ov.save_type == "setting" then
		if ov.OnShow == nil then ov.OnShow = Option_Settings_OnShow end
		if ov.OnChange == nil then ov.OnChange = Option_Settings_OnChange end
	end
	if ov.OnDefault == nil then ov.OnDefault = Option_General_OnDefault end
	ov.UpdateLabel = Option_UpdateLabel
	ov.Disable = Option_Disable
	if ov.OnInit then
		ov:OnInit()
	end
	if ov.OnInitDelay then
		Option_General_OnInitDelay(ov)
	end
	return ov
end

-- ------------------------------------------
-- OPTION FUNCTIONS
-- ------------------------------------------
function Option_ClearOptionList()
	Option_ReleaseFocus()
	for i = OPTION_LIST:GetChildCount(), 1, -1 do
		Component.RemoveWidget(OPTION_LIST:GetChild(i))
	end
	w_ActiveOptions = {}
end

function Option_CreateOptionList()
	local OPTION
	local options = Option_GetTabOptions(g_ActiveTab)
	local optionCount = #options
	local need_spacer = false
	local have_spacer = false
	local bg_index = 0
	for i, ov in ipairs(options) do
		if ov.group == "start" then
			if g_GroupHeight then
				error("Nested Groups are not supported")
			elseif i ~= 1 and not have_spacer then 
				need_spacer = true
			end
		elseif ov.group == "stop" then
			if not g_GroupHeight then
				error("Can't end a group that was never started")
			elseif not have_spacer then
				need_spacer = true
			end
		end
		if need_spacer then
			Component.CreateWidget(c_GroupSpacerBlueprint, OPTION_LIST)
			g_TotalSpacerHeight = g_TotalSpacerHeight + c_GroupSpacerHeight
			need_spacer = false
			have_spacer = true
		else
			have_spacer = false
		end
		if ov.OnShow then
			ov:OnShow()
		end
		if ov.CreateSelf then
			if not ov.id then
				warn("No id for the following option: "..tostring(ov))
				ov.id = tostring(math.random(1, 9999999))
			end
			w_ActiveOptions[ov.id] = ov:CreateSelf(w_OptionParent.CHILDLIST)
			OPTION = w_ActiveOptions[ov.id]
			if g_GroupHeight then
				g_GroupHeight = g_GroupHeight + OPTION.height
				OPTION.height = nil
			end
			if OPTION.BG and (not OPTION.GROUP or OPTION.GROUP:IsVisible()) then --alternate BG highlight if it exists
				bg_index = bg_index + 1
				OPTION.BG:SetParam("exposure", bg_index%2*2-1)
			end
		end
		if ov.group == "start" then
			g_GroupHeight = 0
			w_OptionParent = OPTION
		elseif ov.group == "stop" then
			Option_StopGroup()
		end
	end
	if g_GroupHeight then
		--incase the StopGroup was never supplied 
		Option_StopGroup()
	end
	for id, OPTION in pairs(w_ActiveOptions) do
		if OPTION.Update then
			--init visuals
			OPTION:Update(0)
		end
	end
end

function Option_StopGroup()
	w_OptionParent.childrenHeight = w_OptionParent.childrenHeight + g_GroupHeight
	g_GroupHeight = nil
	w_OptionParent = {CHILDLIST=OPTION_LIST}
end

-- ------------------------------------------
-- OPTION LOAD/SHOW/APPLY/SAVE FUNCTIONS
-- ------------------------------------------
function Option_General_OnDefault(ov)
	if ov.default ~= nil then
		local default = _table.copy(ov.default)
		if ov.value ~= default then
			ov.value = default
			if ov.OnChange then
				ov:OnChange()
			end
			if ov.OnSave then
				ov:OnSave()
			end
		end
	elseif ov.id and ov.value then
		Debug.Log("No Default for:", ov.id)
	end
end

local cb_OnInitDelay
local d_OnInitDelay = {}
function Option_General_OnInitDelay(ov)
	table.insert(d_OnInitDelay, ov)
	if not cb_OnInitDelay then
		cb_OnInitDelay = callback(Option_General_OnInitDelayRun, nil, 0.05)
	end
end

function Option_General_OnInitDelayRun()
	for _, ov in ipairs(d_OnInitDelay) do
		ov:OnInitDelay()
	end
	cb_OnInitDelay = true
end

----misc
function Option_CvarsMisc_OnInit(ov)
	local saved = Component.GetSetting("options", ov.id)
	if saved ~= nil then
		Debug.Log("Loading:", ov.id, "=", saved)
		ov.value = saved
	else
		Debug.Log("Defaulting:", ov.id, "=", ov.default)
		ov.value = ov.default
	end
	if ov.save_tag == "aim.sensitivity_pow" then
		warn("[AimSens] OnInit ov.id=" .. tostring(ov.id) .. " value=" .. tostring(ov.value))
	end
	if ov.type == "CheckBox" then
		EnforceBooleanValue(ov)
	end
end

function Option_CvarsMisc_OnSave(ov)
	Component.SaveSetting(ov.id, ov.value)
end

----cvars
function Option_Cvars_OnShow(ov)
	ov.value = System.GetCvar(ov.save_tag)
	if ov.type == "CheckBox" then
		EnforceBooleanValue(ov)
	end
end

function Option_Cvars_OnChange(ov)
	System.SetCvar(ov.save_tag, ov.value)
	if ov.save_tag == "aim.sensitivity_pow" then
		warn("[AimSens] OnChange set " .. tostring(ov.save_tag) .. " = " .. tostring(ov.value) .. " | Readback: " .. tostring(System.GetCvar(ov.save_tag)))
	end
end

----settings
function Option_Settings_OnShow(ov)
	local mode = 0
	if ov.save_mode then
		mode = ov.save_mode
	end
	ov.value = System.GetSettings(ov.save_tag, mode)
end

function Option_Settings_OnChange(ov)
	local value = ov.value
	if type(value) == "boolean" then
		value = tonumber(value)
	end
	local mode = 0
	if ov.save_mode then
		mode = ov.save_mode
	end
	System.SetSettings(ov.save_tag, value, mode)
	System.ApplySettings()
end

-- ------------------------------------------
-- UTILITY/RETURN FUNCTIONS
-- ------------------------------------------
function Option_GetParentOfWidget(widget)
	local tag
	repeat
		widget = widget:GetParent()
		tag = widget:GetTag()
	until tag ~= ""
	return w_ActiveOptions[tag]
end

function Option_GetOptionData(OPTION)
	local tbl = Option_GetTabOptions(OPTION.tag_table)
	return tbl[OPTION.tag_table.index]
end

function Option_GetOptionViaData(ov, ignore_nil)
	if w_ActiveOptions[ov.id] then
		return w_ActiveOptions[ov.id]
	elseif ignore_nil then
		return nil
	else
		error("Option not found")
	end
end

function Option_GetTabOptions(tag_table)
	local tbl = d_AllOptions
	for _, tag in ipairs(tag_table) do
		if tbl[tag] then
			tbl = tbl[tag]
		else
			tbl = {}
			Debug.Log("option tab not found") --turn to a warn after all the pages are completed
			break
		end
	end
	return tbl
end

function Option_UpdateLabel(ov, label)
	if ov.label then
		ov.label = label
		local OPTION = Option_GetOptionViaData(ov, true)
		if OPTION then
			if OPTION.UpdateLabel then
				OPTION:UpdateLabel()
			elseif OPTION.LABEL then
				OPTION.LABEL:SetText(label)
			end
		end
	end
end

function Option_Disable(ov, bool, dur)
	ov.disabled = bool
	local OPTION = Option_GetOptionViaData(ov, true)
	if OPTION and OPTION.Update then
		OPTION:Update(dur)
	end
end

function Option_SetFocus(widget, alreadyHasFocus)
	if not alreadyHasFocus then
		Option_ReleaseFocus()
		widget:SetFocus()
	end
	w_WidgetInFocus = widget
end

function Option_ReleaseFocus()
	if w_WidgetInFocus then
		if w_WidgetInFocus.ReleaseFocus then
			w_WidgetInFocus:ReleaseFocus()
		else
			warn("Widget Type does not have ReleaseFocus: "..type(w_WidgetInFocus))
		end
		w_WidgetInFocus = nil
	end
end
