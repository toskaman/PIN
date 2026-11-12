# Server Performance Baseline & Pre-Optimization Benchmark

**Date**: 2026-11-12 13:08:23 UTC  
**Environment**: Windows (Microsoft Windows NT 10.0.19045.0), .NET 10.0.9  
**Hardware Cores**: 16 Logical Processors  
**Target Game Tick Rate**: 60.0 Hz (16.66 ms / tick budget = 16,666 µs)  

> [!IMPORTANT]
> This document establishes the official pre-optimization baseline metrics across all core server components.
> When optimizations are applied, re-run this suite to compute exact improvement percentages.

## 1. Executive Summary Table

| Category | Benchmark Subsystem | Iterations | Throughput (ops/s) | Avg Latency (µs) | P95 Latency (µs) | Allocations (B/op) | Gen0 / Gen1 / Gen2 |
|---|---|---|---|---|---|---|---|
| **Network Ingest** | Inbound Single-Packet Decode & Enqueue | 50 000 | **202 131** | 0,149 µs | 0,200 µs | 1210,8 B | 3/0/0 |
| **Network Ingest** | Inbound Coalesced Datagram Demux (5pkts/dg) | 50 000 | **270 352** | 0,789 µs | 0,800 µs | 1202,8 B | 3/0/0 |
| **Network Ingest** | Inbound Resend XOR Deobfuscation | 25 000 | **265 918** | 0,126 µs | 0,200 µs | 1268,4 B | 1/0/0 |
| **Network Egress** | Channel 0 (Control) Frame & Send | 50 000 | **498 710** | 1,841 µs | 2,300 µs | 744,5 B | 1/0/0 |
| **Network Egress** | Channel 1 (Matrix) Sequenced Frame & Send | 50 000 | **295 656** | 3,161 µs | 3,200 µs | 978,7 B | 2/0/0 |
| **Network Egress** | Channel 2 (ReliableGSS) 9-Byte Header + Send | 50 000 | **748 401** | 1,307 µs | 1,200 µs | 737,5 B | 2/1/0 |
| **Network Egress** | MTU Chunking & Fragmentation Logic | 10 000 | **1 129 408** | 0,856 µs | 1,100 µs | 697,0 B | 0/0/0 |
| **EventBus** | Single-Threaded Publish & Direct Dispatch | 50 000 | **13 842 746** | 0,047 µs | 0,100 µs | 32,0 B | 0/0/0 |
| **EventBus** | Multi-Threaded Enqueue (8 Threads) + Concurrent Flush | 50 000 | **7 730 963** | 0,129 µs | 0,194 µs | 1,3 B | 0/0/0 |
| **Movement** | Character Pose Clamping & State Update | 25 000 | **7 470 715** | 0,107 µs | 0,200 µs | 104,0 B | 0/0/0 |
| **Movement** | MovementRelay BroadcastCharacterPose (Unicast) | 25 000 | **1 207 438** | 0,797 µs | 1,000 µs | 224,0 B | 0/0/0 |
| **Entity Scoping** | Spatial DistanceSquared Proximity (50 Entity Cluster) | 50 000 | **3 423 977** | 0,270 µs | 0,300 µs | 8,0 B | 0/0/0 |
| **Shard Simulation** | World Tick under 10 Simulated Players | 200 | **12 830** | 77,909 µs | 95,400 µs | 56283,5 B | 0/0/0 |
| **Shard Simulation** | World Tick under 50 Simulated Players | 100 | **426** | 2348,502 µs | 7374,000 µs | 1432725,1 B | 8/2/0 |
| **Shard Simulation** | World Tick under 100 Simulated Players | 50 | **153** | 6548,320 µs | 15936,400 µs | 4034384,8 B | 11/3/0 |
| **Shard Simulation** | World Tick under 200 Simulated Players | 25 | **65** | 15413,176 µs | 23289,600 µs | 10047508,5 B | 15/5/0 |
| **Projectile Simulation** | Tick 5000 projectiles | 150 | **25** | 39631,616 µs | 42285,000 µs | 4654171,7 B | 41/37/0 |

---

## 2. Deep Breakdown by Subsystem

