# Server Performance Baseline & Pre-Optimization Benchmark

**Date**: 2026-10-17 02:41:43 UTC  
**Environment**: Windows (Microsoft Windows NT 10.0.19045.0), .NET 10.0.9  
**Hardware Cores**: 16 Logical Processors  
**Target Game Tick Rate**: 60.0 Hz (16.66 ms / tick budget = 16,666 µs)  

> [!IMPORTANT]
> This document establishes the official pre-optimization baseline metrics across all core server components.
> When optimizations are applied, re-run this suite to compute exact improvement percentages.

## 1. Executive Summary Table

| Category | Benchmark Subsystem | Iterations | Throughput (ops/s) | Avg Latency (µs) | P95 Latency (µs) | Allocations (B/op) | Gen0 / Gen1 / Gen2 |
|---|---|---|---|---|---|---|---|
| **Network Ingest** | Inbound Single-Packet Decode & Enqueue | 50 000 | **284 502** | 0,153 µs | 0,200 µs | 1210,8 B | 3/0/0 |
| **Network Ingest** | Inbound Coalesced Datagram Demux (5pkts/dg) | 50 000 | **288 880** | 0,816 µs | 0,900 µs | 1202,8 B | 3/0/0 |
| **Network Ingest** | Inbound Resend XOR Deobfuscation | 25 000 | **263 226** | 0,123 µs | 0,200 µs | 1268,4 B | 1/0/0 |
| **Network Egress** | Channel 0 (Control) Frame & Send | 50 000 | **511 350** | 1,799 µs | 2,100 µs | 744,5 B | 1/0/0 |
| **Network Egress** | Channel 1 (Matrix) Sequenced Frame & Send | 50 000 | **351 635** | 2,621 µs | 2,700 µs | 982,9 B | 2/0/0 |
| **Network Egress** | Channel 2 (ReliableGSS) 9-Byte Header + Send | 50 000 | **933 634** | 1,044 µs | 1,000 µs | 737,5 B | 2/1/0 |
| **Network Egress** | MTU Chunking & Fragmentation Logic | 10 000 | **1 406 648** | 0,682 µs | 1,000 µs | 697,0 B | 0/0/0 |
| **EventBus** | Single-Threaded Publish & Direct Dispatch | 50 000 | **13 952 839** | 0,047 µs | 0,100 µs | 32,0 B | 0/0/0 |
| **EventBus** | Multi-Threaded Enqueue (8 Threads) + Concurrent Flush | 50 000 | **7 087 474** | 0,141 µs | 0,212 µs | 0,7 B | 0/0/0 |
| **Movement** | Character Pose Clamping & State Update | 25 000 | **7 986 455** | 0,100 µs | 0,100 µs | 104,0 B | 0/0/0 |
| **Movement** | MovementRelay BroadcastCharacterPose (Unicast) | 25 000 | **1 740 172** | 0,548 µs | 0,600 µs | 224,0 B | 0/0/0 |
| **Entity Scoping** | Spatial DistanceSquared Proximity (50 Entity Cluster) | 50 000 | **3 828 044** | 0,240 µs | 0,300 µs | 8,0 B | 0/0/0 |
| **Shard Simulation** | World Tick under 10 Simulated Players | 200 | **13 695** | 72,994 µs | 75,000 µs | 56283,5 B | 0/0/0 |
| **Shard Simulation** | World Tick under 50 Simulated Players | 100 | **537** | 1860,751 µs | 4648,900 µs | 1432725,1 B | 8/2/0 |
| **Shard Simulation** | World Tick under 100 Simulated Players | 50 | **195** | 5126,648 µs | 11470,900 µs | 4034384,8 B | 11/3/0 |
| **Shard Simulation** | World Tick under 200 Simulated Players | 25 | **78** | 12888,968 µs | 17926,100 µs | 10047508,5 B | 15/5/0 |
| **Projectile Simulation** | Tick 5000 projectiles | 150 | **26** | 38944,593 µs | 41267,100 µs | 4654171,7 B | 41/37/0 |

---

## 2. Deep Breakdown by Subsystem

### Network Ingest

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Inbound Single-Packet Decode & Enqueue | 175,75 ms | 0,100 µs | 0,153 µs | 114,800 µs | 0,200 µs | 0,200 µs | 57,74 MB |
| Inbound Coalesced Datagram Demux (5pkts/dg) | 173,08 ms | 0,700 µs | 0,816 µs | 118,800 µs | 0,900 µs | 0,900 µs | 57,35 MB |
| Inbound Resend XOR Deobfuscation | 94,98 ms | 0,100 µs | 0,123 µs | 51,500 µs | 0,200 µs | 0,200 µs | 30,24 MB |

