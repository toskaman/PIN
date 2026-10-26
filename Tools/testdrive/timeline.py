"""Local mirror of the hub's unified client/server timeline, with waiting and matching helpers.

Every entry carries ``seq`` (strictly increasing, one order for both sides), ``src`` (client, server, wire,
fixture, hub, mark), ``kind`` (``event:ON_*``, ``bus:*Event``, ``s2c:*``, ``c2s:*``, ``result:<op>``,
``cmd:queued``, ``fixture:admin``, ``mark:<label>`` ...), ``char`` (masked character guid) and ``data``.
"""
from __future__ import annotations

import fnmatch
import json
import time
from dataclasses import dataclass, field
from pathlib import Path
from typing import Any, Callable, Iterable, Iterator

from .hub import Hub

GUID_MASK = 0xFFFFFFFFFFFFFF00


def mask_guid(value: Any) -> int | None:
    """Masks the low byte of a 64-bit character/entity guid (the client and server disagree on it)."""
    if value is None:
        return None
    if isinstance(value, bool):
        return None
    if isinstance(value, (int, float)):
        number = int(value)
    else:
        text = str(value).strip()
        try:
            number = int(text, 0) if text.lower().startswith("0x") else int(text)
        except ValueError:
            return None
    return number & GUID_MASK if number > 0 else None


@dataclass(frozen=True)
class Entry:
    seq: int
    t: int
    mono: float
    src: str
    kind: str
    char: str | None = None
    data: Any = None

    @classmethod
    def from_json(cls, o: dict[str, Any]) -> "Entry":
        kind = str(o.get("kind", ""))
        if kind.startswith("event:"):
            kind = "event:" + kind[6:].upper()  # the engine reports event names in lower case
        return cls(int(o.get("seq", 0)), int(o.get("t", 0)), float(o.get("mono", 0.0)), str(o.get("src", "")),
                   kind, o.get("char"), o.get("data"))

    def to_json(self) -> dict[str, Any]:
        o: dict[str, Any] = {"seq": self.seq, "t": self.t, "mono": self.mono, "src": self.src, "kind": self.kind}
        if self.char:
            o["char"] = self.char
        if self.data is not None:
            o["data"] = self.data
        return o

    def get(self, dotted: str, default: Any = None) -> Any:
        return dig(self.data, dotted, default)

    def __str__(self) -> str:
        return f"#{self.seq} {self.src}/{self.kind}"


def dig(value: Any, dotted: str, default: Any = None) -> Any:
    """``dig(data, "args.health")``; numeric parts index lists; Lua arrays encoded as {"1": ...} work too."""
    cur = value
    for part in dotted.split("."):
        if isinstance(cur, dict):
            if part in cur:
                cur = cur[part]
                continue
            lowered = {str(k).lower(): v for k, v in cur.items()}
            if part.lower() in lowered:
                cur = lowered[part.lower()]
                continue
            return default
        if isinstance(cur, list) and part.isdigit():
            index = int(part)
            if 0 <= index < len(cur):
                cur = cur[index]
                continue
        return default
    return cur


def _values_equal(expected: Any, actual: Any) -> bool:
    if callable(expected):
        try:
            return bool(expected(actual))
        except Exception:  # noqa: BLE001 - a predicate that throws simply does not match
            return False
    if isinstance(expected, str) and isinstance(actual, str) and any(c in expected for c in "*?["):
        return fnmatch.fnmatchcase(actual, expected)
    if expected == actual:
        return True
    return str(expected) == str(actual)


@dataclass
class Match:
    """What to look for. ``kind`` accepts exact names, globs (``bus:*Damaged*``) or a list of either.
    ``where`` is a dict of dotted data paths to expected values/predicates, or a callable(Entry) -> bool."""

    kind: str | Iterable[str] | None = None
    src: str | Iterable[str] | None = None
    char: Any = None
    where: dict[str, Any] | Callable[[Entry], bool] | None = None

    def __call__(self, e: Entry) -> bool:
        if self.src is not None:
            sources = [self.src] if isinstance(self.src, str) else list(self.src)
            if e.src not in sources:
                return False
        if self.kind is not None:
            kinds = [self.kind] if isinstance(self.kind, str) else list(self.kind)
            if not any(e.kind == k or fnmatch.fnmatchcase(e.kind, k) for k in kinds):
                return False
        if self.char is not None and e.char is not None:
            if mask_guid(self.char) != mask_guid(e.char):
                return False
        if self.where is not None:
            if callable(self.where):
                try:
                    if not self.where(e):
                        return False
                except Exception:  # noqa: BLE001
                    return False
            else:
                for path, expected in self.where.items():
                    if not _values_equal(expected, dig(e.data, path)):
                        return False
        return True

    def describe(self) -> str:
        parts = []
        if self.kind is not None:
            parts.append(f"kind={self.kind}")
        if self.src is not None:
            parts.append(f"src={self.src}")
        if self.char is not None:
            parts.append(f"char={self.char}")
        if self.where is not None:
            parts.append("where=" + (getattr(self.where, "__name__", "<fn>") if callable(self.where) else json.dumps(self.where, default=str)))
        return " ".join(parts) or "<any>"


class TimelineTimeout(AssertionError):
    """Nothing matching arrived in time."""


