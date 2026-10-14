
-- ------------------------------------------
-- Video
--   originally by: Brian Blose
-- ------------------------------------------
--[[Option save_types: used to simplify common option types
"setting" = Video Options that use System.GetSettings, System.GetSettingsRange, System.SetSettings, System.ApplySettings
"cvar_auto" = Cvars that are CON_SAVE and DON'T need the UI to apply them OnInit or save them OnChange
"cvar_manu" = Cvars that are NOT CON_SAVE and DO need the UI to apply them OnInit and save them OnChange
"misc" = Misc options that have special ways of being applied and rely on the UI for saving and loading
--]]

require "table"

-- ------------------------------------------
-- CONSTANTS
-- ------------------------------------------
local lf = {}			--table for local functions
local FRAME = Component.GetFrame("Main")
local BASIC = Tree_CreateRoot("Video", "VIDEO")
BASIC:RegisterDefault({start=1, children=true})
local ADVANCED = BASIC:CreateBranch("Advanced", "ADVANCED")
local PVP_ADVANCED = BASIC:CreateBranch("PvP_Advanced", "PVP_ADVANCED")
local PVP_VIDEO_PROFILE
local SCREEN_MODE, RESOLUTION, REFRESH_RATES, APPLY_BUTTON, GPU_SELECTOR, RENDERER_BACKEND --defined in the options section
local TEXTURE_WARNINGS = {}

local c_AspectRatios = {
	["125"] = "5:4",
	["133"] = "4:3",
	["150"] = "3:2",
	["156"] = "25:16",
	["160"] = "16:10",
	["166"] = "5:3",
	["177"] = "16:9",
	--3x monitor resolutions
	["375"] = "3x 5:4",
	["400"] = "3x 4:3",
	["450"] = "3x 3:2",
	["468"] = "3x 25:16",
	["480"] = "3x 16:10",
	["500"] = "3x 5:3",
	["533"] = "3x 16:9",
}

local c_CustomResolution = "custom"

local c_GpuChangeQuestion = {
		Text = Component.LookupText("OPTIONS_CHANGE_CPU_PROMPT"),
		[1] = {
			Label = Component.LookupText("LATER"),
			TintPlate = "#9C9C9C",
			OnClick = nil, --don't need to do anything
		},
		[2] = {
			Label = Component.LookupText("REBOOT_GAME"),
			TintPlate = "#8E0909",
			OnClick = System.Reboot,
		},
		OnEscape = 1,
	}

local c_RendererChangeQuestion = {
		Text = "Changing the graphics renderer (DirectX 9 / Vulkan) requires restarting the game.",
		[1] = {
			Label = Component.LookupText("LATER"),
			TintPlate = "#9C9C9C",
			OnClick = nil,
		},
		[2] = {
			Label = Component.LookupText("REBOOT_GAME"),
			TintPlate = "#8E0909",
			OnClick = System.Reboot,
		},
		OnEscape = 1,
	}

-- ------------------------------------------
-- VARIABLES
-- ------------------------------------------
local cb_OnResChange
local g_NeedInit = true
local g_SelectedValues = {}
local g_Resolutions = {}
local g_ResolutionCvars = {
	["rd.videoMode"] = 0,
	["rd.windowHeight"] = 0,
	["rd.windowWidth"] = 0,
	["rd.fullscreenHeight"] = 0,
	["rd.fullscreenWidth"] = 0,
	["rd.fullscreenRefresh"] = 0,
}

local g_OldResolution = {}
local g_NewResolution = {}

local c_RevertPopupParams = {	--Constant but needs the g_OldResolution var to be defined first
	Text = Component.LookupText("REVERTING_IN"),
	Timer = 15,
	OnTimeout = 1,
	OnEscape = 1,
	[1] = {
		Label = Component.LookupText("REVERT"),
		TintPlate = "#9C9C9C",
		OnClick = function()
			System.SetResolution(unpack(g_OldResolution))
			Video_OnResolutionChanged({event="revert"})
		end,
	},
	[2] = {
		Label = Component.LookupText("ACCEPT"),
		TintPlate = "#629E0A",
		OnClick = nil, --don't need to do anything
	},
}

