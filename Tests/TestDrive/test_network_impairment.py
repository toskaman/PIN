"""Prepared regressions. Not executed during the MCP capability audit."""

import socket
import threading
import time
import unittest
from unittest.mock import patch

from Tools.testdrive.network_impairment import ImpairmentProfile, UdpImpairmentProxy


class NetworkImpairmentTests(unittest.TestCase):
    def test_construction_never_binds(self):
        with patch("Tools.testdrive.network_impairment.socket.socket", side_effect=AssertionError("socket opened")):
            proxy = UdpImpairmentProxy("127.0.0.1", 12345)
            self.assertEqual(proxy.status()["state"], "not_started")
            self.assertFalse(proxy.status()["routing_verified"])
            proxy.stop()

    def test_invalid_profiles_and_endpoints(self):
        for kwargs in ({"loss": 1.1}, {"duplicate": -1}, {"delay_ms": float("nan")},
                       {"jitter_ms": True}, {"delay_ms": 60001}):
            with self.subTest(kwargs=kwargs), self.assertRaises(ValueError):
                ImpairmentProfile(**kwargs)
        for host in ("0.0.0.0", "192.168.1.1", "localhost", "::1"):
            with self.subTest(host=host), self.assertRaises(ValueError):
                UdpImpairmentProxy(host, 1234)
        with self.assertRaises(ValueError):
            UdpImpairmentProxy("127.0.0.1", True)

    def test_loss_duplicate_queue_budget_without_network(self):
        proxy = UdpImpairmentProxy("127.0.0.1", 12345,
            client_to_server=ImpairmentProfile(loss=1), server_to_client=ImpairmentProfile(duplicate=1),
            max_queue_packets=2, max_queue_bytes=5)
        proxy._schedule("client_to_server", b"abc", 0)
        proxy._schedule("server_to_client", b"abc", 0)
        status = proxy.status()
        self.assertEqual(status["queue_packets"], 1)
        self.assertEqual(status["queue_bytes"], 3)
        self.assertEqual(status["counters"]["client_to_server"]["loss_dropped"], 1)
        self.assertEqual(status["counters"]["server_to_client"]["queue_dropped"], 1)

    def test_seed_repeats_same_input_schedule(self):
        profile = ImpairmentProfile(delay_ms=30, jitter_ms=25, duplicate=.3, loss=.2)
        a = UdpImpairmentProxy("127.0.0.1", 12345, seed=42, client_to_server=profile)
        b = UdpImpairmentProxy("127.0.0.1", 12345, seed=42, client_to_server=profile)
        for index in range(25):
            for proxy in (a, b):
                proxy._schedule("client_to_server", str(index).encode(), index / 1000)
        self.assertEqual(a._queue, b._queue)

    def test_bidirectional_relay_and_owned_shutdown(self):
        # Future runtime check: uses ephemeral loopback ports and no game process.
        upstream = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        client = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        foreign = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        try:
            upstream.bind(("127.0.0.1", 0))
            upstream.settimeout(2)
            client.bind(("127.0.0.1", 0))
            client.settimeout(2)
            with UdpImpairmentProxy("127.0.0.1", upstream.getsockname()[1],
                                    client_to_server=ImpairmentProfile(delay_ms=20)) as proxy:
                endpoint = tuple(proxy.status()["listen"])
                client.sendto(b"request", endpoint)
                data, relay_endpoint = upstream.recvfrom(100)
                self.assertEqual(data, b"request")
                upstream.sendto(b"reply", relay_endpoint)
                self.assertEqual(client.recvfrom(100)[0], b"reply")
                foreign.sendto(b"foreign", endpoint)
                deadline = time.monotonic() + 2
                while proxy.status()["counters"]["client_to_server"]["foreign_client_dropped"] == 0 and time.monotonic() < deadline:
                    time.sleep(.01)
                self.assertEqual(proxy.status()["counters"]["client_to_server"]["foreign_client_dropped"], 1)
            self.assertEqual(proxy.status()["state"], "stopped")
            self.assertFalse(proxy._thread.is_alive())
            self.assertEqual(proxy.status()["queue_packets"], 0)
            # The relay must leave caller-owned sockets alive.
            self.assertGreaterEqual(upstream.fileno(), 0)
            self.assertGreaterEqual(client.fileno(), 0)
        finally:
            upstream.close()
            client.close()
            foreign.close()

    def test_multi_client_relay_keeps_one_upstream_source_per_client(self):
        # Round 29: two native clients through one relay (shared-instance lag); the server must see two sources.
        upstream = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        a = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        b = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        try:
            for sock in (upstream, a, b):
                sock.bind(("127.0.0.1", 0))
                sock.settimeout(2)
            with UdpImpairmentProxy("127.0.0.1", upstream.getsockname()[1], multi_client=True) as proxy:
                endpoint = tuple(proxy.status()["listen"])
                a.sendto(b"from-a", endpoint)
                data_a, source_a = upstream.recvfrom(100)
                b.sendto(b"from-b", endpoint)
                data_b, source_b = upstream.recvfrom(100)
                self.assertEqual((data_a, data_b), (b"from-a", b"from-b"))
                self.assertNotEqual(source_a, source_b)
                upstream.sendto(b"to-b", source_b)
                upstream.sendto(b"to-a", source_a)
                self.assertEqual(b.recvfrom(100)[0], b"to-b")
                self.assertEqual(a.recvfrom(100)[0], b"to-a")
                self.assertEqual(len(proxy.status()["clients"]), 2)
                # impairment changed while running applies to new datagrams
                proxy.set_profiles(client_to_server=ImpairmentProfile(delay_ms=150))
                t0 = time.monotonic()
                a.sendto(b"late", endpoint)
                self.assertEqual(upstream.recvfrom(100)[0], b"late")
                self.assertGreaterEqual(time.monotonic() - t0, 0.12)
            self.assertEqual(proxy.status()["state"], "stopped")
        finally:
            for sock in (upstream, a, b):
                sock.close()

    def test_stop_discards_pending_packets(self):
        upstream = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        client = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        try:
            upstream.bind(("127.0.0.1", 0))
            proxy = UdpImpairmentProxy("127.0.0.1", upstream.getsockname()[1],
                                     client_to_server=ImpairmentProfile(delay_ms=60000))
            proxy.start()
            try:
                client.sendto(b"pending", tuple(proxy.status()["listen"]))
                deadline = time.monotonic() + 2
                while proxy.status()["queue_packets"] == 0 and time.monotonic() < deadline:
                    time.sleep(.01)
            finally:
                proxy.stop()
            self.assertEqual(proxy.status()["queue_packets"], 0)
            self.assertEqual(proxy.status()["counters"]["client_to_server"]["shutdown_dropped"], 1)
        finally:
            upstream.close()
            client.close()


if __name__ == "__main__":
    unittest.main()
