using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using GameServer;
using PIN.Tests.TestHelpers;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Xunit;

namespace PIN.Tests.Network;

public class ChannelConcurrentSendTests
{
    [Theory]
    [InlineData(ChannelType.UnreliableGss)]
    [InlineData(ChannelType.ReliableGss)]
    public void ConcurrentFastAndRawSends_KeepUniqueInOrderWireSequences(ChannelType type)
    {
        var client = new TestNetworkClient(new FakeShard());
        var channel = client.NetChannels[type];
        const int count = 12000;
        Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = 16 }, i =>
        {
            var payload = new byte[8];
            BinaryPrimitives.WriteInt32LittleEndian(payload, i);
            if ((i & 1) == 0)
            {
                channel.SendGssPreSerialized((ulong)i << 8, 110, 12, payload);
            }
            else
            {
                channel.Send(payload);
            }
        });

        var frames = client.SequencedMessages.ToArray();
        Assert.Equal(count, frames.Length);
        var sequences = frames.Select(Sequence).ToArray();
        Assert.Equal(count, sequences.Distinct().Count());
        Assert.Equal(Enumerable.Range(1, count).Select(i => (ushort)i), sequences);
        if (type == ChannelType.ReliableGss)
        {
            AssertPendingMatchesWire(channel, frames);
        }
    }

    [Fact]
    public void OverlappingSends_QueueInTheSameOrderAsSequenceAllocation()
    {
        using var sink = new PauseFirstFrameSink();
        using var logger = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(sink).CreateLogger();
        var client = new TestNetworkClient(new FakeShard(), logger);
        var channel = client.NetChannels[ChannelType.UnreliableGss];
        var first = Task.Factory.StartNew(() => channel.SendGssPreSerialized(0x100, 110, 12, new byte[1]),
                                         CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        Assert.True(sink.FirstFrameReached.Wait(TimeSpan.FromSeconds(5)));
        var second = Task.Factory.StartNew(() => channel.SendGssPreSerialized(0x200, 110, 12, new byte[1]),
                                          CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        try
        {
            // Before the fix the second producer queues sequence2 while sequence1 is paused.
            // With per-channel synchronization it waits until the first producer completes.
            second.Wait(TimeSpan.FromMilliseconds(250));
        }
        finally
        {
            sink.ReleaseFirstFrame.Set();
        }

        Assert.True(Task.WaitAll([first, second], TimeSpan.FromSeconds(5)));
        Assert.Equal(new ushort[] { 1, 2 }, client.SequencedMessages.Select(Sequence).ToArray());
    }

    [Fact]
    public void ReliableFragmentsAndSmallMessages_PreserveSplitBoundariesAndTrackerAcrossWrap()
    {
        var client = new TestNetworkClient(new FakeShard());
        var channel = client.NetChannels[ChannelType.ReliableGss];
        typeof(Channel).GetProperty("CurrentSequenceNumber", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(channel, (ushort)65534);
        channel.Send(new byte[3000]);
        channel.SendGssPreSerialized(0x100, 110, 12, new byte[1]);
        var frames = client.SequencedMessages.ToArray();
        Assert.Equal(new ushort[] { 65534, 65535, 0, 1 }, frames.Select(Sequence).ToArray());
        Assert.Equal(new[] { true, true, false, false }, frames.Select(f => (BinaryPrimitives.ReadUInt16BigEndian(f.Span) & 0x0800) != 0).ToArray());
        AssertPendingMatchesWire(channel, frames);
        channel.HandleAck(0);
        var pending = Pending(channel);
        Assert.Single(pending);
        Assert.True(pending.ContainsKey(1));
    }

    [Fact]
    public void OversizedUnreliableGss_UsesReliableFragmentsWithoutAdvancingUnreliableSequence()
    {
        var client = new TestNetworkClient(new FakeShard());
        var unreliable = client.NetChannels[ChannelType.UnreliableGss];
        var reliable = client.NetChannels[ChannelType.ReliableGss];
        var send = Task.Run(() => unreliable.SendGssPreSerialized(0x100, 110, 12, new byte[3000]));
        Assert.True(send.Wait(TimeSpan.FromSeconds(5)));
        Assert.True(send.Result);
        var fragments = client.SequencedMessages.ToArray();
        Assert.Equal(3, fragments.Length);
        Assert.All(fragments, frame => Assert.Equal((ushort)ChannelType.ReliableGss, (ushort)(BinaryPrimitives.ReadUInt16BigEndian(frame.Span) >> 14)));
        Assert.Equal(new ushort[] { 1, 2, 3 }, fragments.Select(Sequence).ToArray());
        AssertPendingMatchesWire(reliable, fragments);
        unreliable.SendGssPreSerialized(0x200, 110, 12, new byte[1]);
        Assert.Equal((ushort)1, Sequence(client.SequencedMessages.Last()));
    }

    [Fact]
    public void ConcurrentSplitMessages_KeepEachReliableMessageContiguous()
    {
        var client = new TestNetworkClient(new FakeShard());
        var channel = client.NetChannels[ChannelType.ReliableGss];
        const int count = 64;
        Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
            channel.Send(Enumerable.Repeat((byte)i, 3000).ToArray()));
        var frames = client.SequencedMessages.ToArray();
        Assert.Equal(count * 3, frames.Length);
        Assert.Equal(Enumerable.Range(1, frames.Length).Select(i => (ushort)i), frames.Select(Sequence));
        for (var i = 0; i < frames.Length; i += 3)
        {
            var group = frames.Skip(i).Take(3).ToArray();
            Assert.Equal(new[] { true, true, false }, group.Select(f => (BinaryPrimitives.ReadUInt16BigEndian(f.Span) & 0x0800) != 0));
            var marker = group[0].Span[4];
            Assert.All(group, frame => Assert.All(frame.Span[4..].ToArray(), value => Assert.Equal(marker, value)));
        }

        AssertPendingMatchesWire(channel, frames);
    }

    private static ushort Sequence(Memory<byte> frame) => BinaryPrimitives.ReadUInt16BigEndian(frame.Span.Slice(2, 2));

    private static ConcurrentDictionary<ushort, PendingReliablePacket> Pending(Channel channel)
        => (ConcurrentDictionary<ushort, PendingReliablePacket>)typeof(Channel).GetField("_unackedPackets", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(channel)!;

    private static void AssertPendingMatchesWire(Channel channel, Memory<byte>[] frames)
    {
        var pending = Pending(channel);
        Assert.Equal(frames.Length, pending.Count);
        foreach (var frame in frames)
        {
            Assert.True(pending.TryGetValue(Sequence(frame), out var tracked));
            Assert.Equal(Sequence(frame), tracked!.SequenceNumber);
            Assert.Equal(frame.ToArray(), tracked.Data.ToArray());
        }
    }

    private sealed class PauseFirstFrameSink : ILogEventSink, IDisposable
    {
        private int _seen;
        public ManualResetEventSlim FirstFrameReached { get; } = new();
        public ManualResetEventSlim ReleaseFirstFrame { get; } = new();

        public void Emit(LogEvent logEvent)
        {
            if (logEvent.MessageTemplate.Text.StartsWith("<-- {Channel}: Typecode", StringComparison.Ordinal) && Interlocked.Increment(ref _seen) == 1)
            {
                FirstFrameReached.Set();
                if (!ReleaseFirstFrame.Wait(TimeSpan.FromSeconds(5)))
                {
                    throw new TimeoutException("Test did not release the first sender");
                }
            }
        }

        public void Dispose()
        {
            ReleaseFirstFrame.Set();
            FirstFrameReached.Dispose();
            ReleaseFirstFrame.Dispose();
        }
    }
}