-- ------------------------------------------
-- EVENT FUNCTIONS
-- ------------------------------------------
function Video_OnResolutionChanged(args) --leave as global
	if not cb_OnResChange then
		cb_OnResChange = callback(function(args)
			Debug.Log("Options OnResChanged:", args.event)
			for cvar, _ in pairs(g_ResolutionCvars) do
				g_ResolutionCvars[cvar] = tonumber(System.GetCvar(cvar))
			end
			if args.event == "revert" then
				Option_ShowNextList(0)
				FRAME:SetDims("center-y:_; center-x:_; height:_; width:_;") --Bug Work Around, seems this is needed to force the Options Frame back to the center of the screen
			elseif args.event == "apply" or args.event == "on_resolution_changed" then
				lf.Resolution_ChangeList()
			end
			cb_OnResChange = nil
		end, args, 0.1)
	end
end

-- ------------------------------------------
-- SCREEN_MODE FUNCTIONS
-- ------------------------------------------
function lf.ScreenMode_OnInit(ov)
	lf.InitResolutions()
	local list = {}
	table.insert(list, {val=1, label_key="FULL_SCREEN"})
	table.insert(list, {val=0, label_key="WINDOW_MODE"})
--	table.insert(list, {val=2, label_key="MAXIMIZED_WINDOW"})
	table.insert(list, {val=3, label_key="BORDERLESS_WINDOW"})
	ov.list = list
end

function lf.ScreenMode_OnShow(ov)
	SCREEN_MODE.value = g_ResolutionCvars["rd.videoMode"]
	if SCREEN_MODE.value == 2 then --lets treat maximized windowed as windowed mode
		SCREEN_MODE.value = 0
	end
end

function lf.ScreenMode_OnChange(ov)
	SCREEN_MODE.value = tonumber(SCREEN_MODE.value) --choice widget values always come back as strings
	lf.Resolution_ChangeList()
	if SCREEN_MODE.value == 1 then
		lf.RefreshRate_ChangeList()
	end
	lf.DisableScreenOptions()
end

-- ------------------------------------------
-- ASPECT RATIO FUNCTIONS
-- ------------------------------------------
function lf.AspectRatio_GetLabel(width, height)
	local ratio = tostring(math.floor((width / height) * 100))
	local aspect = c_AspectRatios[ratio]

	if not aspect then
		local gcd = _math.gcd(width, height)
		aspect = (width / gcd) .. ":" .. (height / gcd)
	end

	return aspect, ratio
end

-- ------------------------------------------
-- RESOLUTION FUNCTIONS
-- ------------------------------------------
function lf.Resolution_OnInit(ov)
	lf.InitResolutions()
end

function lf.Resolution_OnShow(ov)
	lf.Resolution_UpdateList()
end

function lf.Resolution_OnChange(ov)
	lf.RefreshRate_ChangeList()
	lf.DisableScreenOptions()
end

function lf.Resolution_UpdateList()
	if SCREEN_MODE.value == 1 then
		RESOLUTION.value = lf.Resolution_GetLabel(g_ResolutionCvars["rd.fullscreenWidth"], g_ResolutionCvars["rd.fullscreenHeight"])
	else
		RESOLUTION.value = lf.Resolution_GetLabel(g_ResolutionCvars["rd.windowWidth"], g_ResolutionCvars["rd.windowHeight"])
	end

	local currentFound = false
	local list = {}
	for resString, resData in pairs(g_Resolutions) do
		if resString == RESOLUTION.value then
			currentFound = true
		end

		table.insert(list, {val=resString, label=resString})
	end

	table.sort(list, function(a,b)
		if g_Resolutions[b.label].width ~= g_Resolutions[a.label].width then
			return g_Resolutions[b.label].width > g_Resolutions[a.label].width
		else
			return g_Resolutions[b.label].height > g_Resolutions[a.label].height
		end
	end)

	if not currentFound then
		table.insert(list, 1, {val=c_CustomResolution, label_key="CUSTOM"})
	end

	RESOLUTION.list = list
	
	if not currentFound then
		RESOLUTION.value = c_CustomResolution
	end
end

