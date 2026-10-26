"""Opt-in, bounded UDP impairment for one explicitly routed loopback client.

Import and construction perform no network activity. This is an application UDP
relay, not transparent network emulation: configure the client endpoint before
use and verify server routing/session behavior separately. Jitter can reorder
datagrams. A seed repeats random choices for the same ordered input; concurrent
OS arrival order is not deterministic. No encryption or packet inspection occurs.
"""

from __future__ import annotations

from dataclasses import asdict, dataclass
import heapq
import ipaddress
import math
import random
import selectors
import socket
import threading
import time


@dataclass(frozen=True)
class ImpairmentProfile:
    delay_ms: float = 0
    jitter_ms: float = 0
    loss: float = 0
    duplicate: float = 0

    def __post_init__(self):
        for name in ("delay_ms", "jitter_ms", "loss", "duplicate"):
            value = getattr(self, name)
            if isinstance(value, bool) or not isinstance(value, (int, float)) or not math.isfinite(value):
                raise ValueError(f"{name} must be a finite number")
            maximum = 60_000 if name.endswith("_ms") else 1
            if not 0 <= value <= maximum:
                raise ValueError(f"{name} must be between 0 and {maximum}")


def _loopback(value):
    try:
        parsed = ipaddress.ip_address(value)
    except (ValueError, TypeError) as exc:
        raise ValueError("Use an explicit IPv4 loopback address, not a hostname") from exc
    if parsed.version != 4 or not parsed.is_loopback:
        raise ValueError("Only IPv4 loopback addresses are permitted")
    return str(parsed)


def _integer(value, name, low, high):
    if isinstance(value, bool) or not isinstance(value, int) or not low <= value <= high:
        raise ValueError(f"{name} must be an integer between {low} and {high}")
    return value


