"""Validate the prod-1962 radio patch against the extracted native Lua handlers."""
from pathlib import Path
import re
import xml.etree.ElementTree as ET


ROOT = Path(__file__).resolve().parents[2]
RADIO = ROOT / 'client_patch/Firefall_Game_Files/system/gui/components/MainUI/HUD/Radio/Radio.xml'
SOURCE = ROOT / '_scratch/gui_lua/components/MainUI/HUD/Radio'
NS = {'r5': 'http://www.red5studios.com/'}


def test_radio_events_have_real_native_callbacks():
    source = (SOURCE / 'Radio.lua').read_text(encoding='utf-8-sig')
    handlers = set(re.findall(r'^function\s+(\w+)\s*\(', source, re.MULTILINE))
    root = ET.fromstring(RADIO.read_text(encoding='utf-8-sig').lstrip())
    events = root.findall('./r5:Events/r5:Event', NS)
    assert {event.attrib['name'] for event in events} >= {
        'ON_COMPONENT_LOAD', 'ON_RADIO_UPDATE', 'MY_FULLPANEL_EVENT'}
    missing = {event.attrib['bind'] for event in events} - handlers
    assert not missing, f'Radio event callbacks absent from native Lua: {sorted(missing)}'


def test_radio_patch_preserves_native_portraits_subtitles_and_gameplay_events():
    original = ET.fromstring((SOURCE / 'Radio.xml').read_text(encoding='utf-8-sig').lstrip())
    patched = ET.fromstring(RADIO.read_text(encoding='utf-8-sig').lstrip())
    for child in original:
        if child.tag != '{http://www.red5studios.com/}Events':
            assert ET.tostring(patched.find(child.tag)) == ET.tostring(child)
    original_events = {e.attrib['name']: e.attrib['bind'] for e in original.findall('./r5:Events/r5:Event', NS)}
    actual = {e.attrib['name']: e.attrib['bind'] for e in patched.findall('./r5:Events/r5:Event', NS)}
    for name in ('ON_COMPONENT_LOAD', 'ON_RADIO_UPDATE', 'MY_FULLPANEL_EVENT'):
        assert actual[name] == original_events[name]
