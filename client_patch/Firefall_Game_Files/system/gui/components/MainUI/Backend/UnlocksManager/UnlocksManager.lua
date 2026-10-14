
-- ------------------------------------------
-- CertManager
--   by: Brian Blose
-- ------------------------------------------

--require "unicode"
--require "math"
require "table"
require "lib/lib_Liaison"
require "lib/lib_Debug"

Debug.EnableLogging(false)

-- ------------------------------------------
-- CONSTANTS
-- ------------------------------------------
local lcb = {}

-- ------------------------------------------
-- VARIABLES
-- ------------------------------------------
local d_MyUnlocks = {}
local g_RegisteredComponents = {}

local d_UnlockTypesNeedingDistribution = {}
local d_UnlockTypesNeedingUpdate = {
	["warpaints"] = true,
	["decals"] = true,
	["mission"] = true,
	["dialog_script"] = true,
	["ornaments"] = true,
	["head"] = true,
	["tattoos"] = true,
	["czi_patterns"] = true,
	["cache_item_unlocks"] = true,
	["visual_overrides"] = true,
	["titles"] = true,
	["battleframe"] = true,
	["workbench"] = true,
	["head_accessory"] = true,
	["statusfx"] = true,
	["certificate"] = true,
	["profession_slots"] = true,
	["market_slots"] = true,
	["inventory_expansion"] = true,
	["reticles"] = true,
	["character_slot"] = true,
}

-- ------------------------------------------
-- EVENT FUNCTIONS
-- ------------------------------------------
function OnPlayerReady()
	if not d_MyUnlocks then
		d_MyUnlocks = {}
		UpdateUnlocks()
	end
end

function OnUnlocksChanged(args)
	Debug.Event(args)
	for unlock_type, _ in pairs(args.types) do
		





		d_UnlockTypesNeedingUpdate[unlock_type] = true
	end
	UpdateUnlocks()
end

-- ------------------------------------------
-- GENERAL FUNCTIONS
-- ------------------------------------------
function UpdateUnlocks()
	d_MyUnlocks = d_MyUnlocks or {}
	for unlock_type, needs_update in pairs(d_UnlockTypesNeedingUpdate) do
		if needs_update then
			Debug.Log("Update Unlocks:", unlock_type)
			d_MyUnlocks[unlock_type] = {}
			local unlock_data = Player.GetUnlocksByType(unlock_type)
			for unlock_id, data in pairs(unlock_data) do
				d_MyUnlocks[unlock_type][unlock_id] = {}
				for key, value in pairs(data) do
					d_MyUnlocks[unlock_type][unlock_id][tostring(key)] = value
				end
			end
			d_UnlockTypesNeedingDistribution[unlock_type] = true
			d_UnlockTypesNeedingUpdate[unlock_type] = false
		end
	end
	DistributeUpdatedUnlocks()
end

function DistributeUpdatedUnlocks()
	for component, unlock_types in pairs(g_RegisteredComponents) do
		for unlock_type, _ in pairs(d_UnlockTypesNeedingDistribution) do
			if unlock_types[unlock_type] then
				SendDataToComponent(component, unlock_type)
			end
		end
	end
	d_UnlockTypesNeedingDistribution = {}
end

-- ------------------------------------------
-- LIAISON FUNCTIONS
-- ------------------------------------------
function lcb.RegisterUnlockUpdates(component, unlock_type)
	if not g_RegisteredComponents[component] then
		g_RegisteredComponents[component] = {}
	end
	g_RegisteredComponents[component][unlock_type] = true
	if d_MyUnlocks and d_MyUnlocks[unlock_type] then
		SendDataToComponent(component, unlock_type)
	end
end
Liaison.BindCallTable(lcb)

-- ------------------------------------------
-- UTILITY/RETURN FUNCTIONS
-- ------------------------------------------
function SendDataToComponent(component, unlock_type)
	Debug.Log("SendDataToComponent:", component, "Type:", unlock_type)
	Liaison.RemoteCall(component, "lib_OnUnlocksUpdated", unlock_type, d_MyUnlocks[unlock_type])
end
