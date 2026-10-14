# Server Performance Baseline & Pre-Optimization Benchmark

**Date**: 2026-10-13 21:42:43 UTC  
**Environment**: Windows (Microsoft Windows NT 10.0.19045.0), .NET 9.0.18  
**Hardware Cores**: 16 Logical Processors  
**Target Game Tick Rate**: 60.0 Hz (16.66 ms / tick budget = 16,666 µs)  

> [!IMPORTANT]
> This document establishes the official pre-optimization baseline metrics across all core server components.
> When optimizations are applied, re-run this suite to compute exact improvement percentages.

## 1. Executive Summary Table

| Category | Benchmark Subsystem | Iterations | Throughput (ops/s) | Avg Latency (µs) | P95 Latency (µs) | Allocations (B/op) | Gen0 / Gen1 / Gen2 |
|---|---|---|---|---|---|---|---|
| **Network Ingest** | Inbound Single-Packet Decode & Enqueue | 50 000 | **268 985** | 0,115 µs | 0,200 µs | 1210,8 B | 3/0/0 |
| **Network Ingest** | Inbound Coalesced Datagram Demux (5pkts/dg) | 50 000 | **309 356** | 0,733 µs | 0,800 µs | 1202,8 B | 3/0/0 |
| **Network Ingest** | Inbound Resend XOR Deobfuscation | 25 000 | **284 510** | 0,115 µs | 0,200 µs | 1268,4 B | 1/0/0 |
| **Network Egress** | Channel 0 (Control) Frame & Send | 50 000 | **483 432** | 1,793 µs | 2,800 µs | 744,5 B | 1/0/0 |
| **Network Egress** | Channel 1 (Matrix) Sequenced Frame & Send | 50 000 | **362 021** | 2,404 µs | 3,300 µs | 982,9 B | 2/0/0 |
| **Network Egress** | Channel 2 (ReliableGSS) 9-Byte Header + Send | 50 000 | **1 212 012** | 0,766 µs | 0,600 µs | 737,5 B | 2/1/0 |
| **Network Egress** | MTU Chunking & Fragmentation Logic | 10 000 | **1 904 327** | 0,303 µs | 0,600 µs | 697,0 B | 0/0/0 |
| **EventBus** | Single-Threaded Publish & Direct Dispatch | 50 000 | **10 682 391** | 0,035 µs | 0,100 µs | 32,0 B | 0/0/0 |
| **EventBus** | Multi-Threaded Enqueue (8 Threads) + Concurrent Flush | 50 000 | **7 299 909** | 0,137 µs | 0,205 µs | 5,3 B | 0/0/0 |
| **Movement** | Character Pose Clamping & State Update | 25 000 | **4 890 741** | 0,044 µs | 0,100 µs | 46,4 B | 0/0/0 |
| **Movement** | MovementRelay BroadcastCharacterPose (Unicast) | 25 000 | **1 633 571** | 0,476 µs | 0,700 µs | 224,0 B | 0/0/0 |
| **Entity Scoping** | Spatial DistanceSquared Proximity (50 Entity Cluster) | 50 000 | **8 450 371** | 0,094 µs | 0,100 µs | 8,0 B | 0/0/0 |
| **Shard Simulation** | World Tick under 10 Simulated Players | 200 | **29 046** | 34,389 µs | 52,200 µs | 56283,5 B | 0/0/0 |
| **Shard Simulation** | World Tick under 50 Simulated Players | 100 | **960** | 1041,239 µs | 6419,200 µs | 1432725,1 B | 8/2/0 |
| **Shard Simulation** | World Tick under 100 Simulated Players | 50 | **351** | 2845,790 µs | 9935,900 µs | 4034384,8 B | 11/3/0 |
| **Shard Simulation** | World Tick under 200 Simulated Players | 25 | **129** | 7722,540 µs | 15389,900 µs | 10047508,5 B | 15/5/0 |
| **Projectile Simulation** | Tick 5000 projectiles | 150 | **86** | 11650,781 µs | 14176,000 µs | 4654171,7 B | 41/37/0 |

---

## 2. Deep Breakdown by Subsystem

