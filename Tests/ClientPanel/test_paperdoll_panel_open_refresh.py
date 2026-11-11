"""PaperdollSlotting: opening the loadout must refresh the gear slots.

OnLoadoutToggled returns early when the loadout type does not change and this build has no LoadoutToggle
widget, so without an explicit refresh every slot read "Drop to equip" (verified live 11/11/2026).
"""
from pathlib import Path
import re

LUA = (Path(__file__).resolve().parents[2] / 'client_patch/Firefall_Game_Files/system/gui/components/MainUI/'
       'Panels/Garage/PaperdollSlotting.lua')


def test_panel_open_refreshes_gear_slots():
    source = LUA.read_text(encoding='utf-8')
    branch = re.search(r'args\.type == "panel_open" then(.*?)elseif args\.type == "panel_close"', source, re.S)
    assert branch, 'panel_open branch not found'
    body = branch.group(1)
    assert 'OnLoadoutToggled(toggleArgs)' in body
    assert body.index('PRIVATE.DoSlotsUpdate()') > body.index('OnLoadoutToggled(toggleArgs)')
