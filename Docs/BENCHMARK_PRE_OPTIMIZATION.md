# Server Performance Baseline & Pre-Optimization Benchmark

**Date**: 2026-10-29 16:43:10 UTC  
**Environment**: Windows (Microsoft Windows NT 10.0.19045.0), .NET 10.0.9  
**Hardware Cores**: 16 Logical Processors  
**Target Game Tick Rate**: 60.0 Hz (16.66 ms / tick budget = 16,666 µs)  

> [!IMPORTANT]
> This document establishes the official pre-optimization baseline metrics across all core server components.
> When optimizations are applied, re-run this suite to compute exact improvement percentages.

## 1. Executive Summary Table

| Category | Benchmark Subsystem | Iterations | Throughput (ops/s) | Avg Latency (µs) | P95 Latency (µs) | Allocations (B/op) | Gen0 / Gen1 / Gen2 |
|---|---|---|---|---|---|---|---|
| **Network Ingest** | Inbound Single-Packet Decode & Enqueue | 50 000 | **186 153** | 0,136 µs | 0,200 µs | 1210,8 B | 3/0/0 |
| **Network Ingest** | Inbound Coalesced Datagram Demux (5pkts/dg) | 50 000 | **197 406** | 0,859 µs | 1,100 µs | 1202,8 B | 3/0/0 |
| **Network Ingest** | Inbound Resend XOR Deobfuscation | 25 000 | **186 310** | 0,129 µs | 0,200 µs | 1268,4 B | 1/0/0 |
| **Network Egress** | Channel 0 (Control) Frame & Send | 50 000 | **347 873** | 2,150 µs | 3,100 µs | 744,5 B | 2/0/0 |
| **Network Egress** | Channel 1 (Matrix) Sequenced Frame & Send | 50 000 | **214 035** | 4,056 µs | 4,900 µs | 978,7 B | 2/1/0 |
| **Network Egress** | Channel 2 (ReliableGSS) 9-Byte Header + Send | 50 000 | **536 741** | 1,578 µs | 1,000 µs | 737,5 B | 2/1/0 |
| **Network Egress** | MTU Chunking & Fragmentation Logic | 10 000 | **485 394** | 0,736 µs | 1,100 µs | 697,0 B | 0/0/0 |
| **EventBus** | Single-Threaded Publish & Direct Dispatch | 50 000 | **5 324 020** | 0,047 µs | 0,100 µs | 32,0 B | 0/0/0 |
| **EventBus** | Multi-Threaded Enqueue (8 Threads) + Concurrent Flush | 50 000 | **6 771 581** | 0,148 µs | 0,222 µs | 10,5 B | 0/0/0 |
| **Movement** | Character Pose Clamping & State Update | 25 000 | **3 872 007** | 0,059 µs | 0,100 µs | 46,4 B | 0/0/0 |
| **Movement** | MovementRelay BroadcastCharacterPose (Unicast) | 25 000 | **737 391** | 0,735 µs | 1,200 µs | 224,0 B | 0/0/0 |
| **Entity Scoping** | Spatial DistanceSquared Proximity (50 Entity Cluster) | 50 000 | **8 416 800** | 0,097 µs | 0,100 µs | 8,0 B | 0/0/0 |
| **Shard Simulation** | World Tick under 10 Simulated Players | 200 | **14 126** | 70,743 µs | 88,700 µs | 56283,5 B | 0/0/0 |
| **Shard Simulation** | World Tick under 50 Simulated Players | 100 | **371** | 2698,220 µs | 15281,100 µs | 1432725,1 B | 8/2/0 |
| **Shard Simulation** | World Tick under 100 Simulated Players | 50 | **217** | 4606,114 µs | 16646,700 µs | 4034384,8 B | 11/3/0 |
| **Shard Simulation** | World Tick under 200 Simulated Players | 25 | **75** | 13289,136 µs | 30343,800 µs | 10047508,5 B | 15/5/0 |
| **Projectile Simulation** | Tick 5000 projectiles | 150 | **71** | 14149,952 µs | 20037,400 µs | 4654171,7 B | 41/37/0 |

---

## 2. Deep Breakdown by Subsystem

