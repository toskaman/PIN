
-- ------------------------------------------
-- Gameplay
--   by: Brian Blose
-- ------------------------------------------
--[[Option save_types: used to simplify common option types
"setting" = Video Options that use System.GetSettings, System.GetSettingsRange, System.SetSettings, System.ApplySettings
"cvar_auto" = Cvars that are CON_SAVE and DON'T need the UI to apply them OnInit or save them OnChange
"cvar_manu" = Cvars that are NOT CON_SAVE and DO need the UI to apply them OnInit and save them OnChange
"misc" = Misc options that have special ways of being applied and rely on the UI for saving and loading
--]]
-- ------------------------------------------
-- CONSTANTS
-- ------------------------------------------
local lf = {}			--table for local functions
local c_WarpaintVersion = 3
local c_WarpaintSaveName = "_Options_Warpaint"

local GAMEPLAY = Tree_CreateRoot("Gameplay", "GAMEPLAY")
GAMEPLAY:RegisterDefault({start=1, children=true})
local ENEMY_COLOR, FRIENDLY_COLOR
local c_WarpaintList = {
	{val="0", label_key="DISABLED"},
	{val="1", label_key="ENEMIES_ONLY"},
	{val="2", label_key="ALLIES_AND_ENEMIES"},
	{val="3", label_key="EVERYBODY"},
}
-- ------------------------------------------
-- GENERAL FUNCTIONS
-- ------------------------------------------
local version = Component.GetSetting(c_WarpaintSaveName)
if version ~= c_WarpaintVersion then
	log("Warpaint Version Mismatch, Defaulting")

	local color = System.GetCvar("character.friendlyColor", "default")
	System.SetCvar("character.friendlyColor", color)

	color = System.GetCvar("character.enemyColor", "default")
	System.SetCvar("character.enemyColor", color)

	Component.SaveSetting(c_WarpaintSaveName, c_WarpaintVersion)
end

function lf.WarpaintOnShow(ov)
	Option_Cvars_OnShow(ov)
	-- LJ: Those colors also determine for instance the color of shields in Copa, so let the user always edit them
	--local val = tonumber(ov.value)	
	--ENEMY_COLOR:Disable(val < 1)
	--FRIENDLY_COLOR:Disable(val < 2)
end

function lf.WarpaintOnChange(ov)
	Option_Cvars_OnChange(ov)
	-- LJ: Those colors also determine for instance the color of shields in Copa, so let the user always edit them
	--local val = tonumber(ov.value)
	--if ENEMY_COLOR then ENEMY_COLOR:Disable(val < 1) end
	--if FRIENDLY_COLOR then FRIENDLY_COLOR:Disable(val < 2) end
end

function lf.GetWarpaintColor(ov)
	ov.value = {tint=System.GetCvar(ov.save_tag)}
end

function lf.SetWarpaintColor(ov)
	System.SetCvar(ov.save_tag, ov.value.tint)	
	lf.SendColorEvent()
end

function lf.InvertNavScroll_OnChange(ov)
	local val = tonumber(ov.value)
	Component.PostMessage("ClassicNavWheel:NavWheel", "invert", val)
	Component.PostMessage("NavWheel:Main", "invert", val)
end

function lf.SendColorEvent()
	local team1 = System.GetCvar("character.pvpTeam1Color")
	local team2 = System.GetCvar("character.pvpTeam2Color")
	Component.GenerateEvent("ON_TEAM_COLORS_CHANGED", {team1, team2})
end

-- ------------------------------------------
-- OPTIONS
-- ------------------------------------------
GAMEPLAY:StartGroup({label_key="GAMEPLAY_CONTROLS"})

GAMEPLAY:AddCheckBox({label_key="PROFANITY_FILTER",			save_type="cvar_auto",	save_tag="ProfanityFilterOn",					})