function lf.Resolution_ChangeList()
	lf.Resolution_UpdateList()
	local OPTION = Option_GetOptionViaData(RESOLUTION, true)
	if OPTION then
		OPTION:InitList(RESOLUTION)
	end
end

function lf.Resolution_GetLabel(width, height)
	local aspect, ratio = lf.AspectRatio_GetLabel(width, height)
	local label = width .. "x" .. height
	if height < 1000 then
		label = label .. " "
	end
	label = label .. "                 (" .. aspect .. ")"
	return label
end

-- ------------------------------------------
-- REFRESH RATE FUNCTIONS
-- ------------------------------------------
function lf.RefreshRate_OnInit(ov)
	lf.InitResolutions()
end

function lf.RefreshRate_OnShow(ov)
	REFRESH_RATES.value = g_ResolutionCvars["rd.fullscreenRefresh"]
	lf.RefreshRate_UpdateList()
end

function lf.RefreshRate_OnChange(ov)
	REFRESH_RATES.value = tonumber(REFRESH_RATES.value) --choice widget values always come back as strings
	lf.DisableScreenOptions()
end

function lf.RefreshRate_UpdateList()
	if SCREEN_MODE.value == 1 then
		local list = {}
		local currentFound = false
		local sixtyFound = false
		local resolution = g_Resolutions[RESOLUTION.value]
		if not resolution then --incase custom resolution, support 60Hz refresh
			resolution = {refresh_rates={60}}
		end
		for _, rate in ipairs(resolution.refresh_rates) do
			if rate == REFRESH_RATES.value then
				currentFound = true
			elseif rate == 60 then
				sixtyFound = true
			end
			table.insert(list, {val=rate, label=rate.." Hz"})
		end
		table.sort(list, function(a,b) return a.val < b.val end)
		REFRESH_RATES.list = list
		
		if currentFound then
			--keep the current value
		elseif sixtyFound then
			REFRESH_RATES.value = 60
		else
			REFRESH_RATES.value = list[1].val
		end
	else
		REFRESH_RATES.list = {{val=0, label=" "}}
		REFRESH_RATES.value = 0
	end
end

function lf.RefreshRate_ChangeList()
	lf.RefreshRate_UpdateList()
	local OPTION = Option_GetOptionViaData(REFRESH_RATES, true)
	if OPTION then
		OPTION:InitList(REFRESH_RATES)
	end
end

-- ------------------------------------------
-- GPU SELECTOR FUNCTIONS
-- ------------------------------------------
function lf.GpuSelector_OnInitDelay()
	local gpuList, currentGpuIndex, bestGpuIndex = System.GetGpuInfo()
	GPU_SELECTOR.default = bestGpuIndex
	GPU_SELECTOR.value = currentGpuIndex
	GPU_SELECTOR.list = {}
	for i, str in ipairs(gpuList) do
		table.insert(GPU_SELECTOR.list, {val=i, label=str})
	end
end

function lf.GpuSelector_OnChange(ov)
	System.SetCurrentGpu(ov.value)
	Popup_ShowQuestion(c_GpuChangeQuestion)
end

function lf.RendererBackend_OnInit(ov)
	local saved = Component.GetSetting("options", "renderer_backend")
	if saved == "vulkan" or saved == "dxvk" then
		ov.value = "vulkan"
	else
		ov.value = "native"
	end
	ov.list = {
		{val="native", label="DirectX 9 (Native Windows)"},
		{val="vulkan", label="Vulkan (DXVK Modern)"},
	}
end

function lf.RendererBackend_OnChange(ov)
	Component.SaveSetting("renderer_backend", tostring(ov.value))
	Popup_ShowQuestion(c_RendererChangeQuestion)
end

-- ------------------------------------------
-- OTHER FUNCTIONS
-- ------------------------------------------
function lf.InitResolutions()
	if g_NeedInit then
		Video_OnResolutionChanged({event="init"}) -- Get Init Cvar values
		local resolutions = System.ListFullscreenResolutions()
		for _, res in ipairs(resolutions) do
			if res.height >= 720 and res.width >= 1280 then -- we need a minimum size
				local label = lf.Resolution_GetLabel(res.width, res.height)
				if not g_Resolutions[label] then
					g_Resolutions[label] = {
						width = res.width,
						height = res.height,
						refresh_rates = {},
					}
				end
				table.insert(g_Resolutions[label].refresh_rates, res.refresh_rate)
			end
		end
		g_NeedInit = nil
	end
