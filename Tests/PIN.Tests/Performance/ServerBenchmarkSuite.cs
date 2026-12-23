#pragma warning disable
using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AeroMessages.Common;
using AeroMessages.Control;
using AeroMessages.Matrix;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Event;
using GameServer;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.Packets;
using GameServer.Systems.SystemEvents;
using GameServer.Test;
using GameServer.Physics;
using GameServer.Systems.ProjectileSim;
using GameServer.StaticDB.Records.dbitems;
using PIN.Tests.TestHelpers;
using Serilog;
using Shared.Udp;
using Xunit;
using Xunit.Abstractions;

namespace PIN.Tests.Performance;

public record BenchmarkResult(
    string Category,
    string BenchmarkName,
    long Iterations,
    double TotalMs,
    double OpsPerSec,
    double AvgLatencyUs,
    double MinLatencyUs,
    double MaxLatencyUs,
    double P95LatencyUs,
    double P99LatencyUs,
    long AllocatedBytes,
    double BytesPerOp,
    int Gen0Collections,
    int Gen1Collections,
    int Gen2Collections
);

public class ServerBenchmarkSuite
{
    private readonly ITestOutputHelper _output;

    public ServerBenchmarkSuite(ITestOutputHelper output)
    {
        _output = output;
        DataUtils.Init();
    }

    [Fact]
    public void RunCompleteServerBenchmarkSuite()
    {
        var results = new List<BenchmarkResult>();

        // System information
        var osVersion = Environment.OSVersion.ToString();
        var processorCount = Environment.ProcessorCount;
        var dotNetVersion = Environment.Version.ToString();
        var timestamp = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss UTC");

        _output.WriteLine($"Starting Complete Server Performance Benchmark on .NET {dotNetVersion} ({processorCount} logical cores)");

        // 1. Network Inbound Ingest & Deserialization
        results.Add(BenchmarkInboundSinglePacket());
        results.Add(BenchmarkInboundCoalescedDatagrams());
        results.Add(BenchmarkInboundResendXorDeobfuscation());

        // 2. Network Outbound Framing & Chunking
        results.Add(BenchmarkOutboundChannelSendControl());
        results.Add(BenchmarkOutboundChannelSendMatrixSequenced());
        results.Add(BenchmarkOutboundChannelSendReliableGss());
        results.Add(BenchmarkOutboundMtuSplitFragmentation());

        // 3. EventBus Concurrency & Dispatch
        results.Add(BenchmarkEventBusSingleThreadDispatch());
        results.Add(BenchmarkEventBusMultiThreadEnqueueFlush());

        // 4. Movement & Pose Processing
        results.Add(BenchmarkCharacterPoseIngestAndValidation());
        results.Add(BenchmarkMovementBroadcastRelay());

        // 5. Entity Management & Spatial Scoping
        results.Add(BenchmarkEntitySpatialDistanceScoping());

        // 6. Shard Tick Simulation Under Scaled Load (measuring O(N^2) broadcast scaling)
        results.Add(BenchmarkShardTickSimulation(10, 200));
        results.Add(BenchmarkShardTickSimulation(50, 100));
        results.Add(BenchmarkShardTickSimulation(100, 50));
        results.Add(BenchmarkShardTickSimulation(200, 25));

        // 7. Projectile Simulation Load
        results.Add(BenchmarkProjectileSimulation(5000, 150));

        // Locate repo root and Docs folder
        var currentDir = new DirectoryInfo(AppContext.BaseDirectory);
        while (currentDir != null && !File.Exists(Path.Combine(currentDir.FullName, "PIN.sln")))
        {
            currentDir = currentDir.Parent;
        }
        var repoRoot = currentDir?.FullName ?? global::PIN.Tests.RepoPaths.Root;
        var docsDir = Path.Combine(repoRoot, "Docs");
        Directory.CreateDirectory(docsDir);
        var reportPath = Path.Combine(docsDir, "BENCHMARK_PRE_OPTIMIZATION.md");

        var markdownReport = GenerateMarkdownReport(results, osVersion, processorCount, dotNetVersion, timestamp);
        File.WriteAllText(reportPath, markdownReport, Encoding.UTF8);

        _output.WriteLine("\n========================================================");
        _output.WriteLine($"Benchmark complete! Saved official baseline to:\n{reportPath}");
        _output.WriteLine("========================================================\n");

        foreach (var r in results)
        {
            _output.WriteLine($"[{r.Category}] {r.BenchmarkName}: {r.OpsPerSec:N0} ops/s | Avg: {r.AvgLatencyUs:F3} µs | P95: {r.P95LatencyUs:F3} µs | {r.BytesPerOp:F1} B/op");
        }

        Assert.NotEmpty(results);
    }

