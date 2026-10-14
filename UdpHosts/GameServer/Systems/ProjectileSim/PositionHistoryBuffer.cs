using System.Numerics;

namespace GameServer.Systems.ProjectileSim.LagCompensation;

/// <summary>
///    Fixed-capacity circular buffer of (timestamp, position) samples for a single entity,
///    used for lag compensation: given a point in the past, it reconstructs where the
///    entity was at that time by interpolating between the two bracketing samples.
///
///    Not thread-safe; callers must synchronize externally (mirrors every other
///    per-tick-owned collection in <see cref="ProjectileSim"/>).
/// </summary>
public sealed class PositionHistoryBuffer
{
    private readonly (uint TimestampMs, Vector3 Position)[] _samples;
    private int _count;
    private int _next;

    public PositionHistoryBuffer(int capacity = 40)
    {
        if (capacity <= 0)
        {
            capacity = 1;
        }

        _samples = new (uint, Vector3)[capacity];
    }

    public int Count => _count;

    /// <summary>
    ///    Records a new sample. Samples must be recorded in non-decreasing timestamp order
    ///    (the normal case: once per tick, with the shard's current tick time) for
    ///    <see cref="TryGetPositionAt"/> to interpolate correctly.
    /// </summary>
    public void Record(uint timestampMs, Vector3 position)
    {
        _samples[_next] = (timestampMs, position);
        _next = (_next + 1) % _samples.Length;
        if (_count < _samples.Length)
        {
            _count++;
        }
    }

    /// <summary>
    ///    Reconstructs the entity's position at <paramref name="timestampMs"/>.
    ///    - If the buffer is empty, returns false.
    ///    - If the requested time is older than every stored sample (fell out of the
    ///      buffer's window, or the entity is new), clamps to the oldest sample.
    ///    - If it's newer than every stored sample, clamps to the newest.
    ///    - Otherwise linearly interpolates between the two samples that bracket it.
    /// </summary>
    public bool TryGetPositionAt(uint timestampMs, out Vector3 position)
    {
        if (_count == 0)
        {
            position = default;
            return false;
        }

        // Samples are stored oldest-to-newest starting at the tail of the ring.
        var oldestIndex = _count < _samples.Length ? 0 : _next;

        var (oldestTime, oldestPos) = _samples[oldestIndex];
        var newestIndex = (oldestIndex + _count - 1) % _samples.Length;
        var (newestTime, newestPos) = _samples[newestIndex];

        if (timestampMs <= oldestTime)
        {
            position = oldestPos;
            return true;
        }

        if (timestampMs >= newestTime)
        {
            position = newestPos;
            return true;
        }

        // Walk from the newest sample backward until we find the pair bracketing the
        // requested time. Buffers are small (tens of samples), so a linear scan is fine.
        var laterIndex = newestIndex;
        var (laterTime, laterPos) = (newestTime, newestPos);

        for (var i = 1; i < _count; i++)
        {
            var earlierIndex = (newestIndex - i + _samples.Length * 2) % _samples.Length;
            var (earlierTime, earlierPos) = _samples[earlierIndex];

            if (earlierTime <= timestampMs && timestampMs <= laterTime)
            {
                if (laterTime == earlierTime)
                {
                    position = earlierPos;
                    return true;
                }

                var t = (timestampMs - earlierTime) / (float)(laterTime - earlierTime);
                position = Vector3.Lerp(earlierPos, laterPos, t);
                return true;
            }

            laterIndex = earlierIndex;
            (laterTime, laterPos) = (earlierTime, earlierPos);
        }

        // Should be unreachable given the clamping above, but keep a safe fallback.
        position = newestPos;
        return true;
    }
}
