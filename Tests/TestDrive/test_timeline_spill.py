"""Round 29: the runner's timeline Tail keeps bounded memory (spills the oldest entries to disk)."""
from Tools.testdrive.timeline import Tail


class _Hub:
    def __init__(self, total):
        self.total = total

    def status(self):
        return {"timeline_seq": 0}

    def timeline(self, since, limit, wait_ms=0):
        items = [{"seq": s, "t": s, "mono": 0.0, "src": "server", "kind": "log"}
                 for s in range(since + 1, min(self.total, since + limit) + 1)]
        return {"entries": items, "next": items[-1]["seq"] if items else since}


def test_old_entries_spill_and_stream_back(tmp_path):
    tail = Tail(_Hub(1000), since=0, batch=100, max_entries=300, spill=tmp_path / "spill.jsonl")
    tail.poll()
    assert len(tail.entries) <= 300 and tail.spilled > 0
    assert [e.seq for e in tail.iter_all()] == list(range(1, 1001))
    assert [e.seq for e in tail.iter_between(10, 12)] == [10, 11, 12]
    assert [e.seq for e in tail.iter_between(995, 2000)] == list(range(995, 1001))
    tail.poll()  # nothing new, spilled entries are not read twice
    assert sum(1 for _ in tail.iter_all()) == 1000


def test_without_a_spill_file_memory_stays_bounded(tmp_path):
    tail = Tail(_Hub(2000), since=0, batch=500, max_entries=400)
    tail.poll()
    assert len(tail.entries) <= 400
    assert tail.entries[-1].seq == 2000
