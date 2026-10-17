# Server Performance Baseline & Pre-Optimization Benchmark

**Date**: 2026-10-17 02:04:56 UTC  
**Environment**: Windows (Microsoft Windows NT 10.0.19045.0), .NET 10.0.9  
**Hardware Cores**: 16 Logical Processors  
**Target Game Tick Rate**: 60.0 Hz (16.66 ms / tick budget = 16,666 µs)  

> [!IMPORTANT]
> This document establishes the official pre-optimization baseline metrics across all core server components.
> When optimizations are applied, re-run this suite to compute exact improvement percentages.

## 1. Executive Summary Table

| Category | Benchmark Subsystem | Iterations | Throughput (ops/s) | Avg Latency (µs) | P95 Latency (µs) | Allocations (B/op) | Gen0 / Gen1 / Gen2 |
|---|---|---|---|---|---|---|---|
| **Network Ingest** | Inbound Single-Packet Decode & Enqueue | 50 000 | **169 333** | 0,193 µs | 0,200 µs | 1210,8 B | 3/0/0 |
| **Network Ingest** | Inbound Coalesced Datagram Demux (5pkts/dg) | 50 000 | **191 158** | 1,154 µs | 1,300 µs | 1202,8 B | 3/0/0 |
| **Network Ingest** | Inbound Resend XOR Deobfuscation | 25 000 | **181 255** | 0,173 µs | 0,200 µs | 1268,4 B | 1/0/0 |
| **Network Egress** | Channel 0 (Control) Frame & Send | 50 000 | **322 254** | 2,765 µs | 3,400 µs | 744,5 B | 2/1/0 |
| **Network Egress** | Channel 1 (Matrix) Sequenced Frame & Send | 50 000 | **226 439** | 4,214 µs | 4,800 µs | 978,7 B | 2/0/0 |
| **Network Egress** | Channel 2 (ReliableGSS) 9-Byte Header + Send | 50 000 | **657 737** | 1,489 µs | 1,300 µs | 737,5 B | 2/1/0 |
| **Network Egress** | MTU Chunking & Fragmentation Logic | 10 000 | **862 977** | 1,129 µs | 1,200 µs | 697,0 B | 0/0/0 |
| **EventBus** | Single-Threaded Publish & Direct Dispatch | 50 000 | **10 993 118** | 0,063 µs | 0,100 µs | 32,0 B | 0/0/0 |
| **EventBus** | Multi-Threaded Enqueue (8 Threads) + Concurrent Flush | 50 000 | **7 284 382** | 0,137 µs | 0,206 µs | 5,3 B | 0/0/0 |
| **Movement** | Character Pose Clamping & State Update | 25 000 | **5 391 998** | 0,156 µs | 0,200 µs | 104,0 B | 0/0/0 |
| **Movement** | MovementRelay BroadcastCharacterPose (Unicast) | 25 000 | **908 605** | 1,070 µs | 1,300 µs | 224,0 B | 0/0/0 |
| **Entity Scoping** | Spatial DistanceSquared Proximity (50 Entity Cluster) | 50 000 | **2 393 960** | 0,392 µs | 0,500 µs | 8,0 B | 0/0/0 |
| **Shard Simulation** | World Tick under 10 Simulated Players | 200 | **11 025** | 90,644 µs | 114,200 µs | 56283,5 B | 0/0/0 |
| **Shard Simulation** | World Tick under 50 Simulated Players | 100 | **395** | 2529,797 µs | 8591,000 µs | 1432725,1 B | 8/2/0 |
| **Shard Simulation** | World Tick under 100 Simulated Players | 50 | **141** | 7098,598 µs | 16493,900 µs | 4034384,8 B | 11/3/0 |
| **Shard Simulation** | World Tick under 200 Simulated Players | 25 | **51** | 19728,572 µs | 28191,200 µs | 10047509,1 B | 16/6/1 |
| **Projectile Simulation** | Tick 5000 projectiles | 150 | **20** | 50289,518 µs | 53754,900 µs | 4654171,7 B | 41/37/0 |

---

## 2. Deep Breakdown by Subsystem