### Network Ingest

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Inbound Single-Packet Decode & Enqueue | 185,88 ms | 0,000 µs | 0,115 µs | 114,700 µs | 0,200 µs | 0,200 µs | 57,74 MB |
| Inbound Coalesced Datagram Demux (5pkts/dg) | 161,63 ms | 0,400 µs | 0,733 µs | 120,900 µs | 0,800 µs | 1,000 µs | 57,35 MB |
| Inbound Resend XOR Deobfuscation | 87,87 ms | 0,000 µs | 0,115 µs | 56,800 µs | 0,200 µs | 0,200 µs | 30,24 MB |

### Network Egress

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Channel 0 (Control) Frame & Send | 103,43 ms | 1,200 µs | 1,793 µs | 5180,200 µs | 2,800 µs | 4,100 µs | 35,50 MB |
| Channel 1 (Matrix) Sequenced Frame & Send | 138,11 ms | 1,600 µs | 2,404 µs | 8596,100 µs | 3,300 µs | 4,600 µs | 46,87 MB |
| Channel 2 (ReliableGSS) 9-Byte Header + Send | 41,25 ms | 0,100 µs | 0,766 µs | 12885,600 µs | 0,600 µs | 2,300 µs | 35,16 MB |
| MTU Chunking & Fragmentation Logic | 5,25 ms | 0,100 µs | 0,303 µs | 184,400 µs | 0,600 µs | 0,800 µs | 6,65 MB |

### EventBus

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Single-Threaded Publish & Direct Dispatch | 4,68 ms | 0,000 µs | 0,035 µs | 5,600 µs | 0,100 µs | 0,100 µs | 1,53 MB |
| Multi-Threaded Enqueue (8 Threads) + Concurrent Flush | 6,85 ms | 0,000 µs | 0,137 µs | 0,000 µs | 0,205 µs | 0,274 µs | 0,25 MB |

### Movement

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Character Pose Clamping & State Update | 5,11 ms | 0,000 µs | 0,044 µs | 4,700 µs | 0,100 µs | 0,100 µs | 1,11 MB |
| MovementRelay BroadcastCharacterPose (Unicast) | 15,30 ms | 0,200 µs | 0,476 µs | 273,700 µs | 0,700 µs | 1,400 µs | 5,34 MB |

### Entity Scoping

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Spatial DistanceSquared Proximity (50 Entity Cluster) | 5,92 ms | 0,000 µs | 0,094 µs | 926,000 µs | 0,100 µs | 0,200 µs | 0,38 MB |

### Shard Simulation

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| World Tick under 10 Simulated Players | 6,89 ms | 23,500 µs | 34,389 µs | 105,000 µs | 52,200 µs | 86,300 µs | 10,74 MB |
| World Tick under 50 Simulated Players | 104,13 ms | 353,300 µs | 1041,239 µs | 13479,200 µs | 6419,200 µs | 13479,200 µs | 136,64 MB |
| World Tick under 100 Simulated Players | 142,30 ms | 1128,000 µs | 2845,790 µs | 13723,300 µs | 9935,900 µs | 13723,300 µs | 192,37 MB |
| World Tick under 200 Simulated Players | 193,07 ms | 2970,900 µs | 7722,540 µs | 17829,700 µs | 15389,900 µs | 17829,700 µs | 239,55 MB |

### Projectile Simulation

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Tick 5000 projectiles | 1747,70 ms | 9342,100 µs | 11650,781 µs | 21299,600 µs | 14176,000 µs | 17245,900 µs | 665,78 MB |

## 3. Shard Tick Capacity & Scalability Analysis

Analysis of world tick duration vs the 60 Hz budget (16.66 ms = 16,666 µs):

| Simulated Players | Mean Tick (µs) | P95 Tick (µs) | Max Theoretical Tickrate (Hz) | % of 60Hz Tick Budget Consumed |
|---|---|---|---|---|
| 10 Simulated Players | 34,39 µs | 52,20 µs | **29 079 Hz** | **0,21%** |
| 50 Simulated Players | 1041,24 µs | 6419,20 µs | **960 Hz** | **6,25%** |
| 100 Simulated Players | 2845,79 µs | 9935,90 µs | **351 Hz** | **17,07%** |
| 200 Simulated Players | 7722,54 µs | 15389,90 µs | **129 Hz** | **46,34%** |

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