### Network Ingest

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Inbound Single-Packet Decode & Enqueue | 268,60 ms | 0,100 µs | 0,136 µs | 123,800 µs | 0,200 µs | 0,200 µs | 57,74 MB |
| Inbound Coalesced Datagram Demux (5pkts/dg) | 253,28 ms | 0,400 µs | 0,859 µs | 172,200 µs | 1,100 µs | 1,200 µs | 57,35 MB |
| Inbound Resend XOR Deobfuscation | 134,19 ms | 0,000 µs | 0,129 µs | 56,900 µs | 0,200 µs | 0,200 µs | 30,24 MB |

### Network Egress

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Channel 0 (Control) Frame & Send | 143,73 ms | 1,300 µs | 2,150 µs | 6753,500 µs | 3,100 µs | 4,300 µs | 35,50 MB |
| Channel 1 (Matrix) Sequenced Frame & Send | 233,61 ms | 2,000 µs | 4,056 µs | 20001,800 µs | 4,900 µs | 9,600 µs | 46,67 MB |
| Channel 2 (ReliableGSS) 9-Byte Header + Send | 93,15 ms | 0,300 µs | 1,578 µs | 25357,400 µs | 1,000 µs | 1,500 µs | 35,16 MB |
| MTU Chunking & Fragmentation Logic | 20,60 ms | 0,300 µs | 0,736 µs | 1282,800 µs | 1,100 µs | 1,700 µs | 6,65 MB |

### EventBus

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Single-Threaded Publish & Direct Dispatch | 9,39 ms | 0,000 µs | 0,047 µs | 55,900 µs | 0,100 µs | 0,100 µs | 1,53 MB |
| Multi-Threaded Enqueue (8 Threads) + Concurrent Flush | 7,38 ms | 0,000 µs | 0,148 µs | 0,000 µs | 0,222 µs | 0,295 µs | 0,50 MB |

### Movement

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Character Pose Clamping & State Update | 6,46 ms | 0,000 µs | 0,059 µs | 46,700 µs | 0,100 µs | 0,200 µs | 1,11 MB |
| MovementRelay BroadcastCharacterPose (Unicast) | 33,90 ms | 0,200 µs | 0,735 µs | 122,000 µs | 1,200 µs | 2,100 µs | 5,34 MB |

### Entity Scoping

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Spatial DistanceSquared Proximity (50 Entity Cluster) | 5,94 ms | 0,000 µs | 0,097 µs | 2096,800 µs | 0,100 µs | 0,100 µs | 0,38 MB |

### Shard Simulation

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| World Tick under 10 Simulated Players | 14,16 ms | 49,300 µs | 70,743 µs | 133,000 µs | 88,700 µs | 119,200 µs | 10,74 MB |
| World Tick under 50 Simulated Players | 269,85 ms | 442,300 µs | 2698,220 µs | 26961,600 µs | 15281,100 µs | 26961,600 µs | 136,64 MB |
| World Tick under 100 Simulated Players | 230,32 ms | 1243,800 µs | 4606,114 µs | 20021,000 µs | 16646,700 µs | 20021,000 µs | 192,37 MB |
| World Tick under 200 Simulated Players | 332,24 ms | 3907,300 µs | 13289,136 µs | 35768,300 µs | 30343,800 µs | 35768,300 µs | 239,55 MB |

### Projectile Simulation

| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |
|---|---|---|---|---|---|---|---|
| Tick 5000 projectiles | 2122,60 ms | 9388,100 µs | 14149,952 µs | 39564,600 µs | 20037,400 µs | 28083,300 µs | 665,78 MB |

## 3. Shard Tick Capacity & Scalability Analysis

Analysis of world tick duration vs the 60 Hz budget (16.66 ms = 16,666 µs):

| Simulated Players | Mean Tick (µs) | P95 Tick (µs) | Max Theoretical Tickrate (Hz) | % of 60Hz Tick Budget Consumed |
|---|---|---|---|---|
| 10 Simulated Players | 70,74 µs | 88,70 µs | **14 136 Hz** | **0,42%** |
| 50 Simulated Players | 2698,22 µs | 15281,10 µs | **371 Hz** | **16,19%** |
| 100 Simulated Players | 4606,11 µs | 16646,70 µs | **217 Hz** | **27,64%** |
| 200 Simulated Players | 13289,14 µs | 30343,80 µs | **75 Hz** | **79,74%** |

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