### Network Ingest

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Inbound Single-Packet Decode & Enqueue | 247,36 ms | 0,100 µs | 0,149 µs | 216,000 µs | 0,200 µs | 0,200 µs | 57,74 MB |
| Inbound Coalesced Datagram Demux (5pkts/dg) | 184,94 ms | 0,700 µs | 0,789 µs | 112,400 µs | 0,800 µs | 0,900 µs | 57,35 MB |
| Inbound Resend XOR Deobfuscation | 94,01 ms | 0,100 µs | 0,126 µs | 64,800 µs | 0,200 µs | 0,200 µs | 30,24 MB |

### Network Egress

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Channel 0 (Control) Frame & Send | 100,26 ms | 1,500 µs | 1,841 µs | 2805,500 µs | 2,300 µs | 3,400 µs | 35,50 MB |
| Channel 1 (Matrix) Sequenced Frame & Send | 169,12 ms | 2,300 µs | 3,161 µs | 10674,900 µs | 3,200 µs | 5,100 µs | 46,67 MB |
| Channel 2 (ReliableGSS) 9-Byte Header + Send | 66,81 ms | 0,600 µs | 1,307 µs | 16477,400 µs | 1,200 µs | 1,400 µs | 35,16 MB |
| MTU Chunking & Fragmentation Logic | 8,85 ms | 0,500 µs | 0,856 µs | 503,300 µs | 1,100 µs | 1,500 µs | 6,65 MB |

### EventBus

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Single-Threaded Publish & Direct Dispatch | 3,61 ms | 0,000 µs | 0,047 µs | 3,900 µs | 0,100 µs | 0,100 µs | 1,53 MB |
| Multi-Threaded Enqueue (8 Threads) + Concurrent Flush | 6,47 ms | 0,000 µs | 0,129 µs | 0,000 µs | 0,194 µs | 0,259 µs | 0,06 MB |

### Movement

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Character Pose Clamping & State Update | 3,35 ms | 0,000 µs | 0,107 µs | 6,200 µs | 0,200 µs | 0,500 µs | 2,48 MB |
| MovementRelay BroadcastCharacterPose (Unicast) | 20,70 ms | 0,500 µs | 0,797 µs | 22,900 µs | 1,000 µs | 1,400 µs | 5,34 MB |

### Entity Scoping

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Spatial DistanceSquared Proximity (50 Entity Cluster) | 14,60 ms | 0,200 µs | 0,270 µs | 7,700 µs | 0,300 µs | 0,400 µs | 0,38 MB |

### Shard Simulation

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| World Tick under 10 Simulated Players | 15,59 ms | 61,700 µs | 77,909 µs | 158,700 µs | 95,400 µs | 131,500 µs | 10,74 MB |
| World Tick under 50 Simulated Players | 234,87 ms | 1580,300 µs | 2348,502 µs | 17150,000 µs | 7374,000 µs | 17150,000 µs | 136,64 MB |
| World Tick under 100 Simulated Players | 327,44 ms | 4475,800 µs | 6548,320 µs | 19620,000 µs | 15936,400 µs | 19620,000 µs | 192,37 MB |
| World Tick under 200 Simulated Players | 385,34 ms | 11128,500 µs | 15413,176 µs | 24319,500 µs | 23289,600 µs | 24319,500 µs | 239,55 MB |

### Projectile Simulation

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Tick 5000 projectiles | 5944,84 ms | 37475,100 µs | 39631,616 µs | 47677,900 µs | 42285,000 µs | 43070,700 µs | 665,78 MB |

## 3. Shard Tick Capacity & Scalability Analysis

Analysis of world tick duration vs the 60 Hz budget (16.66 ms = 16,666 µs):

| Simulated Players | Mean Tick (µs) | P95 Tick (µs) | Max Theoretical Tickrate (Hz) | % of 60Hz Tick Budget Consumed |
|---|---|---|---|---|
| 10 Simulated Players | 77,91 µs | 95,40 µs | **12 835 Hz** | **0,47%** |
| 50 Simulated Players | 2348,50 µs | 7374,00 µs | **426 Hz** | **14,09%** |
| 100 Simulated Players | 6548,32 µs | 15936,40 µs | **153 Hz** | **39,29%** |
| 200 Simulated Players | 15413,18 µs | 23289,60 µs | **65 Hz** | **92,48%** |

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