end

function lf.DisableScreenOptions()
	RESOLUTION:Disable(SCREEN_MODE.value == 3)
	REFRESH_RATES:Disable(SCREEN_MODE.value ~= 1)
	local disable = false
	if RESOLUTION.value == c_CustomResolution then
		if g_ResolutionCvars["rd.videoMode"] == SCREEN_MODE.value then
			disable = true
		end
	elseif SCREEN_MODE.value == 0 and g_ResolutionCvars["rd.videoMode"] == 0 then --windowed
		if (g_ResolutionCvars["rd.windowWidth"] == g_Resolutions[RESOLUTION.value].width) and
		(g_ResolutionCvars["rd.windowHeight"] == g_Resolutions[RESOLUTION.value].height) then
			disable = true --same value as current
		end
	elseif SCREEN_MODE.value == 1 and g_ResolutionCvars["rd.videoMode"] == 1 then --fullscreen
		if (g_ResolutionCvars["rd.fullscreenWidth"] == g_Resolutions[RESOLUTION.value].width) and
		(g_ResolutionCvars["rd.fullscreenHeight"] == g_Resolutions[RESOLUTION.value].height) and
		(g_ResolutionCvars["rd.fullscreenRefresh"] == REFRESH_RATES.value) then
			disable = true --same value as current
		end
	elseif SCREEN_MODE.value == 3 and g_ResolutionCvars["rd.videoMode"] == 3 then --maximized_notitle
		disable = true --same value as current
	end
	APPLY_BUTTON:Disable(disable)
end

function lf.ApplyScreenSettings(ov)
	--get current for a revert
	local mode = g_ResolutionCvars["rd.videoMode"]
	if mode == 0 then --windowed
		g_OldResolution = {
			g_ResolutionCvars["rd.windowWidth"],
			g_ResolutionCvars["rd.windowHeight"],
			"windowed",
			0,
		}
	elseif mode == 1 then --fullscreen
		g_OldResolution = {
			g_ResolutionCvars["rd.fullscreenWidth"],
			g_ResolutionCvars["rd.fullscreenHeight"],
			"fullscreen",
			g_ResolutionCvars["rd.fullscreenRefresh"],
		}
	elseif mode == 2 then --maximized
		g_OldResolution = {0,0,"maximized",0}
	elseif mode == 3 then --maximized_notitle
		g_OldResolution = {0,0,"maximized_notitle",0}
	else
		error("Invalid videoMode")
	end
	--get new
	mode = SCREEN_MODE.value
	if mode == 0 then --windowed
		local width = g_ResolutionCvars["rd.windowWidth"]
		local height = g_ResolutionCvars["rd.windowHeight"]
		if RESOLUTION.value ~= c_CustomResolution then
			width = g_Resolutions[RESOLUTION.value].width
			height = g_Resolutions[RESOLUTION.value].height
		end
		g_NewResolution = {
			width,
			height,
			"windowed",
			0,
		}
	elseif mode == 1 then --fullscreen
		local width = g_ResolutionCvars["rd.fullscreenWidth"]
		local height = g_ResolutionCvars["rd.fullscreenHeight"]
		local refresh = g_ResolutionCvars["rd.fullscreenRefresh"]
		if RESOLUTION.value ~= c_CustomResolution then
			width = g_Resolutions[RESOLUTION.value].width
			height = g_Resolutions[RESOLUTION.value].height
			refresh = REFRESH_RATES.value
		end
		g_NewResolution = {
			width,
			height,
			"fullscreen",
			refresh,
		}
	elseif mode == 2 then --maximized
		g_NewResolution = {0,0,"maximized",0}
	elseif mode == 3 then --maximized_notitle
		g_NewResolution = {0,0,"maximized_notitle",0}
	else
		error("Invalid videoMode")
	end
	Popup_ShowQuestion(c_RevertPopupParams)
	System.SetResolution(unpack(g_NewResolution))
	APPLY_BUTTON:Disable(true)
	Video_OnResolutionChanged({event="apply"})