GAMEPLAY:AddCheckBox({label_key="INVERT_MOUSE",				save_type="misc",		default=false,		OnChange=function(ov) System.InvertMouse(ov.value) end})
GAMEPLAY:AddCheckBox({label_key="INVERT_GAMEPAD",			save_type="misc",		default=false,		OnChange=function(ov) System.InvertGamepad(ov.value) end})
GAMEPLAY:AddCheckBox({label_key="INVERT_NAVSCROLL",			save_type="misc",		default=false,		OnChange=lf.InvertNavScroll_OnChange})
GAMEPLAY:AddCheckBox({label_key="INVERT_GLIDER",			save_type="cvar_auto",	save_tag="control.GliderInverseMouse"			})
GAMEPLAY:AddCheckBox({label_key="AUTO_FLASHLIGHT",			save_type="cvar_auto",	save_tag="control.AutoFlashlight"				})
GAMEPLAY:AddCheckBox({label_key="CROUCH_TOGGLE",			save_type="cvar_auto",	save_tag="control.CrouchModifierToggle"			})
GAMEPLAY:AddCheckBox({label_key="SPRINT_TOGGLE",			save_type="cvar_auto",	save_tag="control.SprintModifierToggle"			})
GAMEPLAY:AddCheckBox({label_key="SCOPE_TOGGLE",				save_type="cvar_auto",	save_tag="control.ScopeModeToggle"				})
GAMEPLAY:AddCheckBox({label_key="RESCOPE_ON_RELOAD",		save_type="cvar_auto",	save_tag="control.ScopeAfterReload"				})
GAMEPLAY:AddCheckBox({label_key="AUTO_RELOAD",				save_type="cvar_auto",	save_tag="control.AutoReload"					})
GAMEPLAY:AddSlider({label_key="AIM_SENSITIVITY",			save_type="cvar_manu",	save_tag="aim.sensitivity_pow",				min=-8.0, max=10.0, inc=.05, format="%0.02f"})
GAMEPLAY:AddSlider({label_key="AIM_SMOOTHING",				save_type="cvar_auto",	save_tag="control.CameraSmoothing",			inc=.01, format="%0.02f"})
GAMEPLAY:AddSlider({label_key="AIM_SCOPE_MULTI_STATIC",		save_type="cvar_manu",	save_tag="aim.sensitivity_scopemul_static",	inc=.01, format="%0.02f"})
GAMEPLAY:AddSlider({label_key="AIM_SCOPE_MULTI_DYNAMIC",	save_type="cvar_manu",	save_tag="aim.sensitivity_scopemul_dynamic",inc=.01, format="%0.02f"})
GAMEPLAY:AddCheckBox({label_key="ENABLE_GAMEPAD",			save_type="cvar_auto",	save_tag="control.AllowGamepad"					})
GAMEPLAY:AddSlider({label_key="AIM_SENSITIVITY_GAMEPAD",	save_type="cvar_manu",	save_tag="aim.sensitivity_pow_gamepad",		inc=.05, format="%0.02f"})
GAMEPLAY:StopGroup()

GAMEPLAY:StartGroup({label_key="GAMEPLAY_VISUALS"})
GAMEPLAY:AddSlider({label_key="1ST_PERSON_FOV",				save_type="cvar_auto",	save_tag="camera.1stPersonFOV",				inc=1, format="%d"})
GAMEPLAY:AddSlider({label_key="3RD_PERSON_FOV",				save_type="cvar_auto",	save_tag="camera.3rdPersonFOV",				inc=1, format="%d"})
GAMEPLAY:AddSlider({label_key="3RD_PERSON_ZOOM",			save_type="cvar_auto",	save_tag="camera.GlobalZoomSetting",		inc=5, format="%d%%"})
GAMEPLAY:AddSlider({label_key="3RD_PERSON_SPRINT_ZOOM",		save_type="cvar_auto",	save_tag="camera.SprintZoomSetting",		inc=5, format="%d%%"})
GAMEPLAY:AddCheckBox({label_key="SPRINT_IN_3RD",			save_type="cvar_auto",	save_tag="control.SprintExitFirstPerson"		})
GAMEPLAY:AddCheckBox({label_key="ALLOW_CAMERA_ANIMATION",	save_type="cvar_auto",	save_tag="control.CameraAllowAnim"				})
GAMEPLAY:AddCheckBox({label_key="1ST_PERSON_WEAPON_VIS",	save_type="cvar_manu",	save_tag="character.fpWeaponVisible",			})
GAMEPLAY:AddCheckBox({label_key="DISPLAY_NAVIGATION",		save_type="cvar_auto",	save_tag="nav.displayNavigation",				})
GAMEPLAY:AddCheckBox({label_key="RESPAWN_CAM_PVE",			save_type="cvar_auto",	save_tag="respawncam.enabled_OpenWorld",		})




-- Don't show/allow violence settings in China
if System.GetLocale() == "zh" then
	System.SetViolenceSetting(false)
else
	GAMEPLAY:AddCheckBox({label_key="VIOLENCE_ENABLED",			save_type="misc",		default=true,		OnChange=function(ov) System.SetViolenceSetting(ov.value) end})
end

GAMEPLAY:AddChoice({label_key="ENEMY_WARPAINT",	save_type="cvar_manu",	save_tag="character.colorByHostility", list=c_WarpaintList, OnChange=lf.WarpaintOnChange, OnShow=lf.WarpaintOnShow})
FRIENDLY_COLOR = GAMEPLAY:AddColorPicker({label_key="FRIENDLY_WARPAINT_COLOR",	 save_type="cvar_manu",	save_tag="character.friendlyColor",		OnChange=lf.SetWarpaintColor, OnShow=lf.GetWarpaintColor})
ENEMY_COLOR    = GAMEPLAY:AddColorPicker({label_key="ENEMY_WARPAINT_COLOR",		 save_type="cvar_manu",	save_tag="character.enemyColor",		OnChange=lf.SetWarpaintColor, OnShow=lf.GetWarpaintColor})
TEAM_1_COLOR   = GAMEPLAY:AddColorPicker({label_key="PVP_TEAM_1_WARPAINT_COLOR", save_type="cvar_manu",	save_tag="character.pvpTeam1Color",		OnChange=lf.SetWarpaintColor, OnShow=lf.GetWarpaintColor})
TEAM_2_COLOR   = GAMEPLAY:AddColorPicker({label_key="PVP_TEAM_2_WARPAINT_COLOR", save_type="cvar_manu",	save_tag="character.pvpTeam2Color",		OnChange=lf.SetWarpaintColor, OnShow=lf.GetWarpaintColor})
GAMEPLAY:StopGroup()