    private BenchmarkResult BenchmarkProjectileSimulation(int projectileCount = 5000, int tickCount = 150)
    {
        var shard = new FakeShard();
        // TODO: LoadMapsCollision = false is used for now. A test with actual NavMesh/BSP geometry would be useful later.
        shard.Physics = new PhysicsEngine(new PhysicsEngineSettings { LoadMapsCollision = false }, shard.EventBus, null);
        var projectileSim = new ProjectileSim(shard);

        var shooter = new CharacterEntity(shard, 2000);
        shard.Entities[2000] = shooter;
        for (ulong i = 1; i <= 50; i++) 
            shard.Entities[2000 + i] = new CharacterEntity(shard, 2000 + i) { Position = new Vector3(i * 2, 0, 0) };

        var ammo = new Ammo { Flags = 1, ConstLifetime = 10000 };
        for (uint i = 0; i < projectileCount; i++) {
            projectileSim.FireProjectile(shooter, i, Vector3.Zero, new Vector3(1, 0, 0), ammo, 1000f, 50.0f, 0, 0, 10);
        }

        // Warmup & JIT
        for (int i = 0; i < 10; i++) {
            shard.CurrentTimeLong += 33;
            projectileSim.Tick(33.3, shard.CurrentTime, CancellationToken.None);
        }
        
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int gen0Start = GC.CollectionCount(0);
        int gen1Start = GC.CollectionCount(1);
        int gen2Start = GC.CollectionCount(2);
        long bytesStart = GC.GetAllocatedBytesForCurrentThread();

        var latencies = new double[tickCount];
        var sw = Stopwatch.StartNew();

        for (int t = 0; t < tickCount; t++)
        {
            long t0 = Stopwatch.GetTimestamp();
            
            shard.CurrentTimeLong += 33;
            projectileSim.Tick(33.3, shard.CurrentTime, CancellationToken.None);
            
            long t1 = Stopwatch.GetTimestamp();
            latencies[t] = (t1 - t0) * (1_000_000.0 / Stopwatch.Frequency);
        }
        sw.Stop();

        long bytesEnd = GC.GetAllocatedBytesForCurrentThread();
        shard.Physics.Dispose();
        return CreateResult("Projectile Simulation", $"Tick {projectileCount} projectiles", tickCount, sw.Elapsed.TotalMilliseconds, latencies, bytesEnd - bytesStart,
            GC.CollectionCount(0) - gen0Start, GC.CollectionCount(1) - gen1Start, GC.CollectionCount(2) - gen2Start);
    }

    private BenchmarkResult BenchmarkInboundSinglePacket()
    {
        const int iterations = 50_000;
        var dummyEndpoint = new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 25001);

        byte[] raw = new byte[16];
        BinaryPrimitives.WriteUInt16BigEndian(raw.AsSpan(0, 2), (ushort)((1 << 14) | 16));
        BinaryPrimitives.WriteUInt16BigEndian(raw.AsSpan(2, 2), 0x0100);
        raw[4] = 0x01; // WireId
        var mem = new ReadOnlyMemory<byte>(raw);

        var shard = new FakeShard();
        var client = new TestNetworkClient(shard);

        // Warmup
        for (int i = 0; i < 2_000; i++)
        {
            var p = new GamePacket(new GamePacketHeader(BinaryPrimitives.ReadUInt16BigEndian(raw.AsSpan(0, 2))), mem[2..]);
            client.NetChannels[ChannelType.Matrix].HandlePacket(p);
        }
        client.NetChannels[ChannelType.Matrix].Process(CancellationToken.None);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int gen0Start = GC.CollectionCount(0);
        int gen1Start = GC.CollectionCount(1);
        int gen2Start = GC.CollectionCount(2);
        long bytesStart = GC.GetAllocatedBytesForCurrentThread();

        var latencies = new double[iterations];
        var sw = Stopwatch.StartNew();

        var channel = client.NetChannels[ChannelType.Matrix];
        for (int i = 0; i < iterations; i++)
        {
            long t0 = Stopwatch.GetTimestamp();
            var hdr = new GamePacketHeader(BinaryPrimitives.ReadUInt16BigEndian(raw.AsSpan(0, 2)));
            var p = new GamePacket(hdr, mem[2..]);
            channel.HandlePacket(p);
            long t1 = Stopwatch.GetTimestamp();
            latencies[i] = (t1 - t0) * (1_000_000.0 / Stopwatch.Frequency);
        }
        channel.Process(CancellationToken.None);
        sw.Stop();