end

function lf.VSync_OnChange(ov)
	System.EnableVsync(ov.value)
end

function lf.UsePvpVideo_OnChange(ov)
	Option_Cvars_OnChange(ov)
	lf.UsePvpVideo_Disable(ov)
end

function lf.UsePvpVideo_OnInitDelay(ov)
	Option_Cvars_OnShow(ov)
	lf.UsePvpVideo_Disable(ov)
end

function lf.UsePvpVideo_Disable(ov)
	PVP_VIDEO_PROFILE:Disable(not ov.value)
	PVP_ADVANCED:Disable(not ov.value)
end

function lf.TextureQuality_OnShow(ov)
	Option_Settings_OnShow(ov)
	callback(UpdateTextureWarnings, nil, 0.2)
end

function lf.TextureQuality_OnChange(ov)
	Option_Settings_OnChange(ov)
	UpdateTextureWarnings()
end

function UpdateTextureWarnings()
	-- streaming quality max LOD exceeds texture quality max LOD?
	local streamingQuality = System.GetCvar("rd.vtQuality")
	local textureQuality = System.GetCvar("rd.vtForceQuality")

	streamingQuality = tonumber(streamingQuality)
	textureQuality = tonumber(textureQuality)

	local needsWarning = streamingQuality > textureQuality
--	log("needsWarning="..tostring(needsWarning).."; streaming"..tostring(streamingQuality).." vs texture"..tostring(textureQuality))

	-- update visibility
	for i, ov in ipairs(TEXTURE_WARNINGS) do
		local OPTION = Option_GetOptionViaData(ov, true)
		if OPTION then
			OPTION.GROUP:Hide(not needsWarning)
		end
	end
end

-- ------------------------------------------
-- OPTIONS
-- ------------------------------------------
---- Basic Video Options
-- TODO: Add ifdef for China:
-- BASIC:AddMultiArt({id="AMD_LOGO", texture="Logo_3rdParty", region="AMD_GamingEvolved", height=85, aspect=1.176471, padding=-4, y_offset="+10"})
BASIC:StartGroup({label_key="VIDEO_SCREEN_SIZE"})
SCREEN_MODE   = BASIC:AddChoice({label_key="VIDEO_SCREEN_MODE",			OnInit=lf.ScreenMode_OnInit,		OnShow=lf.ScreenMode_OnShow,		OnChange=lf.ScreenMode_OnChange})
RESOLUTION    = BASIC:AddChoice({label_key="RESOLUTION",				OnInit=lf.Resolution_OnInit,		OnShow=lf.Resolution_OnShow,		OnChange=lf.Resolution_OnChange})
REFRESH_RATES = BASIC:AddChoice({label_key="VIDEO_REFRESH_RATES",		OnInit=lf.RefreshRate_OnInit,		OnShow=lf.RefreshRate_OnShow,		OnChange=lf.RefreshRate_OnChange})
APPLY_BUTTON  = BASIC:AddButton({label_key="APPLY",						OnShow=lf.DisableScreenOptions,		OnClick=lf.ApplyScreenSettings})
BASIC:StopGroup()
GPU_SELECTOR =
BASIC:AddChoice({label_key="GPU_SELECTOR",		id="GPU_SELECTOR",		tooltip_key="TOOLTIP_GPU_SELECTOR",		OnInitDelay=lf.GpuSelector_OnInitDelay,		OnChange=lf.GpuSelector_OnChange})
RENDERER_BACKEND =
BASIC:AddChoice({label="Graphics Renderer",		id="renderer_backend",		tooltip="Select the graphics renderer: Native DirectX 9 for standard compatibility, or modern Vulkan (DXVK 2.7.1) for high framerate and smoother frame pacing.",		OnInit=lf.RendererBackend_OnInit,		OnChange=lf.RendererBackend_OnChange})
BASIC:AddCheckBox({label_key="USE_PVP_VIDEO",				save_type="cvar_auto",	save_tag="settings.pvpSettings",				tooltip_key="TOOLTIP_USE_PVP_VIDEO",		default=false,	OnChange=lf.UsePvpVideo_OnChange,	OnInitDelay=lf.UsePvpVideo_OnInitDelay})
BASIC:AddChoice({label_key="VIDEO_PROFILE",					save_type="setting",	save_tag="VideoProfile",		save_mode=0,	tooltip_key="TOOLTIP_VIDEO_PROFILE",		default=System.GetRecommendedVideoQuality()})
PVP_VIDEO_PROFILE = 
BASIC:AddChoice({label_key="PVP_VIDEO_PROFILE",				save_type="setting",	save_tag="VideoProfile",		save_mode=1,	tooltip_key="TOOLTIP_VIDEO_PROFILE",		default=System.GetRecommendedVideoQuality()})
BASIC:AddCheckBox({label_key="VSYNC",						save_type="cvar_auto",	save_tag="rd.vsync",							tooltip_key="TOOLTIP_VSYNC",				default=false,	OnChange=lf.VSync_OnChange})
BASIC:AddCheckBox({label_key="CHARACTER_OUTLINES",			save_type="cvar_manu",	save_tag="character.outlines",					tooltip_key="TOOLTIP_CHARACTER_OUTLINES",	default=true})
BASIC:AddSlider({label_key="GAMMA",							save_type="cvar_manu",	save_tag="rd.gamma",							tooltip_key="TOOLTIP_GAMMA",				inc=0.1, min=1, max=4, default=1.9, format="%0.01f"})

