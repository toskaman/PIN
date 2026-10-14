using System.Numerics;
using GameServer.Systems.ProjectileSim.LagCompensation;
using Xunit;

namespace PIN.Tests.LagCompensation;

public class PositionHistoryBufferTests
{
    [Fact]
    public void TryGetPositionAt_EmptyBuffer_ReturnsFalse()
    {
        var buffer = new PositionHistoryBuffer(capacity: 10);

        var found = buffer.TryGetPositionAt(100, out var position);

        Assert.False(found);
    }

    [Fact]
    public void TryGetPositionAt_SingleSample_AlwaysReturnsThatSample()
    {
        var buffer = new PositionHistoryBuffer(capacity: 10);
        buffer.Record(100, new Vector3(1, 2, 3));

        Assert.True(buffer.TryGetPositionAt(0, out var before));
        Assert.True(buffer.TryGetPositionAt(100, out var exact));
        Assert.True(buffer.TryGetPositionAt(500, out var after));

        Assert.Equal(new Vector3(1, 2, 3), before);
        Assert.Equal(new Vector3(1, 2, 3), exact);
        Assert.Equal(new Vector3(1, 2, 3), after);
    }

    [Fact]
    public void TryGetPositionAt_BetweenTwoSamples_Interpolates()
    {
        var buffer = new PositionHistoryBuffer(capacity: 10);
        buffer.Record(0, new Vector3(0, 0, 0));
        buffer.Record(100, new Vector3(100, 0, 0));

        var found = buffer.TryGetPositionAt(50, out var position);

        Assert.True(found);
        Assert.Equal(50f, position.X, 0.001f);
    }

    [Fact]
    public void TryGetPositionAt_ExactSampleTimestamp_ReturnsExactSample()
    {
        var buffer = new PositionHistoryBuffer(capacity: 10);
        buffer.Record(0, new Vector3(0, 0, 0));
        buffer.Record(50, new Vector3(10, 20, 30));
        buffer.Record(100, new Vector3(100, 0, 0));

        var found = buffer.TryGetPositionAt(50, out var position);

        Assert.True(found);
        Assert.Equal(new Vector3(10, 20, 30), position);
    }

    [Fact]
    public void TryGetPositionAt_OlderThanOldestSample_ClampsToOldest()
    {
        var buffer = new PositionHistoryBuffer(capacity: 10);
        buffer.Record(1000, new Vector3(5, 5, 5));
        buffer.Record(1100, new Vector3(6, 6, 6));

        var found = buffer.TryGetPositionAt(0, out var position);

        Assert.True(found);
        Assert.Equal(new Vector3(5, 5, 5), position);
    }

    [Fact]
    public void TryGetPositionAt_NewerThanNewestSample_ClampsToNewest()
    {
        var buffer = new PositionHistoryBuffer(capacity: 10);
        buffer.Record(1000, new Vector3(5, 5, 5));
        buffer.Record(1100, new Vector3(6, 6, 6));

        var found = buffer.TryGetPositionAt(9999, out var position);

        Assert.True(found);
        Assert.Equal(new Vector3(6, 6, 6), position);
    }

    [Fact]
    public void Record_BeyondCapacity_OverwritesOldestAndStaysConsistent()
    {
        var buffer = new PositionHistoryBuffer(capacity: 3);
        buffer.Record(0, new Vector3(0, 0, 0));
        buffer.Record(100, new Vector3(1, 0, 0));
        buffer.Record(200, new Vector3(2, 0, 0));
        // Overwrites the sample at t=0.
        buffer.Record(300, new Vector3(3, 0, 0));

        Assert.Equal(3, buffer.Count);

        // The oldest surviving sample is now t=100; querying before that clamps to it.
        Assert.True(buffer.TryGetPositionAt(0, out var clamped));
        Assert.Equal(new Vector3(1, 0, 0), clamped);

        // Interpolating between the two newest surviving samples still works.
        Assert.True(buffer.TryGetPositionAt(250, out var mid));
        Assert.Equal(2.5f, mid.X, 0.001f);

        // Newest sample is reachable.
        Assert.True(buffer.TryGetPositionAt(1000, out var newest));
        Assert.Equal(new Vector3(3, 0, 0), newest);
    }

    [Fact]
    public void Record_ManyWraparounds_KeepsOnlyLatestCapacitySamplesInOrder()
    {
        var buffer = new PositionHistoryBuffer(capacity: 5);
        for (uint i = 0; i < 50; i++)
        {
            buffer.Record(i * 10, new Vector3(i, 0, 0));
        }

        Assert.Equal(5, buffer.Count);

        // Only samples for i=45..49 (t=450..490) should remain.
        Assert.True(buffer.TryGetPositionAt(0, out var oldest));
        Assert.Equal(45f, oldest.X, 0.001f);

        Assert.True(buffer.TryGetPositionAt(10000, out var newest));
        Assert.Equal(49f, newest.X, 0.001f);

        Assert.True(buffer.TryGetPositionAt(465, out var mid));
        Assert.Equal(46.5f, mid.X, 0.01f);
    }

    [Fact]
    public void Constructor_NonPositiveCapacity_ClampsToOne()
    {
        var buffer = new PositionHistoryBuffer(capacity: 0);
        buffer.Record(0, new Vector3(1, 1, 1));
        buffer.Record(100, new Vector3(2, 2, 2));

        Assert.Equal(1, buffer.Count);
        Assert.True(buffer.TryGetPositionAt(0, out var position));
        Assert.Equal(new Vector3(2, 2, 2), position);
    }
}
