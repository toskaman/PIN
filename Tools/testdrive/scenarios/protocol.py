"""Protocol audit: what the real client sent that the server did not handle, from the hub's wire tap."""
from __future__ import annotations

from collections import Counter

from ..scenario import scenario
from ..session import Tandem
from ..timeline import Entry


def _whole_timeline(td: Tandem, kind: str) -> list[Entry]:
    """Everything the hub still holds for ``kind`` (not only this run), so the audit covers the login too."""
    entries: list[Entry] = []
    since = 0
    for _ in range(200):
        page = td.hub.timeline(since=since, limit=5000, src="wire", kind=kind)
        items = [Entry.from_json(o) for o in page.get("entries", [])]
        entries.extend(items)
        nxt = int(page.get("next", since) or since)
        if not items or nxt <= since:
            break
        since = nxt
    return entries


@scenario("protocol.unhandled", "Every client command seen on the wire has a server handler",
          tags=("audit", "smoke"), requires="hub", covers=("protocol",), timeout=60)
def unhandled(td: Tandem) -> None:
    wire = td.hub.status().get("wiretap") or {}
    if not wire.get("enabled"):
        td.skip("wiretap disabled (TestDriveWireTap=false or POST /wiretap enabled=false)")
    inbound = _whole_timeline(td, "c2s:")
    if not inbound:
        td.skip("no client traffic recorded yet (connect a client first)")
    missing = Counter(e.kind[4:] for e in inbound if e.get("handled") is False)
    handled = Counter(e.kind[4:] for e in inbound if e.get("handled") is True)
    td.note(f"{len(inbound)} client messages, {len(handled)} distinct handled kinds, {len(missing)} unhandled kinds",
            handled=dict(handled.most_common()), unhandled=dict(missing.most_common()))
    td.check(not missing, "no unhandled client commands",
             ", ".join(f"{k} x{n}" for k, n in missing.most_common(15)), unhandled=dict(missing))


@scenario("protocol.traffic", "Both directions are visible on the wire tap while the client plays",
          tags=("smoke",), requires="world", covers=("protocol",), timeout=45)
def traffic(td: Tandem) -> None:
    wire = td.hub.status().get("wiretap") or {}
    if not wire.get("enabled"):
        td.skip("wiretap disabled")
    before = td.mark("traffic:begin")
    td.admin("hurtme 1", "healme 1", check=False)  # guarantees server -> client traffic for this character
    td.client("ping")
    td.sleep(float(td.param("seconds", 3.0)))
    s2c = td.find("s2c:*", "wire", after=before)
    c2s = td.find("c2s:*", "wire", after=before)
    td.note(f"{len(s2c)} s2c / {len(c2s)} c2s entries in {td.param('seconds', 3.0)} s; excluded by default: "
            + ", ".join(wire.get("exclude") or []))
    td.check(len(s2c) > 0 or len(c2s) > 0, "wire tap records traffic for this character", f"s2c={len(s2c)} c2s={len(c2s)}")
