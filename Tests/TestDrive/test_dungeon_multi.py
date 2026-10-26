"""Round 29: dungeon.multi verdicts (WRONG_INSTANCE, TWO_PLAYER_RACE) on scripted server answers."""
import json

from Tools.testdrive.scenarios import dungeon_multi as dmu


class _Hub:
    def __init__(self):
        self.admins = []

    def admin(self, player, *cmds):
        self.admins.append((player, cmds))
        return []


class _Td:
    def __init__(self):
        self.hub = _Hub()
        self.admins = []

    def admin(self, cmd, check=False):
        self.admins.append(cmd)

    def sleep(self, _s):
        pass


def _wire(monkeypatch, evals, states):
    """evals: answers for _eval in call order; states: answers for _state in call order."""
    ev, st = list(evals), list(states)
    monkeypatch.setattr(dmu, "_eval", lambda _td, _code: ev.pop(0) if ev else "")
    monkeypatch.setattr(dmu, "_state", lambda _td, _who, _mid: st.pop(0) if st else {})


def test_specs_parse():
    assert dmu._spec("1010:1171:4:803, 836:1099:10") == [(1010, 1171, 4, 803), (836, 1099, 10)]
    assert dmu._names("A", "B c") == '"A","B c"'


def test_other_instance_boss_does_not_move_the_waiting_mission(monkeypatch):
    near = json.dumps({"x": 1, "y": 2, "z": 3})
    _wire(monkeypatch, ["fresh", "4", near, "killed 1 in 20 blows by 1", "killed 1 in 20 blows by 1"],
          [{"zone": 1171, "stage": 4, "status": 2}, {"zone": 803, "stage": 4, "status": 2, "done": False},
           {"zone": 1171, "stage": 4, "status": 3, "done": True}])
    out = []
    dmu.wrong_instance(_Td(), "A", 1010, 1171, 4, 803, lambda *a: out.append(a))
    assert [o[3:5] for o in out] == [("WRONG_INSTANCE", "PASS"), ("WRONG_INSTANCE", "PASS")]


def test_other_instance_boss_crediting_the_mission_fails(monkeypatch):
    near = json.dumps({"x": 1, "y": 2, "z": 3})
    _wire(monkeypatch, ["fresh", "4", near, "killed 1 in 20 blows by 1", "noboss"],
          [{"zone": 1171, "stage": 4, "status": 2}, {"zone": 803, "stage": 5, "status": 2},
           {"zone": 1171, "stage": 5, "status": 3, "done": True}])
    out = []
    dmu.wrong_instance(_Td(), "A", 1010, 1171, 4, 803, lambda *a: out.append(a))
    assert out[0][3:5] == ("WRONG_INSTANCE", "FAIL")


def test_reach_race_must_advance_each_player_by_exactly_one_row(monkeypatch):
    zone_ok = [{"zone": 1099, "stage": 2, "status": 2}] * 2
    at_row = [{"zone": 1099, "stage": 10, "status": 2}] * 2
    swept = [{"zone": 1099, "stage": 12, "status": 2}, {"zone": 1099, "stage": 11, "status": 2}]
    _wire(monkeypatch, ["fresh", "fresh", "10", "10", "checked 2"], zone_ok + at_row + swept)
    out = []
    dmu.race_reach(_Td(), ("A", "B"), 836, 1099, 10, lambda *a: out.append(a))
    assert out[0][3:5] == ("TWO_PLAYER_RACE", "FAIL")


def test_boss_race_credits_both_once_and_repeat_pays_nothing(monkeypatch):
    zone_ok = [{"zone": 1171, "stage": 1, "status": 2}] * 2
    at_row = [{"zone": 1171, "stage": 4, "status": 2}] * 2
    done = [{"zone": 1171, "stage": 4, "status": 3, "done": True}] * 2
    _wire(monkeypatch, ["fresh", "fresh", "4", "4", "killed 1 in 40 blows by 2", "0", "0"], zone_ok + at_row + done)
    out = []
    dmu.race_boss(_Td(), ("A", "B"), 1010, 1171, 4, lambda *a: out.append(a))
    assert [o[3:5] for o in out] == [("TWO_PLAYER_RACE", "PASS"), ("DUPLICATE_EVENT", "PASS")]


def test_players_in_different_shards_are_not_checked(monkeypatch):
    _wire(monkeypatch, ["fresh", "fresh"], [{"zone": 1171, "stage": 1}, {"err": "noplayer"}])
    out = []
    dmu.race_boss(_Td(), ("A", "B"), 1010, 1171, 4, lambda *a: out.append(a))
    assert out[0][3:5] == ("TWO_PLAYER_RACE", "NOT_CHECKED")


def test_a_mission_finished_in_an_earlier_session_is_not_a_completion(monkeypatch):
    zone_ok = [{"zone": 1171, "stage": 1, "status": 2}] * 2
    at_row = [{"zone": 1171, "stage": 4, "status": 2}] * 2
    old_done = [{"zone": 1171, "stage": 4, "status": 2, "done": True}] * 2 * 30
    _wire(monkeypatch, ["fresh", "fresh", "4", "4", "killed 1 in 40 blows by 2"], zone_ok + at_row + old_done)
    out = []
    dmu.race_boss(_Td(), ("A", "B"), 1010, 1171, 4, lambda *a: out.append(a))
    assert out[0][3:5] == ("TWO_PLAYER_RACE", "FAIL")