### Network Egress

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Channel 0 (Control) Frame & Send | 97,78 ms | 1,500 µs | 1,799 µs | 2067,400 µs | 2,100 µs | 3,600 µs | 35,50 MB |
| Channel 1 (Matrix) Sequenced Frame & Send | 142,19 ms | 2,100 µs | 2,621 µs | 5505,500 µs | 2,700 µs | 4,200 µs | 46,87 MB |
| Channel 2 (ReliableGSS) 9-Byte Header + Send | 53,55 ms | 0,500 µs | 1,044 µs | 9591,100 µs | 1,000 µs | 2,500 µs | 35,16 MB |
| MTU Chunking & Fragmentation Logic | 7,11 ms | 0,500 µs | 0,682 µs | 200,400 µs | 1,000 µs | 1,200 µs | 6,65 MB |

### EventBus

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Single-Threaded Publish & Direct Dispatch | 3,58 ms | 0,000 µs | 0,047 µs | 4,600 µs | 0,100 µs | 0,100 µs | 1,53 MB |
| Multi-Threaded Enqueue (8 Threads) + Concurrent Flush | 7,05 ms | 0,000 µs | 0,141 µs | 0,000 µs | 0,212 µs | 0,282 µs | 0,03 MB |

### Movement

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Character Pose Clamping & State Update | 3,13 ms | 0,000 µs | 0,100 µs | 5,200 µs | 0,100 µs | 0,500 µs | 2,48 MB |
| MovementRelay BroadcastCharacterPose (Unicast) | 14,37 ms | 0,400 µs | 0,548 µs | 24,700 µs | 0,600 µs | 1,100 µs | 5,34 MB |

### Entity Scoping

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Spatial DistanceSquared Proximity (50 Entity Cluster) | 13,06 ms | 0,200 µs | 0,240 µs | 15,800 µs | 0,300 µs | 0,300 µs | 0,38 MB |

### Shard Simulation

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| World Tick under 10 Simulated Players | 14,60 ms | 69,200 µs | 72,994 µs | 128,100 µs | 75,000 µs | 125,800 µs | 10,74 MB |
| World Tick under 50 Simulated Players | 186,08 ms | 1406,500 µs | 1860,751 µs | 10556,400 µs | 4648,900 µs | 10556,400 µs | 136,64 MB |
| World Tick under 100 Simulated Players | 256,34 ms | 4010,300 µs | 5126,648 µs | 13369,800 µs | 11470,900 µs | 13369,800 µs | 192,37 MB |
| World Tick under 200 Simulated Players | 322,23 ms | 10034,600 µs | 12888,968 µs | 19312,300 µs | 17926,100 µs | 19312,300 µs | 239,55 MB |

### Projectile Simulation

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Tick 5000 projectiles | 5841,71 ms | 37656,200 µs | 38944,593 µs | 41475,100 µs | 41267,100 µs | 41471,100 µs | 665,78 MB |

## 3. Shard Tick Capacity & Scalability Analysis

Analysis of world tick duration vs the 60 Hz budget (16.66 ms = 16,666 µs):

| Simulated Players | Mean Tick (µs) | P95 Tick (µs) | Max Theoretical Tickrate (Hz) | % of 60Hz Tick Budget Consumed |
|---|---|---|---|---|
| 10 Simulated Players | 72,99 µs | 75,00 µs | **13 700 Hz** | **0,44%** |
| 50 Simulated Players | 1860,75 µs | 4648,90 µs | **537 Hz** | **11,16%** |
| 100 Simulated Players | 5126,65 µs | 11470,90 µs | **195 Hz** | **30,76%** |
| 200 Simulated Players | 12888,97 µs | 17926,10 µs | **78 Hz** | **77,33%** |

## 4. Key Bottlenecks Identified for Future Optimization

1. **O(N^2) Movement Broadcast Overhead**:
   - `MovementRelay.BroadcastCharacterPose` broadcasts to every connected player without spatial partitioning. At 200 players, 1 tick generates 40,000 packet sends, scaling quadratically.
2. **Heap Allocations in Packet Ingest & Framing**:
   - `Channel.Send()` and `NetworkClient.HandlePacket()` allocate byte arrays (`new byte[]`) on every sub-packet instead of utilizing `ArrayPool<byte>` or `MemoryPool<byte>`.
3. **EventBus Queue Allocations**:
   - Multithreaded enqueue creates object allocations for event wrappers during high-throughput combat bursts.
4. **Spatial Proximity Scoping**:
   - Naive distance checks scale at `O(N^2)` across players in crowded hubs, making spatial partitioning (grids / spatial hashing / BVH) a high-impact optimization target.

---
*Generated automatically by `PIN.Tests.Performance.ServerBenchmarkSuite`.*