@dataclass
class Tail:
    """Follows the hub timeline from ``since`` and keeps every entry it has read (in order).

    Round 29: memory is bounded. Past ``max_entries`` the oldest half leaves memory, appended to ``spill`` (a JSONL
    file) when one is set; ``iter_between`` / ``iter_all`` read it back as a stream. A 21-mission dungeon.matrix sweep
    (~500 000 entries) ran the 32-bit runner out of memory (MemoryError, runs/r29_matrix_full_20261026_1218)."""

    hub: Hub
    since: int | None = None
    entries: list[Entry] = field(default_factory=list)
    truncated: bool = False
    batch: int = 5000
    max_entries: int = 150_000
    spill: Path | None = None

    def __post_init__(self) -> None:
        if self.since is None:
            self.since = int(self.hub.status().get("timeline_seq", 0))
        self.cursor = int(self.since)
        self._index: dict[int, int] = {}
        self._spilled_max: int | None = None
        self.spilled = 0

    def poll(self, wait_ms: int = 0) -> list[Entry]:
        """Reads everything new (looping over pages); waits up to wait_ms when nothing is new yet."""
        fresh: list[Entry] = []
        first = True
        while True:
            page = self.hub.timeline(since=self.cursor, limit=self.batch, wait_ms=wait_ms if first and not fresh else 0)
            first = False
            if page.get("truncated"):
                self.truncated = True
            items = [Entry.from_json(o) for o in page.get("entries", [])]
            for e in items:
                if e.seq in self._index or (self._spilled_max is not None and e.seq <= self._spilled_max):
                    continue
                self._index[e.seq] = len(self.entries)
                self.entries.append(e)
                fresh.append(e)
            nxt = int(page.get("next", self.cursor) or self.cursor)
            if nxt <= self.cursor and not items:
                break
            self.cursor = max(self.cursor, nxt)
            while len(self.entries) > self.max_entries:
                self._trim()
            if len(items) < self.batch:
                break
        return fresh

    def _trim(self) -> None:
        cut = max(1, len(self.entries) - self.max_entries // 2)
        old, self.entries = self.entries[:cut], self.entries[cut:]
        if self.spill is not None:
            self.spill.parent.mkdir(parents=True, exist_ok=True)
            with self.spill.open("a", encoding="utf-8", newline="\n") as handle:
                for e in old:
                    handle.write(json.dumps(e.to_json(), ensure_ascii=False, separators=(",", ":"), default=str))
                    handle.write("\n")
        self.spilled += len(old)
        self._spilled_max = max([e.seq for e in old] + ([self._spilled_max] if self._spilled_max is not None else []))
        self._index = {e.seq: i for i, e in enumerate(self.entries)}

    def iter_all(self) -> Iterator[Entry]:
        """Every entry read, spilled ones first (streamed from the spill file)."""
        if self.spill is not None and self.spill.is_file():
            with self.spill.open(encoding="utf-8") as handle:
                for line in handle:
                    line = line.strip()
                    if line:
                        try:
                            yield Entry.from_json(json.loads(line))
                        except ValueError:
                            continue
        yield from self.entries

    def iter_between(self, start_seq: int, end_seq: int) -> Iterator[Entry]:
        if self._spilled_max is not None and start_seq <= self._spilled_max:
            for e in self.iter_all():
                if start_seq <= e.seq <= end_seq:
                    yield e
            return
        for e in self.entries:
            if start_seq <= e.seq <= end_seq:
                yield e

    @property
    def last_seq(self) -> int:
        return self.cursor

    def find(self, match: Match | None = None, after: int | None = None, before: int | None = None) -> list[Entry]:
        out = []
        for e in self.entries:
            if after is not None and e.seq <= after:
                continue
            if before is not None and e.seq >= before:
                continue
            if match is None or match(e):
                out.append(e)
        return out

    def first(self, match: Match, after: int | None = None, before: int | None = None) -> Entry | None:
        for e in self.find(match, after, before):
            return e
        return None

    def wait_for(self, match: Match, timeout: float = 10.0, after: int | None = None) -> Entry:
        """Returns the first entry after ``after`` (default: anything already seen) matching, polling the hub."""
        found = self.first(match, after)
        if found:
            return found
        deadline = time.monotonic() + timeout
        while True:
            remaining = deadline - time.monotonic()
            if remaining <= 0:
                raise TimelineTimeout(f"no timeline entry matching {match.describe()} within {timeout:.1f}s")
            for e in self.poll(wait_ms=int(min(remaining, 5.0) * 1000)):
                if (after is None or e.seq > after) and match(e):
                    return e

    def wait_quiet(self, match: Match, seconds: float, after: int | None = None) -> list[Entry]:
        """Polls for ``seconds`` and returns matching entries seen (expected to be empty by callers asserting absence)."""
        deadline = time.monotonic() + seconds
        while True:
            remaining = deadline - time.monotonic()
            if remaining <= 0:
                break
            self.poll(wait_ms=int(min(remaining, 2.0) * 1000))
        return self.find(match, after)

    def between(self, start_seq: int, end_seq: int) -> list[Entry]:
        return [e for e in self.entries if start_seq <= e.seq <= end_seq]

    def __iter__(self) -> Iterator[Entry]:
        return iter(self.entries)


def write_jsonl(path: Path, entries: Iterable[Entry]) -> int:
    path.parent.mkdir(parents=True, exist_ok=True)
    count = 0
    with path.open("w", encoding="utf-8", newline="\n") as handle:
        for e in entries:
            handle.write(json.dumps(e.to_json(), ensure_ascii=False, separators=(",", ":"), default=str))
            handle.write("\n")
            count += 1
    return count


def read_jsonl(path: Path) -> list[Entry]:
    out = []
    with path.open(encoding="utf-8") as handle:
        for line in handle:
            line = line.strip()
            if line:
                try:
                    out.append(Entry.from_json(json.loads(line)))
                except ValueError:
                    continue
    return out