class UdpImpairmentProxy:
    """Owned sockets and worker; first client endpoint remains pinned until stop.

    Use one proxy per native client. The upstream sees the proxy's ephemeral
    source port, so authentication, advertised endpoints, NAT and session routing
    must be checked before using its counters as game test evidence.
    """

    def __init__(self, upstream_host, upstream_port, *, listen_host="127.0.0.1",
                 listen_port=0, client_to_server=None, server_to_client=None,
                 seed=0, max_queue_packets=4096, max_queue_bytes=8 * 1024 * 1024,
                 max_datagram_bytes=65507, multi_client=False, max_clients=16):
        self.upstream = (_loopback(upstream_host), _integer(upstream_port, "upstream_port", 1, 65535))
        self.listen = (_loopback(listen_host), _integer(listen_port, "listen_port", 0, 65535))
        self.profiles = {
            "client_to_server": ImpairmentProfile() if client_to_server is None else client_to_server,
            "server_to_client": ImpairmentProfile() if server_to_client is None else server_to_client,
        }
        if not all(isinstance(p, ImpairmentProfile) for p in self.profiles.values()):
            raise ValueError("Directional profiles must be ImpairmentProfile instances")
        if isinstance(seed, bool) or not isinstance(seed, int):
            raise ValueError("seed must be an integer")
        self.seed = seed
        self.max_queue_packets = _integer(max_queue_packets, "max_queue_packets", 1, 100_000)
        self.max_queue_bytes = _integer(max_queue_bytes, "max_queue_bytes", 1, 128 * 1024 * 1024)
        self.max_datagram_bytes = _integer(max_datagram_bytes, "max_datagram_bytes", 1, 65507)
        # Round 29: several native clients through one relay (a shared-instance lag test): each client endpoint gets
        # its own upstream socket, so the server still sees one distinct source per client.
        self.multi_client = bool(multi_client)
        self.max_clients = _integer(max_clients, "max_clients", 1, 64)
        self._upstreams = {}
        self._lock = threading.RLock()
        self._stop = threading.Event()
        self._thread = None
        self._selector = None
        self._sockets = []
        self._client = None
        self._queue = []
        self._queued_bytes = 0
        self._sequence = 0
        self._rng = random.Random(seed)
        self._state = "not_started"
        self._error = None
        self._bound = None
        self._started = None
        self._counts = {direction: dict(received=0, received_bytes=0, sent=0,
            sent_bytes=0, loss_dropped=0, queue_dropped=0, oversized_dropped=0,
            foreign_client_dropped=0, no_client_dropped=0, send_dropped=0,
            duplicate_scheduled=0, shutdown_dropped=0, latency_ms_sum=0.0,
            latency_ms_max=0.0) for direction in self.profiles}

    def start(self):
        """Explicitly bind owned loopback sockets; this is the only start action."""
        with self._lock:
            if self._state != "not_started":
                raise RuntimeError("Proxy instances are single-use; create a new instance")
            self._selector = selectors.DefaultSelector()
            try:
                listener = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
                self._sockets.append(listener)
                listener.bind(self.listen)
                listener.setblocking(False)
                self._selector.register(listener, selectors.EVENT_READ, "client_to_server")
                if not self.multi_client:
                    upstream = self._open_upstream()
                    self._selector.register(upstream, selectors.EVENT_READ, "server_to_client")
                self._bound = listener.getsockname()
                self._started = time.monotonic()
                self._state = "running"
                self._thread = threading.Thread(target=self._run, name="testdrive-udp-impairment", daemon=True)
                self._thread.start()
            except Exception:
                self._state = "failed"
                self._close()
                raise
        return self.status()

    def _open_upstream(self):
        upstream = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        self._sockets.append(upstream)
        upstream.bind((self.listen[0], 0))
        upstream.connect(self.upstream)
        upstream.setblocking(False)
        return upstream

    def set_profiles(self, client_to_server=None, server_to_client=None):
        """Change the impairment while running (new datagrams only; queued ones keep their schedule)."""
        with self._lock:
            for direction, profile in (("client_to_server", client_to_server), ("server_to_client", server_to_client)):
                if profile is not None:
                    if not isinstance(profile, ImpairmentProfile):
                        raise ValueError("Directional profiles must be ImpairmentProfile instances")
                    self.profiles[direction] = profile
            return {k: asdict(v) for k, v in self.profiles.items()}

    def _close(self):
        for owned in self._sockets:
            owned.close()
        self._sockets.clear()
        self._upstreams.clear()
        if self._selector is not None:
            self._selector.close()
            self._selector = None

    def _schedule(self, direction, data, received_at, client=None):
        """Called under lock; also a pure scheduling seam for offline regressions."""
        profile = self.profiles[direction]
        counts = self._counts[direction]
        if self._rng.random() < profile.loss:
            counts["loss_dropped"] += 1
            return
        copies = 2 if self._rng.random() < profile.duplicate else 1
        for copy in range(copies):
            if len(self._queue) >= self.max_queue_packets or self._queued_bytes + len(data) > self.max_queue_bytes:
                counts["queue_dropped"] += 1
                continue
            delay = max(0, profile.delay_ms + self._rng.uniform(-profile.jitter_ms, profile.jitter_ms)) / 1000
            self._sequence += 1
            heapq.heappush(self._queue, (received_at + delay, self._sequence, direction, data, received_at, client))
            self._queued_bytes += len(data)
            if copy:
                counts["duplicate_scheduled"] += 1

    def _receive(self, source, direction):
        client = None
        if isinstance(direction, tuple):  # multi-client upstream socket: ("server_to_client", client endpoint)
            direction, client = direction
        # Bound each turn so continuous inbound traffic cannot starve delivery/stop.
        for _ in range(128):
            if self._stop.is_set():
                return
            try:
                data, address = source.recvfrom(self.max_datagram_bytes + 1)
            except BlockingIOError:
                return
            except ConnectionResetError:
                # Windows UDP can report an ICMP refusal on a later recv call.
                with self._lock:
                    self._counts[direction]["send_dropped"] += 1
                return
            now = time.monotonic()
            with self._lock:
                counts = self._counts[direction]
                counts["received"] += 1
                counts["received_bytes"] += len(data)
                if len(data) > self.max_datagram_bytes:
                    counts["oversized_dropped"] += 1
                    continue
                if direction == "client_to_server" and self.multi_client:
                    if address not in self._upstreams:
                        if len(self._upstreams) >= self.max_clients:
                            counts["foreign_client_dropped"] += 1
                            continue
                        upstream = self._open_upstream()
                        self._upstreams[address] = upstream
                        self._selector.register(upstream, selectors.EVENT_READ, ("server_to_client", address))
                        if self._client is None:
                            self._client = address
                    client = address
                elif direction == "client_to_server":
                    if self._client is None:
                        self._client = address
                    elif self._client != address:
                        counts["foreign_client_dropped"] += 1
                        continue
                elif self._client is None:
                    counts["no_client_dropped"] += 1
                    continue
                self._schedule(direction, data, now, client)

    def _deliver(self):
        with self._lock:
            now = time.monotonic()
            for _ in range(128):
                if not self._queue or self._queue[0][0] > now or self._stop.is_set():
                    break
                _, _, direction, data, received_at, client = heapq.heappop(self._queue)
                self._queued_bytes -= len(data)
                counts = self._counts[direction]
                try:
                    if self.multi_client:
                        sent = (self._upstreams[client].send(data) if direction == "client_to_server"
                                else self._sockets[0].sendto(data, client))
                    else:
                        sent = (self._sockets[1].send(data) if direction == "client_to_server"
                                else self._sockets[0].sendto(data, self._client))
                    if sent != len(data):
                        counts["send_dropped"] += 1
                        continue
                except (OSError, KeyError):
                    counts["send_dropped"] += 1
                    continue
                elapsed = (time.monotonic() - received_at) * 1000
                counts["sent"] += 1
                counts["sent_bytes"] += sent
                counts["latency_ms_sum"] += elapsed
                counts["latency_ms_max"] = max(counts["latency_ms_max"], elapsed)

    def _run(self):
        try:
            while not self._stop.is_set():
                with self._lock:
                    timeout = min(.05, max(0, self._queue[0][0] - time.monotonic())) if self._queue else .05
                for key, _ in self._selector.select(timeout):
                    self._receive(key.fileobj, key.data)
                self._deliver()
        except Exception as exc:
            with self._lock:
                self._error = f"{type(exc).__name__}: {exc}"
                self._state = "failed"
        finally:
            with self._lock:
                for _, _, direction, _, _, _ in self._queue:
                    self._counts[direction]["shutdown_dropped"] += 1
                self._queue.clear()
                self._queued_bytes = 0
                self._close()
                if self._state != "failed":
                    self._state = "stopped"

    def stop(self):
        """Stop this instance only; never kill processes or foreign sockets."""
        self._stop.set()
        with self._lock:
            thread = self._thread
            if self._state == "not_started":
                self._state = "stopped"
        if thread is not None:
            if thread is threading.current_thread():
                raise RuntimeError("Cannot stop from the proxy worker")
            thread.join(timeout=2)
            if thread.is_alive():
                raise RuntimeError("Proxy worker did not stop within two seconds")
        return self.status()

    def status(self):
        with self._lock:
            counts = {direction: dict(values) for direction, values in self._counts.items()}
            for values in counts.values():
                values["latency_ms_mean"] = (values["latency_ms_sum"] / values["sent"] if values["sent"] else None)
            return dict(state=self._state, listen=self._bound or self.listen, upstream=self.upstream,
                client=self._client, seed=self.seed, profiles={k: asdict(v) for k, v in self.profiles.items()},
                queue_packets=len(self._queue), queue_bytes=self._queued_bytes,
                limits=dict(packets=self.max_queue_packets, bytes=self.max_queue_bytes,
                            datagram_bytes=self.max_datagram_bytes), counters=counts,
                elapsed_seconds=time.monotonic() - self._started if self._started is not None else None,
                error=self._error, clients=[list(a) for a in self._upstreams] if self.multi_client else None,
                topology=("one upstream socket per client endpoint (multi_client)" if self.multi_client
                          else "one pinned client per explicit loopback UDP relay"),
                routing_verified=False, gameplay_verified=False,
                limitations=["Client endpoint configuration and upstream session routing must be verified separately",
                             "Application relay counters do not measure full-path latency or lag compensation",
                             "No NAT, encryption, TCP, HTTP, fragmentation or bandwidth emulation"])

    def __enter__(self):
        self.start()
        return self

    def __exit__(self, *_):
        self.stop()
