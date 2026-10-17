# Server Performance Baseline & Pre-Optimization Benchmark

**Date**: 2026-10-17 03:06:46 UTC  
**Environment**: Windows (Microsoft Windows NT 10.0.19045.0), .NET 10.0.9  
**Hardware Cores**: 16 Logical Processors  
**Target Game Tick Rate**: 60.0 Hz (16.66 ms / tick budget = 16,666 µs)  

> [!IMPORTANT]
> This document establishes the official pre-optimization baseline metrics across all core server components.
> When optimizations are applied, re-run this suite to compute exact improvement percentages.

## 1. Executive Summary Table

| Category | Benchmark Subsystem | Iterations | Throughput (ops/s) | Avg Latency (µs) | P95 Latency (µs) | Allocations (B/op) | Gen0 / Gen1 / Gen2 |
|---|---|---|---|---|---|---|---|
| **Network Ingest** | Inbound Single-Packet Decode & Enqueue | 50 000 | **279 135** | 0,148 µs | 0,200 µs | 1210,8 B | 3/0/0 |
| **Network Ingest** | Inbound Coalesced Datagram Demux (5pkts/dg) | 50 000 | **285 746** | 0,820 µs | 0,900 µs | 1202,8 B | 3/0/0 |
| **Network Ingest** | Inbound Resend XOR Deobfuscation | 25 000 | **262 268** | 0,149 µs | 0,200 µs | 1268,4 B | 1/0/0 |
| **Network Egress** | Channel 0 (Control) Frame & Send | 50 000 | **528 024** | 1,743 µs | 2,000 µs | 744,5 B | 1/0/0 |
| **Network Egress** | Channel 1 (Matrix) Sequenced Frame & Send | 50 000 | **324 445** | 2,881 µs | 3,000 µs | 978,7 B | 2/0/0 |
| **Network Egress** | Channel 2 (ReliableGSS) 9-Byte Header + Send | 50 000 | **891 061** | 1,097 µs | 1,100 µs | 737,5 B | 2/1/0 |
| **Network Egress** | MTU Chunking & Fragmentation Logic | 10 000 | **1 070 057** | 0,909 µs | 1,000 µs | 697,0 B | 0/0/0 |
| **EventBus** | Single-Threaded Publish & Direct Dispatch | 50 000 | **14 058 766** | 0,046 µs | 0,100 µs | 32,0 B | 0/0/0 |
| **EventBus** | Multi-Threaded Enqueue (8 Threads) + Concurrent Flush | 50 000 | **6 809 299** | 0,147 µs | 0,220 µs | 2,6 B | 0/0/0 |
| **Movement** | Character Pose Clamping & State Update | 25 000 | **7 652 515** | 0,105 µs | 0,100 µs | 104,0 B | 0/0/0 |
| **Movement** | MovementRelay BroadcastCharacterPose (Unicast) | 25 000 | **1 308 270** | 0,739 µs | 0,800 µs | 224,0 B | 0/0/0 |
| **Entity Scoping** | Spatial DistanceSquared Proximity (50 Entity Cluster) | 50 000 | **3 551 237** | 0,261 µs | 0,300 µs | 8,0 B | 0/0/0 |
| **Shard Simulation** | World Tick under 10 Simulated Players | 200 | **15 080** | 66,290 µs | 76,200 µs | 56283,5 B | 0/0/0 |
| **Shard Simulation** | World Tick under 50 Simulated Players | 100 | **548** | 1823,331 µs | 4637,200 µs | 1432725,1 B | 8/2/0 |
| **Shard Simulation** | World Tick under 100 Simulated Players | 50 | **192** | 5196,418 µs | 11537,500 µs | 4034384,8 B | 11/3/0 |
| **Shard Simulation** | World Tick under 200 Simulated Players | 25 | **66** | 15063,448 µs | 20518,600 µs | 10047509,1 B | 16/6/1 |
| **Projectile Simulation** | Tick 5000 projectiles | 150 | **25** | 39928,381 µs | 42065,100 µs | 4654171,7 B | 41/37/0 |

---

## 2. Deep Breakdown by Subsystem

