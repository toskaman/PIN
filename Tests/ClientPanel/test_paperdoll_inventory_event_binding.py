"""PaperdollSlotting must not receive the login burst of ON_INVENTORY_ENTRY_CHANGED (BUG-0156).

Measured live 11/11/2026: a component that gets several hundred of these events at login (large inventory) no longer
receives messages from other components, so the loadout's first "panel_open" was lost (blank 3D preview, no Power
Rating). The XML binding is removed and the event is bound from Lua on the first panel_open.
"""
from pathlib import Path
import re

GARAGE = (Path(__file__).resolve().parents[2] / 'client_patch/Firefall_Game_Files/system/gui/components/MainUI/'
          'Panels/Garage')


def test_xml_does_not_bind_the_inventory_event():
    xml = (GARAGE / 'PaperdollSlotting.xml').read_text(encoding='utf-8')
    assert not re.search(r'<Event\s+name="ON_INVENTORY_ENTRY_CHANGED"', xml)
    assert '<OnMessage bind="OnMessage"/>' in xml


def test_lua_binds_the_inventory_event_on_first_panel_open():
    source = (GARAGE / 'PaperdollSlotting.lua').read_text(encoding='utf-8')
    branch = re.search(r'args\.type == "panel_open" then(.*?)elseif args\.type == "panel_close"', source, re.S)
    assert branch, 'panel_open branch not found'
    body = branch.group(1)
    assert 'Component.BindEvent("ON_INVENTORY_ENTRY_CHANGED", "OnInventoryEntryChanged")' in body
    assert 'g_PinInventoryEventBound = true' in body
    assert source.count('Component.BindEvent("ON_INVENTORY_ENTRY_CHANGED"') == 1
    assert 'function OnInventoryEntryChanged(args)' in source
