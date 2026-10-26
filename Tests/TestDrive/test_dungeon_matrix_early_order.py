"""Round 28: dungeon.matrix EARLY_ORDER verdicts (player put on a later row / boss killed at the first instance row)."""
import json

from Tools.testdrive.scenarios import dungeon_matrix as dm


class _Td:
    def __init__(self, evals):
        self.evals = list(evals)
        self.admins = []

    def admin(self, cmd, check=False):
        self.admins.append(cmd)

    def sleep(self, _s):
        pass


def _rows(*states):
    return [{"Order": o, "ObjectiveIdx": o, "st": st, "internalRow": False} for o, st in states]


def _run(fn, evals, monkeypatch):
    td = _Td(evals)
    states = iter([e for e in evals if isinstance(e, dict)])
    monkeypatch.setattr(dm, "_eval", lambda _td, _code: td.evals.pop(0) if td.evals and isinstance(td.evals[0], str) else "")
    monkeypatch.setattr(dm, "_state", lambda _td, _mid: next(states))
    out = []
    fn(td, 836, 1099, 2, lambda *a: out.append(a))
    return td, out


def test_standing_on_a_later_row_early_must_not_complete_it(monkeypatch):
    probe = json.dumps({"order": 5, "idx": 5, "x": 1, "y": 2, "z": 3, "px": 0, "py": 0, "pz": 0})
    td, out = _run(dm._early_order, [probe, {"stage": 2, "status": 2, "rows": _rows((2, 1), (5, 0))}], monkeypatch)
    assert out[0][3:5] == ("EARLY_ORDER", "PASS")
    assert td.admins[-1].startswith("tp 0.00 0.00")  # put back where he was


def test_later_row_completed_out_of_order_fails(monkeypatch):
    probe = json.dumps({"order": 5, "idx": 5, "x": 1, "y": 2, "z": 3, "px": 0, "py": 0, "pz": 0})
    _td, out = _run(dm._early_order, [probe, {"stage": 2, "status": 2, "rows": _rows((2, 1), (5, 2))}], monkeypatch)
    assert out[0][3:5] == ("EARLY_ORDER", "FAIL")


def test_no_later_row_far_enough_records_nothing(monkeypatch):
    _td, out = _run(dm._early_order, ['{"none":true}'], monkeypatch)
    assert out == []


def test_early_boss_kill_that_skips_rows_fails(monkeypatch):
    before = {"stage": 2, "status": 2, "rows": _rows((2, 1), (3, 0), (4, 0), (5, 0))}
    after = {"stage": 5, "status": 2, "rows": _rows((2, 2), (3, 2), (4, 2), (5, 1))}
    td = _Td([])
    states = iter([before, after])
    monkeypatch.setattr(dm, "_eval", lambda _td, _code: "killed 1")
    monkeypatch.setattr(dm, "_state", lambda _td, _mid: next(states))
    out = []
    assert dm._early_boss(td, 836, 1099, 2, lambda *a: out.append(a)) is True
    assert out[0][3:5] == ("EARLY_ORDER", "FAIL") and "skipped [3, 4]" in out[0][5]


def test_no_boss_alive_is_not_a_case(monkeypatch):
    monkeypatch.setattr(dm, "_eval", lambda _td, _code: "noboss")
    monkeypatch.setattr(dm, "_state", lambda _td, _mid: {"stage": 2, "status": 2, "rows": []})
    out = []
    assert dm._early_boss(_Td([]), 836, 1099, 2, lambda *a: out.append(a)) is False
    assert out == []


def test_mission_finished_while_away_is_told_from_an_earlier_completion(monkeypatch):
    """Round 29 (747): no state after a reconnect + completed + XP gained since the run started = finished now."""
    answers = iter(['{"done": true, "xp": 1500, "active": false}', '{"done": true, "xp": 1000, "active": false}',
                    '{"done": true, "xp": 1500, "active": true}'])
    monkeypatch.setattr(dm, "_eval", lambda _td, _code: next(answers))
    assert dm._finished_meanwhile(None, 747, 1000) is True
    assert dm._finished_meanwhile(None, 747, 1000) is False  # completed in an earlier session only
    assert dm._finished_meanwhile(None, 747, 1000) is False  # still has a state: not this case


def _boss(monkeypatch, before, after):
    states = iter([before, after])
    monkeypatch.setattr(dm, "_eval", lambda _td, _code: "killed 1")
    monkeypatch.setattr(dm, "_state", lambda _td, _mid: next(states))
    out = []
    dm._early_boss(_Td([]), 497, 1155, 3, lambda *a: out.append(a))
    return out[0][3:5]


def test_boss_row_then_a_self_completing_last_row_is_a_normal_end(monkeypatch):
    """Round 29 (497): boss at row 3, row 4 completes itself when it opens (frame owner) -> mission done, PASS."""
    before = {"stage": 3, "status": 2, "rows": _rows((3, 1), (4, 0))}
    after = {"stage": 4, "status": 3, "rows": _rows((3, 2), (4, 2))}
    assert _boss(monkeypatch, before, after) == ("EARLY_ORDER", "PASS")


def test_mission_ending_with_player_rows_further_on_still_fails(monkeypatch):
    before = {"stage": 3, "status": 2, "rows": _rows((3, 1), (4, 0), (5, 0))}
    after = {"stage": 5, "status": 3, "rows": _rows((3, 2), (4, 2), (5, 2))}
    assert _boss(monkeypatch, before, after) == ("EARLY_ORDER", "FAIL")