---- Advanced Video Options
for i = 0, 1 do
	local SUBTAB = ADVANCED --first pass setup PvE Advanced Video Options (savemode 0)
	if i == 1 then
		SUBTAB = PVP_ADVANCED --second pass setup PvP Advanced Video Options (savemode 1)
		if not PVP_ADVANCED then break end --incase _PVP_ENABLED is disabled
	end
	SUBTAB:AddChoice({label_key="TEXTURE_QUALITY",			save_type="setting",	save_tag="TextureQuality",		save_mode=i,	tooltip_key="TOOLTIP_TEXTURE_QUALITY",	OnShow=lf.TextureQuality_OnShow,	OnChange=lf.TextureQuality_OnChange})
	table.insert(TEXTURE_WARNINGS, SUBTAB:AddText({label_key="TEXTURE_QUALITY_STREAM_WARNING", text_color="#FFFF00", hidden=true, save_type="none"}))

	SUBTAB:AddChoice({label_key="SHADOW_QUALITY",			save_type="setting",	save_tag="ShadowQuality",		save_mode=i,	tooltip_key="TOOLTIP_SHADOW_QUALITY"})
	SUBTAB:AddChoice({label_key="SHADER_QUALITY",			save_type="setting",	save_tag="ShaderQuality",		save_mode=i,	tooltip_key="TOOLTIP_SHADER_QUALITY"})
	SUBTAB:AddChoice({label_key="PARTICLE_QUALITY",			save_type="setting",	save_tag="ParticleQuality",		save_mode=i,	tooltip_key="TOOLTIP_PARTICLE_QUALITY"})
	SUBTAB:AddChoice({label_key="DECAL_QUALITY",			save_type="setting",	save_tag="DecalQuality",		save_mode=i,	tooltip_key="TOOLTIP_DECAL_QUALITY"})
	SUBTAB:AddChoice({label_key="TERRAIN_QUALITY",			save_type="setting",	save_tag="TerrainQuality",		save_mode=i,	tooltip_key="TOOLTIP_TERRAIN_QUALITY"})
	SUBTAB:AddChoice({label_key="MODEL_QUALITY",			save_type="setting",	save_tag="ModelQuality",		save_mode=i,	tooltip_key="TOOLTIP_MODEL_QUALITY"})
	SUBTAB:AddChoice({label_key="VEGETATION_QUALITY",		save_type="setting",	save_tag="VegetationQuality",	save_mode=i,	tooltip_key="TOOLTIP_VEGETATION_QUALITY"})
	SUBTAB:AddChoice({label_key="ANIMATION_QUALITY",		save_type="setting",	save_tag="AnimationQuality",	save_mode=i,	tooltip_key="TOOLTIP_ANIMATION_QUALITY"})
	SUBTAB:AddChoice({label_key="LIGHTING_QUALITY",			save_type="setting",	save_tag="LightingQuality",		save_mode=i,	tooltip_key="TOOLTIP_LIGHTING_QUALITY"})
	SUBTAB:AddChoice({label_key="ANTI_ALIASING",			save_type="setting",	save_tag="AntiAliasingQuality",	save_mode=i,	tooltip_key="TOOLTIP_ANTI_ALIASING_QUALITY"})
	SUBTAB:AddCheckBox({label_key="VEGETATION_SHADOWS",		save_type="setting",	save_tag="VegetationShadows",	save_mode=i,	tooltip_key="TOOLTIP_VEGETATION_SHADOWS"})
	SUBTAB:AddCheckBox({label_key="BLOB_SHADOWS",			save_type="setting",	save_tag="BlobShadows",			save_mode=i,	tooltip_key="TOOLTIP_BLOB_SHADOWS"})
	SUBTAB:AddCheckBox({label_key="BLOOM",					save_type="setting",	save_tag="Bloom",				save_mode=i,	tooltip_key="TOOLTIP_BLOOM"})
	SUBTAB:AddCheckBox({label_key="DEPTH_OF_FIELD",			save_type="setting",	save_tag="DepthOfField",		save_mode=i,	tooltip_key="TOOLTIP_DEPTH_OF_FIELD"})
	SUBTAB:AddCheckBox({label_key="MOTION_BLUR",			save_type="setting",	save_tag="MotionBlur",			save_mode=i,	tooltip_key="TOOLTIP_MOTION_BLUR"})
	SUBTAB:AddCheckBox({label_key="DISTORTION",				save_type="setting",	save_tag="Distortion",			save_mode=i,	tooltip_key="TOOLTIP_DISTORTION"})
	SUBTAB:AddCheckBox({label_key="RADIALBLUR",				save_type="setting",	save_tag="RadialBlur",			save_mode=i,	tooltip_key="TOOLTIP_RADIALBLUR"})
	SUBTAB:AddCheckBox({label_key="AMBIENT_OCCLUSION",		save_type="setting",	save_tag="AmbientOcclusion",	save_mode=i,	tooltip_key="TOOLTIP_AMBIENT_OCCLUSION"})
	SUBTAB:AddCheckBox({label_key="SUN_SHAFTS",				save_type="setting",	save_tag="SunShafts",			save_mode=i,	tooltip_key="TOOLTIP_SUN_SHAFTS"})
	SUBTAB:AddCheckBox({label_key="SSEL",					save_type="setting",	save_tag="SSEL",				save_mode=i,	tooltip_key="TOOLTIP_SSEL"})

	SUBTAB:AddSlider({label_key="ANISOTROPIC_FILTERING",	save_type="setting",	save_tag="Aniso",				save_mode=i,	tooltip_key="TOOLTIP_ANISOTROPIC_FILTERING",	inc=1, default=1})
	SUBTAB:AddSlider({label_key="FARCLIP",					save_type="setting",	save_tag="FarClip",				save_mode=i,	tooltip_key="TOOLTIP_FARCLIP",					inc=20})
	SUBTAB:AddSlider({label_key="DYNARES",					save_type="setting",	save_tag="DynamicResolution",	save_mode=i,	tooltip_key="TOOLTIP_DYNARES",					inc=0.01, multi=100, format="%d", suffix="%"})
	SUBTAB:AddSlider({label_key="DYNARESFPS",				save_type="setting",	save_tag="DynaResTargetFps",	save_mode=i,	tooltip_key="TOOLTIP_DYNARESFPS",				inc=1, default=30})

	local adaptivefxsettings = {
		{val="0", label_key="OFF"},--The numbers have to be strings, or else bugs will happen
		{val="1", label_key="LOW"},
		{val="2", label_key="MEDIUM"},
		{val="3", label_key="HIGH"}
	}
	SUBTAB:AddChoice({label_key="ADAPTIVEFX",		list = adaptivefxsettings,		save_type="cvar_auto",	save_tag="fx.adaptive_q_level",		save_mode=i,	tooltip_key="TOOLTIP_ADAPTIVEFX", default=System.GetCvar("fx.adaptive_q_level")}).value = System.GetCvar("fx.adaptive_q_level")-->?
end