### Network Ingest

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Inbound Single-Packet Decode & Enqueue | 295,28 ms | 0,100 µs | 0,193 µs | 114,900 µs | 0,200 µs | 0,300 µs | 57,74 MB |
| Inbound Coalesced Datagram Demux (5pkts/dg) | 261,56 ms | 0,800 µs | 1,154 µs | 128,900 µs | 1,300 µs | 1,400 µs | 57,35 MB |
| Inbound Resend XOR Deobfuscation | 137,93 ms | 0,100 µs | 0,173 µs | 107,100 µs | 0,200 µs | 0,200 µs | 30,24 MB |

### Network Egress

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Channel 0 (Control) Frame & Send | 155,16 ms | 1,600 µs | 2,765 µs | 4843,200 µs | 3,400 µs | 4,400 µs | 35,50 MB |
| Channel 1 (Matrix) Sequenced Frame & Send | 220,81 ms | 2,200 µs | 4,214 µs | 9477,200 µs | 4,800 µs | 7,400 µs | 46,67 MB |
| Channel 2 (ReliableGSS) 9-Byte Header + Send | 76,02 ms | 0,600 µs | 1,489 µs | 16684,100 µs | 1,300 µs | 2,700 µs | 35,16 MB |
| MTU Chunking & Fragmentation Logic | 11,59 ms | 0,500 µs | 1,129 µs | 2460,600 µs | 1,200 µs | 1,500 µs | 6,65 MB |

### EventBus

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Single-Threaded Publish & Direct Dispatch | 4,55 ms | 0,000 µs | 0,063 µs | 13,000 µs | 0,100 µs | 0,100 µs | 1,53 MB |
| Multi-Threaded Enqueue (8 Threads) + Concurrent Flush | 6,86 ms | 0,000 µs | 0,137 µs | 0,000 µs | 0,206 µs | 0,275 µs | 0,25 MB |

### Movement

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Character Pose Clamping & State Update | 4,64 ms | 0,000 µs | 0,156 µs | 7,700 µs | 0,200 µs | 0,500 µs | 2,48 MB |
| MovementRelay BroadcastCharacterPose (Unicast) | 27,51 ms | 0,700 µs | 1,070 µs | 41,600 µs | 1,300 µs | 1,900 µs | 5,34 MB |

### Entity Scoping

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Spatial DistanceSquared Proximity (50 Entity Cluster) | 20,89 ms | 0,200 µs | 0,392 µs | 20,600 µs | 0,500 µs | 0,500 µs | 0,38 MB |

### Shard Simulation

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| World Tick under 10 Simulated Players | 18,14 ms | 63,400 µs | 90,644 µs | 188,100 µs | 114,200 µs | 183,700 µs | 10,74 MB |
| World Tick under 50 Simulated Players | 252,99 ms | 1604,000 µs | 2529,797 µs | 15595,500 µs | 8591,000 µs | 15595,500 µs | 136,64 MB |
| World Tick under 100 Simulated Players | 354,94 ms | 4981,200 µs | 7098,598 µs | 19489,200 µs | 16493,900 µs | 19489,200 µs | 192,37 MB |
| World Tick under 200 Simulated Players | 493,22 ms | 12791,400 µs | 19728,572 µs | 55027,800 µs | 28191,200 µs | 55027,800 µs | 239,55 MB |

### Projectile Simulation

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Tick 5000 projectiles | 7543,48 ms | 47697,000 µs | 50289,518 µs | 55667,500 µs | 53754,900 µs | 55407,100 µs | 665,78 MB |

## 3. Shard Tick Capacity & Scalability Analysis

Analysis of world tick duration vs the 60 Hz budget (16.66 ms = 16,666 µs):

| Simulated Players | Mean Tick (µs) | P95 Tick (µs) | Max Theoretical Tickrate (Hz) | % of 60Hz Tick Budget Consumed |
|---|---|---|---|---|
| 10 Simulated Players | 90,64 µs | 114,20 µs | **11 032 Hz** | **0,54%** |
| 50 Simulated Players | 2529,80 µs | 8591,00 µs | **395 Hz** | **15,18%** |
| 100 Simulated Players | 7098,60 µs | 16493,90 µs | **141 Hz** | **42,59%** |
| 200 Simulated Players | 19728,57 µs | 28191,20 µs | **51 Hz** | **118,37%** |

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