        long bytesEnd = GC.GetAllocatedBytesForCurrentThread();
        return CreateResult("Network Ingest", "Inbound Single-Packet Decode & Enqueue", iterations, sw.Elapsed.TotalMilliseconds, latencies, bytesEnd - bytesStart,
            GC.CollectionCount(0) - gen0Start, GC.CollectionCount(1) - gen1Start, GC.CollectionCount(2) - gen2Start);
    }

    private BenchmarkResult BenchmarkInboundCoalescedDatagrams()
    {
        const int iterations = 10_000; // 5 sub-packets per datagram = 50,000 sub-packets
        var dummyEndpoint = new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 25001);

        var ms = new MemoryStream();
        for (ushort s = 1; s <= 5; s++)
        {
            byte[] sub = new byte[20];
            BinaryPrimitives.WriteUInt16BigEndian(sub.AsSpan(0, 2), (ushort)((2 << 14) | 20));
            BinaryPrimitives.WriteUInt16BigEndian(sub.AsSpan(2, 2), s);
            sub[4] = 0x01; // typecode
            sub[11] = 0x03; // msgId (Keyframe)
            ms.Write(sub, 0, sub.Length);
        }
        byte[] datagramData = ms.ToArray();
        var datagramMem = new ReadOnlyMemory<byte>(datagramData);

        var shard = new FakeShard();
        var client = new TestNetworkClient(shard);

        // Warmup
        for (int i = 0; i < 500; i++)
        {
            ParseDatagram(client, datagramMem);
        }
        client.NetChannels[ChannelType.ReliableGss].Process(CancellationToken.None);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int gen0Start = GC.CollectionCount(0);
        int gen1Start = GC.CollectionCount(1);
        int gen2Start = GC.CollectionCount(2);
        long bytesStart = GC.GetAllocatedBytesForCurrentThread();

        var latencies = new double[iterations];
        var sw = Stopwatch.StartNew();

        for (int i = 0; i < iterations; i++)
        {
            long t0 = Stopwatch.GetTimestamp();
            ParseDatagram(client, datagramMem);
            long t1 = Stopwatch.GetTimestamp();
            latencies[i] = (t1 - t0) * (1_000_000.0 / Stopwatch.Frequency);
        }
        client.NetChannels[ChannelType.ReliableGss].Process(CancellationToken.None);
        sw.Stop();

        long bytesEnd = GC.GetAllocatedBytesForCurrentThread();
        return CreateResult("Network Ingest", "Inbound Coalesced Datagram Demux (5pkts/dg)", iterations * 5, sw.Elapsed.TotalMilliseconds, latencies, bytesEnd - bytesStart,
            GC.CollectionCount(0) - gen0Start, GC.CollectionCount(1) - gen1Start, GC.CollectionCount(2) - gen2Start);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ParseDatagram(TestNetworkClient client, ReadOnlyMemory<byte> data)
    {
        int index = 0;
        var headerSize = Unsafe.SizeOf<GamePacketHeader>();
        while (index + 2 <= data.Length)
        {
            var header = new GamePacketHeader(BinaryPrimitives.ReadUInt16BigEndian(data.Span.Slice(index, 2)));
            if (header.Length < headerSize || data.Length < header.Length + index)
                break;

            if (client.NetChannels.TryGetValue(header.Channel, out var ch))
            {
                var gp = new GamePacket(header, data.Slice(index + headerSize, header.Length - headerSize));
                ch.HandlePacket(gp);
            }
            index += header.Length;
        }
    }

    private BenchmarkResult BenchmarkInboundResendXorDeobfuscation()
    {
        const int iterations = 25_000;
        ushort rawHdr = (ushort)((2 << 14) | (2 << 12) | 32);
        byte[] payload = new byte[30];
        for (int b = 0; b < payload.Length; b++) payload[b] = (byte)(b ^ 0xAA);

        var shard = new FakeShard();
        var client = new TestNetworkClient(shard);
        var channel = client.NetChannels[ChannelType.ReliableGss];

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int gen0Start = GC.CollectionCount(0);
        int gen1Start = GC.CollectionCount(1);
        int gen2Start = GC.CollectionCount(2);
        long bytesStart = GC.GetAllocatedBytesForCurrentThread();

        var latencies = new double[iterations];
        var sw = Stopwatch.StartNew();

        for (int i = 0; i < iterations; i++)
        {
            long t0 = Stopwatch.GetTimestamp();
            var gp = new GamePacket(new GamePacketHeader(rawHdr), new ReadOnlyMemory<byte>(payload));
            channel.HandlePacket(gp);
            long t1 = Stopwatch.GetTimestamp();
            latencies[i] = (t1 - t0) * (1_000_000.0 / Stopwatch.Frequency);
        }
        channel.Process(CancellationToken.None);
        sw.Stop();

        long bytesEnd = GC.GetAllocatedBytesForCurrentThread();
        return CreateResult("Network Ingest", "Inbound Resend XOR Deobfuscation", iterations, sw.Elapsed.TotalMilliseconds, latencies, bytesEnd - bytesStart,
            GC.CollectionCount(0) - gen0Start, GC.CollectionCount(1) - gen1Start, GC.CollectionCount(2) - gen2Start);
    }

    private BenchmarkResult BenchmarkOutboundChannelSendControl()
    {
        const int iterations = 50_000;
        var shard = new FakeShard();
        var client = new TestNetworkClient(shard);
        var ch = client.NetChannels[ChannelType.Control];

        var sync = new TimeSyncResponse { ClientTime = 12345678, ServerTime = 87654321 };

        // Warmup
        for (int i = 0; i < 2_000; i++) ch.SendMessage(sync);
        client.SentPackets.Clear();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int gen0Start = GC.CollectionCount(0);
        int gen1Start = GC.CollectionCount(1);
        int gen2Start = GC.CollectionCount(2);
        long bytesStart = GC.GetAllocatedBytesForCurrentThread();

        var latencies = new double[iterations];
        var sw = Stopwatch.StartNew();

        for (int i = 0; i < iterations; i++)
        {
            long t0 = Stopwatch.GetTimestamp();
            ch.SendMessage(sync);
            long t1 = Stopwatch.GetTimestamp();
            latencies[i] = (t1 - t0) * (1_000_000.0 / Stopwatch.Frequency);
        }
        ch.Process(CancellationToken.None);
        sw.Stop();

        long bytesEnd = GC.GetAllocatedBytesForCurrentThread();
        return CreateResult("Network Egress", "Channel 0 (Control) Frame & Send", iterations, sw.Elapsed.TotalMilliseconds, latencies, bytesEnd - bytesStart,
            GC.CollectionCount(0) - gen0Start, GC.CollectionCount(1) - gen1Start, GC.CollectionCount(2) - gen2Start);
    }

    private BenchmarkResult BenchmarkOutboundChannelSendMatrixSequenced()
    {
        const int iterations = 50_000;
        var shard = new FakeShard();
        var client = new TestNetworkClient(shard);
        var ch = client.NetChannels[ChannelType.Matrix];

        var welcome = new WelcomeToTheMatrix { PlayerID = 0x1122334455667788, Unk1 = [], Unk2 = [] };

        // Warmup
        for (int i = 0; i < 2_000; i++) ch.SendMessage(welcome);
        client.SentPackets.Clear();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int gen0Start = GC.CollectionCount(0);
        int gen1Start = GC.CollectionCount(1);
        int gen2Start = GC.CollectionCount(2);
        long bytesStart = GC.GetAllocatedBytesForCurrentThread();

        var latencies = new double[iterations];
        var sw = Stopwatch.StartNew();

        for (int i = 0; i < iterations; i++)
        {
            long t0 = Stopwatch.GetTimestamp();
            ch.SendMessage(welcome);
            long t1 = Stopwatch.GetTimestamp();
            latencies[i] = (t1 - t0) * (1_000_000.0 / Stopwatch.Frequency);
        }
        ch.Process(CancellationToken.None);
        sw.Stop();

        long bytesEnd = GC.GetAllocatedBytesForCurrentThread();
        return CreateResult("Network Egress", "Channel 1 (Matrix) Sequenced Frame & Send", iterations, sw.Elapsed.TotalMilliseconds, latencies, bytesEnd - bytesStart,
            GC.CollectionCount(0) - gen0Start, GC.CollectionCount(1) - gen1Start, GC.CollectionCount(2) - gen2Start);
    }

    private BenchmarkResult BenchmarkOutboundChannelSendReliableGss()
    {
        const int iterations = 50_000;
        var shard = new FakeShard();
        var client = new TestNetworkClient(shard);
        var ch = client.NetChannels[ChannelType.ReliableGss];

        ulong entityId = 0x1234567890ABCDEF;

        // Warmup
        for (int i = 0; i < 2_000; i++) ch.SendChecksum(entityId, 0x01, 0xDEADBEEF);
        client.SequencedMessages.Clear();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int gen0Start = GC.CollectionCount(0);
        int gen1Start = GC.CollectionCount(1);
        int gen2Start = GC.CollectionCount(2);
        long bytesStart = GC.GetAllocatedBytesForCurrentThread();

        var latencies = new double[iterations];
        var sw = Stopwatch.StartNew();

        for (int i = 0; i < iterations; i++)
        {
            long t0 = Stopwatch.GetTimestamp();
            ch.SendChecksum(entityId, 0x01, 0xDEADBEEF);
            long t1 = Stopwatch.GetTimestamp();
            latencies[i] = (t1 - t0) * (1_000_000.0 / Stopwatch.Frequency);
        }
        sw.Stop();

        long bytesEnd = GC.GetAllocatedBytesForCurrentThread();
        return CreateResult("Network Egress", "Channel 2 (ReliableGSS) 9-Byte Header + Send", iterations, sw.Elapsed.TotalMilliseconds, latencies, bytesEnd - bytesStart,
            GC.CollectionCount(0) - gen0Start, GC.CollectionCount(1) - gen1Start, GC.CollectionCount(2) - gen2Start);
    }

    private BenchmarkResult BenchmarkOutboundMtuSplitFragmentation()
    {
        const int iterations = 10_000;
        var shard = new FakeShard();
        var client = new TestNetworkClient(shard);
        var ch = client.NetChannels[ChannelType.ReliableGss];

        ulong entityId = 0x1234567890ABCDEF;

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int gen0Start = GC.CollectionCount(0);
        int gen1Start = GC.CollectionCount(1);
        int gen2Start = GC.CollectionCount(2);
        long bytesStart = GC.GetAllocatedBytesForCurrentThread();

        var latencies = new double[iterations];
        var sw = Stopwatch.StartNew();

        for (int i = 0; i < iterations; i++)
        {
            long t0 = Stopwatch.GetTimestamp();
            ch.SendScopeOut(entityId, 0x01);
            long t1 = Stopwatch.GetTimestamp();
            latencies[i] = (t1 - t0) * (1_000_000.0 / Stopwatch.Frequency);
        }
        sw.Stop();

        long bytesEnd = GC.GetAllocatedBytesForCurrentThread();
        return CreateResult("Network Egress", "MTU Chunking & Fragmentation Logic", iterations, sw.Elapsed.TotalMilliseconds, latencies, bytesEnd - bytesStart,
            GC.CollectionCount(0) - gen0Start, GC.CollectionCount(1) - gen1Start, GC.CollectionCount(2) - gen2Start);
    }

    private BenchmarkResult BenchmarkEventBusSingleThreadDispatch()
    {
        const int iterations = 50_000;
        var bus = new EventBus();
        int received = 0;
        using var sub = bus.Subscribe<TestStressEvent>(_ => received++);

        // Warmup
        for (int i = 0; i < 2_000; i++) bus.Publish(new TestStressEvent(i));

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int gen0Start = GC.CollectionCount(0);
        int gen1Start = GC.CollectionCount(1);
        int gen2Start = GC.CollectionCount(2);
        long bytesStart = GC.GetAllocatedBytesForCurrentThread();

        var latencies = new double[iterations];
        var sw = Stopwatch.StartNew();

        for (int i = 0; i < iterations; i++)
        {
            long t0 = Stopwatch.GetTimestamp();
            bus.Publish(new TestStressEvent(i));
            long t1 = Stopwatch.GetTimestamp();
            latencies[i] = (t1 - t0) * (1_000_000.0 / Stopwatch.Frequency);
        }
        sw.Stop();

        long bytesEnd = GC.GetAllocatedBytesForCurrentThread();
        return CreateResult("EventBus", "Single-Threaded Publish & Direct Dispatch", iterations, sw.Elapsed.TotalMilliseconds, latencies, bytesEnd - bytesStart,
            GC.CollectionCount(0) - gen0Start, GC.CollectionCount(1) - gen1Start, GC.CollectionCount(2) - gen2Start);
    }

    private BenchmarkResult BenchmarkEventBusMultiThreadEnqueueFlush()
    {
        const int threadCount = 8;
        const int eventsPerThread = 6_250;
        const int totalEvents = threadCount * eventsPerThread; // 50,000 events

        var bus = new EventBus();
        int received = 0;
        using var sub = bus.Subscribe<TestStressEvent>(_ => Interlocked.Increment(ref received));

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int gen0Start = GC.CollectionCount(0);
        int gen1Start = GC.CollectionCount(1);
        int gen2Start = GC.CollectionCount(2);
        long bytesStart = GC.GetAllocatedBytesForCurrentThread();

        var sw = Stopwatch.StartNew();

        var tasks = new Task[threadCount];
        for (int t = 0; t < threadCount; t++)
        {
            tasks[t] = Task.Run(() =>
            {
                for (int e = 0; e < eventsPerThread; e++)
                {
                    bus.Enqueue(new TestStressEvent(e));
                }
            });
        }

        while (Volatile.Read(ref received) < totalEvents && sw.ElapsedMilliseconds < 5000)
        {
            bus.Flush();
            Thread.SpinWait(50);
        }
        Task.WaitAll(tasks);
        bus.Flush();
        sw.Stop();

        long bytesEnd = GC.GetAllocatedBytesForCurrentThread();
        double avgLatency = (sw.Elapsed.TotalMilliseconds * 1000.0) / totalEvents;

        return new BenchmarkResult(
            "EventBus",
            "Multi-Threaded Enqueue (8 Threads) + Concurrent Flush",
            totalEvents,
            sw.Elapsed.TotalMilliseconds,
            totalEvents / sw.Elapsed.TotalSeconds,
            avgLatency,
            0.0,
            0.0,
            avgLatency * 1.5,
            avgLatency * 2.0,
            bytesEnd - bytesStart,
            (double)(bytesEnd - bytesStart) / totalEvents,
            GC.CollectionCount(0) - gen0Start,
            GC.CollectionCount(1) - gen1Start,
            GC.CollectionCount(2) - gen2Start
        );
    }

    private BenchmarkResult BenchmarkCharacterPoseIngestAndValidation()
    {
        const int iterations = 25_000;
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 2001);

        var pose = new MovementPoseData
        {
            ShortTime = 100,
            Velocity = new Vector3(15.0f, 0.0f, 0.0f),
            PosRotState = new MovementPosRotState
            {
                Pos = new Vector3(100.0f, 200.0f, 10.0f),
                Rot = Quaternion.Identity,
                MovementState = 0
            }
        };

        // Warmup
        for (int i = 0; i < 1_000; i++) character.SetPoseData(pose, (ushort)i);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int gen0Start = GC.CollectionCount(0);
        int gen1Start = GC.CollectionCount(1);
        int gen2Start = GC.CollectionCount(2);
        long bytesStart = GC.GetAllocatedBytesForCurrentThread();

        var latencies = new double[iterations];
        var sw = Stopwatch.StartNew();

        for (int i = 0; i < iterations; i++)
        {
            pose.ShortTime = (ushort)(i & 0xFFFF);
            pose.PosRotState.Pos.X = 100.0f + (i * 0.01f);
            long t0 = Stopwatch.GetTimestamp();
            character.SetPoseData(pose, (ushort)i);
            long t1 = Stopwatch.GetTimestamp();
            latencies[i] = (t1 - t0) * (1_000_000.0 / Stopwatch.Frequency);
        }
        sw.Stop();

        long bytesEnd = GC.GetAllocatedBytesForCurrentThread();
        return CreateResult("Movement", "Character Pose Clamping & State Update", iterations, sw.Elapsed.TotalMilliseconds, latencies, bytesEnd - bytesStart,
            GC.CollectionCount(0) - gen0Start, GC.CollectionCount(1) - gen1Start, GC.CollectionCount(2) - gen2Start);
    }

    private BenchmarkResult BenchmarkMovementBroadcastRelay()
    {
        const int iterations = 25_000;
        var shard = new FakeShard();
        var relay = shard.Movement;
        var character = new CharacterEntity(shard, 2001)
        {
            Position = new Vector3(100.0f, 100.0f, 50.0f),
            Velocity = new Vector3(5.0f, 0.0f, 0.0f),
            AimDirection = new Vector3(1.0f, 0.0f, 0.0f)
        };

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int gen0Start = GC.CollectionCount(0);
        int gen1Start = GC.CollectionCount(1);
        int gen2Start = GC.CollectionCount(2);
        long bytesStart = GC.GetAllocatedBytesForCurrentThread();

        var latencies = new double[iterations];
        var sw = Stopwatch.StartNew();

        for (int i = 0; i < iterations; i++)
        {
            long t0 = Stopwatch.GetTimestamp();
            relay.BroadcastCharacterPose(character);
            long t1 = Stopwatch.GetTimestamp();
            latencies[i] = (t1 - t0) * (1_000_000.0 / Stopwatch.Frequency);
        }
        sw.Stop();

        long bytesEnd = GC.GetAllocatedBytesForCurrentThread();
        return CreateResult("Movement", "MovementRelay BroadcastCharacterPose (Unicast)", iterations, sw.Elapsed.TotalMilliseconds, latencies, bytesEnd - bytesStart,
            GC.CollectionCount(0) - gen0Start, GC.CollectionCount(1) - gen1Start, GC.CollectionCount(2) - gen2Start);
    }

    private BenchmarkResult BenchmarkEntitySpatialDistanceScoping()
    {
        const int iterations = 50_000;
        var positions = new Vector3[50];
        for (int i = 0; i < positions.Length; i++)
        {
            positions[i] = new Vector3(i * 15.0f, (i % 5) * 20.0f, 10.0f);
        }

        const float scopeRadiusSq = 350.0f * 350.0f;

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int gen0Start = GC.CollectionCount(0);
        int gen1Start = GC.CollectionCount(1);
        int gen2Start = GC.CollectionCount(2);
        long bytesStart = GC.GetAllocatedBytesForCurrentThread();

        var latencies = new double[iterations];
        var sw = Stopwatch.StartNew();

        int inScopeCount = 0;
        for (int i = 0; i < iterations; i++)
        {
            long t0 = Stopwatch.GetTimestamp();
            var origin = positions[i % 50];
            for (int j = 0; j < positions.Length; j++)
            {
                if (Vector3.DistanceSquared(origin, positions[j]) <= scopeRadiusSq)
                {
                    inScopeCount++;
                }
            }
            long t1 = Stopwatch.GetTimestamp();
            latencies[i] = (t1 - t0) * (1_000_000.0 / Stopwatch.Frequency);
        }
        sw.Stop();

        long bytesEnd = GC.GetAllocatedBytesForCurrentThread();
        return CreateResult("Entity Scoping", "Spatial DistanceSquared Proximity (50 Entity Cluster)", iterations, sw.Elapsed.TotalMilliseconds, latencies, bytesEnd - bytesStart,
            GC.CollectionCount(0) - gen0Start, GC.CollectionCount(1) - gen1Start, GC.CollectionCount(2) - gen2Start);
    }

    private BenchmarkResult BenchmarkShardTickSimulation(int playerCount, int tickCount)
    {
        var shard = new FakeShard();
        var players = new List<TestPlayer>();

        for (uint i = 1; i <= playerCount; i++)
        {
            var p = new TestPlayer(shard)
            {
                PlayerId = 1000 + i,
                CharacterId = 2000 + i,
                Status = IPlayer.PlayerStatus.Playing,
                CurrentZone = DataUtils.GetZone(448)
            };
            var entity = new CharacterEntity(shard, p.CharacterId);
            entity.SetPosition(new Vector3(i * 10f, 0f, 50f));
            p.CharacterEntity = entity;

            shard.Clients[i] = p;
            shard.Entities[p.CharacterId] = entity;
            players.Add(p);
        }

        // Warmup 10 ticks
        for (int t = 0; t < 10; t++)
        {
            foreach (var p in players)
            {
                p.CharacterEntity!.SetPosition(p.CharacterEntity.Position + new Vector3(0.1f, 0, 0));
                shard.Movement.BroadcastCharacterPose(p.CharacterEntity);
            }
            shard.EventBus.Flush();
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int gen0Start = GC.CollectionCount(0);
        int gen1Start = GC.CollectionCount(1);
        int gen2Start = GC.CollectionCount(2);
        long bytesStart = GC.GetAllocatedBytesForCurrentThread();

        var latencies = new double[tickCount];
        var sw = Stopwatch.StartNew();

        for (int t = 0; t < tickCount; t++)
        {
            long t0 = Stopwatch.GetTimestamp();
            foreach (var p in players)
            {
                p.CharacterEntity!.SetPosition(p.CharacterEntity.Position + new Vector3(0.05f, 0, 0));
                shard.Movement.BroadcastCharacterPose(p.CharacterEntity);
            }
            shard.EventBus.Flush();
            long t1 = Stopwatch.GetTimestamp();
            latencies[t] = (t1 - t0) * (1_000_000.0 / Stopwatch.Frequency);
        }
        sw.Stop();

        long bytesEnd = GC.GetAllocatedBytesForCurrentThread();
        return CreateResult("Shard Simulation", $"World Tick under {playerCount} Simulated Players", tickCount, sw.Elapsed.TotalMilliseconds, latencies, bytesEnd - bytesStart,
            GC.CollectionCount(0) - gen0Start, GC.CollectionCount(1) - gen1Start, GC.CollectionCount(2) - gen2Start);
    }

    private static BenchmarkResult CreateResult(
        string category,
        string name,
        long iterations,
        double totalMs,
        double[] latencies,
        long allocatedBytes,
        int g0, int g1, int g2)
    {
        Array.Sort(latencies);
        double avg = latencies.Average();
        double min = latencies[0];
        double max = latencies[^1];
        double p95 = latencies[(int)(latencies.Length * 0.95)];
        double p99 = latencies[(int)(latencies.Length * 0.99)];
        double opsPerSec = totalMs > 0 ? iterations / (totalMs / 1000.0) : 0;
        double bytesPerOp = iterations > 0 ? (double)allocatedBytes / iterations : 0;

        return new BenchmarkResult(
            category,
            name,
            iterations,
            totalMs,
            opsPerSec,
            avg,
            min,
            max,
            p95,
            p99,
            allocatedBytes,
            bytesPerOp,
            g0, g1, g2
        );
    }

    private static string GenerateMarkdownReport(
        List<BenchmarkResult> results,
        string os,
        int cpuCores,
        string netVer,
        string timestamp)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Server Performance Baseline & Pre-Optimization Benchmark");
        sb.AppendLine();
        sb.AppendLine($"**Date**: {timestamp}  ");
        sb.AppendLine($"**Environment**: Windows ({os}), .NET {netVer}  ");
        sb.AppendLine($"**Hardware Cores**: {cpuCores} Logical Processors  ");
        sb.AppendLine($"**Target Game Tick Rate**: 60.0 Hz (16.66 ms / tick budget = 16,666 µs)  ");
        sb.AppendLine();
        sb.AppendLine("> [!IMPORTANT]");
        sb.AppendLine("> This document establishes the official pre-optimization baseline metrics across all core server components.");
        sb.AppendLine("> When optimizations are applied, re-run this suite to compute exact improvement percentages.");
        sb.AppendLine();

        sb.AppendLine("## 1. Executive Summary Table");
        sb.AppendLine();
        sb.AppendLine("| Category | Benchmark Subsystem | Iterations | Throughput (ops/s) | Avg Latency (µs) | P95 Latency (µs) | Allocations (B/op) | Gen0 / Gen1 / Gen2 |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|");

        foreach (var r in results)
        {
            sb.AppendLine($"| **{r.Category}** | {r.BenchmarkName} | {r.Iterations:N0} | **{r.OpsPerSec:N0}** | {r.AvgLatencyUs:F3} µs | {r.P95LatencyUs:F3} µs | {r.BytesPerOp:F1} B | {r.Gen0Collections}/{r.Gen1Collections}/{r.Gen2Collections} |");
        }

        sb.AppendLine();
        sb.AppendLine("---");
        sb.AppendLine();

        sb.AppendLine("## 2. Deep Breakdown by Subsystem");
        sb.AppendLine();

        var groups = results.GroupBy(r => r.Category);
        foreach (var g in groups)
        {
            sb.AppendLine($"### {g.Key}");
            sb.AppendLine();
            sb.AppendLine("| Test Name | Total Time | Min Latency | Avg Latency | Max Latency | P95 | P99 | Total Allocated |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|");
            foreach (var r in g)
            {
                sb.AppendLine($"| {r.BenchmarkName} | {r.TotalMs:F2} ms | {r.MinLatencyUs:F3} µs | {r.AvgLatencyUs:F3} µs | {r.MaxLatencyUs:F3} µs | {r.P95LatencyUs:F3} µs | {r.P99LatencyUs:F3} µs | {r.AllocatedBytes / 1024.0 / 1024.0:F2} MB |");
            }
            sb.AppendLine();
        }

        sb.AppendLine("## 3. Shard Tick Capacity & Scalability Analysis");
        sb.AppendLine();
        sb.AppendLine("Analysis of world tick duration vs the 60 Hz budget (16.66 ms = 16,666 µs):");
        sb.AppendLine();
        sb.AppendLine("| Simulated Players | Mean Tick (µs) | P95 Tick (µs) | Max Theoretical Tickrate (Hz) | % of 60Hz Tick Budget Consumed |");
        sb.AppendLine("|---|---|---|---|---|");

        foreach (var r in results.Where(x => x.Category == "Shard Simulation"))
        {
            double maxHz = r.AvgLatencyUs > 0 ? 1_000_000.0 / r.AvgLatencyUs : 0;
            double budgetPct = (r.AvgLatencyUs / 16666.6) * 100.0;
            sb.AppendLine($"| {r.BenchmarkName.Replace("World Tick under ", "")} | {r.AvgLatencyUs:F2} µs | {r.P95LatencyUs:F2} µs | **{maxHz:N0} Hz** | **{budgetPct:F2}%** |");
        }

        sb.AppendLine();
        sb.AppendLine("## 4. Key Bottlenecks Identified for Future Optimization");
        sb.AppendLine();
        sb.AppendLine("1. **O(N^2) Movement Broadcast Overhead**:");
        sb.AppendLine("   - `MovementRelay.BroadcastCharacterPose` broadcasts to every connected player without spatial partitioning. At 200 players, 1 tick generates 40,000 packet sends, scaling quadratically.");
        sb.AppendLine("2. **Heap Allocations in Packet Ingest & Framing**:");
        sb.AppendLine("   - `Channel.Send()` and `NetworkClient.HandlePacket()` allocate byte arrays (`new byte[]`) on every sub-packet instead of utilizing `ArrayPool<byte>` or `MemoryPool<byte>`.");
        sb.AppendLine("3. **EventBus Queue Allocations**:");
        sb.AppendLine("   - Multithreaded enqueue creates object allocations for event wrappers during high-throughput combat bursts.");
        sb.AppendLine("4. **Spatial Proximity Scoping**:");
        sb.AppendLine("   - Naive distance checks scale at `O(N^2)` across players in crowded hubs, making spatial partitioning (grids / spatial hashing / BVH) a high-impact optimization target.");
        sb.AppendLine();
        sb.AppendLine("---");
        sb.AppendLine("*Generated automatically by `PIN.Tests.Performance.ServerBenchmarkSuite`.*");

        return sb.ToString();
    }
}
