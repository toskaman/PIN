# Server Performance Baseline & Pre-Optimization Benchmark

**Date**: 2026-10-25 11:12:35 UTC  
**Environment**: Windows (Microsoft Windows NT 10.0.19045.0), .NET 10.0.9  
**Hardware Cores**: 16 Logical Processors  
**Target Game Tick Rate**: 60.0 Hz (16.66 ms / tick budget = 16,666 µs)  

> [!IMPORTANT]
> This document establishes the official pre-optimization baseline metrics across all core server components.
> When optimizations are applied, re-run this suite to compute exact improvement percentages.

## 1. Executive Summary Table

| Category | Benchmark Subsystem | Iterations | Throughput (ops/s) | Avg Latency (µs) | P95 Latency (µs) | Allocations (B/op) | Gen0 / Gen1 / Gen2 |
|---|---|---|---|---|---|---|---|
| **Network Ingest** | Inbound Single-Packet Decode & Enqueue | 50 000 | **271 048** | 0,144 µs | 0,200 µs | 1210,8 B | 3/0/0 |
| **Network Ingest** | Inbound Coalesced Datagram Demux (5pkts/dg) | 50 000 | **278 376** | 0,771 µs | 0,900 µs | 1202,8 B | 3/0/0 |
| **Network Ingest** | Inbound Resend XOR Deobfuscation | 25 000 | **228 375** | 0,151 µs | 0,200 µs | 1268,4 B | 1/0/0 |
| **Network Egress** | Channel 0 (Control) Frame & Send | 50 000 | **407 042** | 2,294 µs | 3,400 µs | 744,5 B | 1/0/0 |
| **Network Egress** | Channel 1 (Matrix) Sequenced Frame & Send | 50 000 | **311 469** | 3,020 µs | 3,900 µs | 982,9 B | 2/0/0 |
| **Network Egress** | Channel 2 (ReliableGSS) 9-Byte Header + Send | 50 000 | **562 449** | 1,749 µs | 1,300 µs | 737,5 B | 2/1/0 |
| **Network Egress** | MTU Chunking & Fragmentation Logic | 10 000 | **1 179 899** | 0,820 µs | 1,200 µs | 697,0 B | 0/0/0 |
| **EventBus** | Single-Threaded Publish & Direct Dispatch | 50 000 | **12 399 871** | 0,054 µs | 0,100 µs | 32,0 B | 0/0/0 |
| **EventBus** | Multi-Threaded Enqueue (8 Threads) + Concurrent Flush | 50 000 | **7 845 845** | 0,127 µs | 0,191 µs | 5,3 B | 0/0/0 |
| **Movement** | Character Pose Clamping & State Update | 25 000 | **4 452 360** | 0,184 µs | 0,200 µs | 104,0 B | 0/0/0 |
| **Movement** | MovementRelay BroadcastCharacterPose (Unicast) | 25 000 | **1 691 177** | 0,566 µs | 0,800 µs | 224,0 B | 0/0/0 |
| **Entity Scoping** | Spatial DistanceSquared Proximity (50 Entity Cluster) | 50 000 | **2 663 244** | 0,345 µs | 0,500 µs | 8,0 B | 0/0/0 |
| **Shard Simulation** | World Tick under 10 Simulated Players | 200 | **10 534** | 94,880 µs | 137,600 µs | 56283,5 B | 0/0/0 |
| **Shard Simulation** | World Tick under 50 Simulated Players | 100 | **414** | 2416,397 µs | 8129,200 µs | 1432725,1 B | 8/2/0 |
| **Shard Simulation** | World Tick under 100 Simulated Players | 50 | **167** | 5983,716 µs | 14347,000 µs | 4034384,8 B | 11/3/0 |
| **Shard Simulation** | World Tick under 200 Simulated Players | 25 | **59** | 16965,104 µs | 25394,300 µs | 10047508,5 B | 15/5/0 |
| **Projectile Simulation** | Tick 5000 projectiles | 150 | **24** | 42465,115 µs | 48060,800 µs | 4654171,7 B | 41/37/0 |

---

## 2. Deep Breakdown by Subsystem