### Network Ingest

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Inbound Single-Packet Decode & Enqueue | 179,13 ms | 0,100 µs | 0,148 µs | 107,500 µs | 0,200 µs | 0,200 µs | 57,74 MB |
| Inbound Coalesced Datagram Demux (5pkts/dg) | 174,98 ms | 0,700 µs | 0,820 µs | 108,400 µs | 0,900 µs | 0,900 µs | 57,35 MB |
| Inbound Resend XOR Deobfuscation | 95,32 ms | 0,100 µs | 0,149 µs | 41,900 µs | 0,200 µs | 0,200 µs | 30,24 MB |

### Network Egress

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Channel 0 (Control) Frame & Send | 94,69 ms | 1,500 µs | 1,743 µs | 2103,500 µs | 2,000 µs | 2,200 µs | 35,50 MB |
| Channel 1 (Matrix) Sequenced Frame & Send | 154,11 ms | 2,300 µs | 2,881 µs | 5523,500 µs | 3,000 µs | 4,500 µs | 46,67 MB |
| Channel 2 (ReliableGSS) 9-Byte Header + Send | 56,11 ms | 0,600 µs | 1,097 µs | 10295,200 µs | 1,100 µs | 1,200 µs | 35,16 MB |
| MTU Chunking & Fragmentation Logic | 9,35 ms | 0,500 µs | 0,909 µs | 1906,400 µs | 1,000 µs | 1,200 µs | 6,65 MB |

### EventBus

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Single-Threaded Publish & Direct Dispatch | 3,56 ms | 0,000 µs | 0,046 µs | 3,000 µs | 0,100 µs | 0,100 µs | 1,53 MB |
| Multi-Threaded Enqueue (8 Threads) + Concurrent Flush | 7,34 ms | 0,000 µs | 0,147 µs | 0,000 µs | 0,220 µs | 0,294 µs | 0,13 MB |

### Movement

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Character Pose Clamping & State Update | 3,27 ms | 0,000 µs | 0,105 µs | 3,800 µs | 0,100 µs | 0,500 µs | 2,48 MB |
| MovementRelay BroadcastCharacterPose (Unicast) | 19,11 ms | 0,600 µs | 0,739 µs | 16,300 µs | 0,800 µs | 1,200 µs | 5,34 MB |

### Entity Scoping

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Spatial DistanceSquared Proximity (50 Entity Cluster) | 14,08 ms | 0,200 µs | 0,261 µs | 4,500 µs | 0,300 µs | 0,300 µs | 0,38 MB |

### Shard Simulation

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| World Tick under 10 Simulated Players | 13,26 ms | 63,200 µs | 66,290 µs | 83,600 µs | 76,200 µs | 82,200 µs | 10,74 MB |
| World Tick under 50 Simulated Players | 182,34 ms | 1427,600 µs | 1823,331 µs | 10320,000 µs | 4637,200 µs | 10320,000 µs | 136,64 MB |
| World Tick under 100 Simulated Players | 259,83 ms | 4051,400 µs | 5196,418 µs | 12788,500 µs | 11537,500 µs | 12788,500 µs | 192,37 MB |
| World Tick under 200 Simulated Players | 376,59 ms | 10081,200 µs | 15063,448 µs | 51893,800 µs | 20518,600 µs | 51893,800 µs | 239,55 MB |

### Projectile Simulation

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Tick 5000 projectiles | 5989,29 ms | 38660,100 µs | 39928,381 µs | 43369,200 µs | 42065,100 µs | 43088,700 µs | 665,78 MB |

## 3. Shard Tick Capacity & Scalability Analysis

Analysis of world tick duration vs the 60 Hz budget (16.66 ms = 16,666 µs):

| Simulated Players | Mean Tick (µs) | P95 Tick (µs) | Max Theoretical Tickrate (Hz) | % of 60Hz Tick Budget Consumed |
|---|---|---|---|---|
| 10 Simulated Players | 66,29 µs | 76,20 µs | **15 085 Hz** | **0,40%** |
| 50 Simulated Players | 1823,33 µs | 4637,20 µs | **548 Hz** | **10,94%** |
| 100 Simulated Players | 5196,42 µs | 11537,50 µs | **192 Hz** | **31,18%** |
| 200 Simulated Players | 15063,45 µs | 20518,60 µs | **66 Hz** | **90,38%** |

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
