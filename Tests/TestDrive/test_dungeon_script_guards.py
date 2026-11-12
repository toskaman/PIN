from __future__ import annotations

import inspect

from Tools.testdrive.scenario import REGISTRY
from Tools.testdrive.scenarios.dungeons import FORCE, PRE, walkthrough


def test_dungeon_admin_scripts_report_missing_player_before_using_player():
    for script in (PRE, FORCE):
        assert "FirstOrDefault()" in script
        assert 'if(p==null) return "{\\"err\\":\\"noplayer\\"}";' in script
        assert script.index("if(p==null)") < script.index("p.PlayerId")


def test_dungeon_admin_scripts_report_missing_mission_before_using_mission():
    for script, later_use in ((PRE, "m.Status"), (FORCE, "m.Objectives")):
        assert 'if(m==null) return "{\\"err\\":\\"nomission\\"}";' in script
        assert script.index("if(m==null)") < script.index(later_use)


def test_dungeon_pre_script_reports_missing_entry_checker_before_invoking_it():
    assert "if(entry==null)" in PRE
    assert "entry.Invoke" in PRE
    assert PRE.index("if(entry==null)") < PRE.index("entry.Invoke")


def test_dungeon_walkthrough_is_not_mislabeled_as_a_natural_player_route():
    title = REGISTRY["dungeon.walkthrough"].title.lower()
    source = inspect.getsource(walkthrough).lower()

    assert "admin-assisted" in title
    assert "completes naturally" not in source
    assert "completes with admin-assisted progression" in source
