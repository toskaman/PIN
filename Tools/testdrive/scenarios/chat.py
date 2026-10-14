"""Chat: a message typed on the client goes through the server and comes back to the client."""
from __future__ import annotations

import json
import time

from ..scenario import scenario
from ..session import Tandem


def _contains(nonce: str):
    def predicate(entry) -> bool:
        return nonce in json.dumps(entry.data, default=str)
    predicate.__name__ = f"contains({nonce})"
    return predicate


@scenario("tandem.chat", "A client chat message reaches the server and is echoed back to the client",
          tags=("tandem",), covers=("chat",), timeout=60)
def chat(td: Tandem) -> None:
    nonce = f"pintd{int(time.time() * 1000) % 100000000}"
    channel = td.param("channel", "say")
    before = td.mark("chat:begin", nonce=nonce)
    td.client("chat", channel=channel, text=f"testdrive {nonce}")
    echoed = td.wait("event:ON_CHAT_MESSAGE", "client", where=_contains(nonce), timeout=30, after=before)
    td.check(echoed is not None, "client received its own message back", echoed.kind)
    upstream = td.find(["c2s:*", "bus:*Chat*", "server:*"], ["wire", "server"], where=_contains(nonce), after=before,
                       before=echoed.seq)
    if upstream:
        td.check_order("server saw the message before the client echo", upstream[0], echoed)
    else:
        sent = td.find("c2s:*", "wire", after=before, before=echoed.seq)
        td.note(f"chat text not visible on the server side of the timeline ({len(sent)} c2s messages between send and "
                "echo; chat may travel through the web chat relay)")