### Network Ingest

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Inbound Single-Packet Decode & Enqueue | 184,47 ms | 0,100 µs | 0,144 µs | 119,200 µs | 0,200 µs | 0,200 µs | 57,74 MB |
| Inbound Coalesced Datagram Demux (5pkts/dg) | 179,61 ms | 0,600 µs | 0,771 µs | 113,500 µs | 0,900 µs | 1,100 µs | 57,35 MB |
| Inbound Resend XOR Deobfuscation | 109,47 ms | 0,100 µs | 0,151 µs | 222,700 µs | 0,200 µs | 0,200 µs | 30,24 MB |

### Network Egress

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Channel 0 (Control) Frame & Send | 122,84 ms | 1,500 µs | 2,294 µs | 7040,000 µs | 3,400 µs | 5,000 µs | 35,50 MB |
| Channel 1 (Matrix) Sequenced Frame & Send | 160,53 ms | 2,100 µs | 3,020 µs | 10680,300 µs | 3,900 µs | 5,000 µs | 46,87 MB |
| Channel 2 (ReliableGSS) 9-Byte Header + Send | 88,90 ms | 0,500 µs | 1,749 µs | 22023,400 µs | 1,300 µs | 2,700 µs | 35,16 MB |
| MTU Chunking & Fragmentation Logic | 8,48 ms | 0,500 µs | 0,820 µs | 363,500 µs | 1,200 µs | 1,600 µs | 6,65 MB |

### EventBus

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Single-Threaded Publish & Direct Dispatch | 4,03 ms | 0,000 µs | 0,054 µs | 86,600 µs | 0,100 µs | 0,100 µs | 1,53 MB |
| Multi-Threaded Enqueue (8 Threads) + Concurrent Flush | 6,37 ms | 0,000 µs | 0,127 µs | 0,000 µs | 0,191 µs | 0,255 µs | 0,25 MB |

### Movement

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Character Pose Clamping & State Update | 5,62 ms | 0,000 µs | 0,184 µs | 64,400 µs | 0,200 µs | 0,700 µs | 2,48 MB |
| MovementRelay BroadcastCharacterPose (Unicast) | 14,78 ms | 0,400 µs | 0,566 µs | 29,400 µs | 0,800 µs | 1,200 µs | 5,34 MB |

### Entity Scoping

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Spatial DistanceSquared Proximity (50 Entity Cluster) | 18,77 ms | 0,200 µs | 0,345 µs | 72,000 µs | 0,500 µs | 0,500 µs | 0,38 MB |

### Shard Simulation

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| World Tick under 10 Simulated Players | 18,99 ms | 74,200 µs | 94,880 µs | 190,700 µs | 137,600 µs | 169,600 µs | 10,74 MB |
| World Tick under 50 Simulated Players | 241,66 ms | 1487,400 µs | 2416,397 µs | 16792,400 µs | 8129,200 µs | 16792,400 µs | 136,64 MB |
| World Tick under 100 Simulated Players | 299,20 ms | 4264,900 µs | 5983,716 µs | 18066,400 µs | 14347,000 µs | 18066,400 µs | 192,37 MB |
| World Tick under 200 Simulated Players | 424,14 ms | 10844,600 µs | 16965,104 µs | 25639,800 µs | 25394,300 µs | 25639,800 µs | 239,55 MB |

### Projectile Simulation

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Tick 5000 projectiles | 6369,86 ms | 38567,700 µs | 42465,115 µs | 52016,500 µs | 48060,800 µs | 51639,900 µs | 665,78 MB |

## 3. Shard Tick Capacity & Scalability Analysis

Analysis of world tick duration vs the 60 Hz budget (16.66 ms = 16,666 µs):

| Simulated Players | Mean Tick (µs) | P95 Tick (µs) | Max Theoretical Tickrate (Hz) | % of 60Hz Tick Budget Consumed |
|---|---|---|---|---|
| 10 Simulated Players | 94,88 µs | 137,60 µs | **10 540 Hz** | **0,57%** |
| 50 Simulated Players | 2416,40 µs | 8129,20 µs | **414 Hz** | **14,50%** |
| 100 Simulated Players | 5983,72 µs | 14347,00 µs | **167 Hz** | **35,90%** |
| 200 Simulated Players | 16965,10 µs | 25394,30 µs | **59 Hz** | **101,79%** |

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
