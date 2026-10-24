using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using BepuUtilities.Memory;
using Shared.Collision.ZoneLoading;

namespace GameServer.Physics;

/// <summary>
/// Round 26 (ACT-104): server collision outside the hubs. With LoadMapsCollision off, only the hubs' chunks were in the
/// simulation, so hitscan/raycasts/grounding elsewhere hit nothing. The chunks around the players are now streamed in:
/// decoded from the chunk cache on a background thread (private pool, no simulation access), then inserted a slice at
/// a time on the shard thread so a 70 000-static chunk never stalls a tick.
/// </summary>
public partial class PhysicsEngine
{
    /// <summary>Chunks whose nearest edge is within this distance of a player get loaded.</summary>
    public const float StreamRadius = 300f;

    /// <summary>Statics inserted per shard tick (a cache insert costs ~2-5 µs per static).</summary>
    public const int StreamSliceStatics = 4000;

    private const ulong StreamScanIntervalMs = 500;

    private readonly BufferPool _streamPool = new();
    private Task<ZoneLoader.DecodedChunk?>? _streamDecode;
    private ZoneLoader.DecodedChunk? _streamPending;
    private ulong _streamNextScan;

    /// <summary>Chunks fully streamed in since start (diagnostics/tests).</summary>
    public int StreamedChunks { get; private set; }

    /// <summary>
    /// Called on the shard thread every tick. Inserts a slice of the decoded chunk, or starts decoding the next chunk
    /// closest to a player. Never throws: collision streaming is best-effort and must not break the tick.
    /// </summary>
    public void StreamCollision(uint zoneId, IReadOnlyList<Vector3> playerPositions, ulong currentTime)
    {
        if (_disposed || _settings.LoadMapsCollision)
        {
            return;
        }

        try
        {
            if (_streamPending == null && _streamDecode is { IsCompleted: true } done)
            {
                _streamPending = done.IsCompletedSuccessfully ? done.Result : null;
                _streamDecode = null;
            }

            if (_streamPending != null)
            {
                if (_streamPending.ZoneId != zoneId)
                {
                    _streamPending = null; // zone switched: drop it, it will be decoded again if we come back
                    return;
                }

                bool complete;
                lock (SimulationGate)
                {
                    complete = _zoneLoader.InsertSlice(_streamPending, StreamSliceStatics);
                }

                if (complete)
                {
                    _streamPending = null;
                    StreamedChunks++;
                    _streamNextScan = 0; // look for the next one right away
                }

                return;
            }

            if (_streamDecode != null || playerPositions.Count == 0 || currentTime < _streamNextScan)
            {
                return;
            }

            _streamNextScan = currentTime + StreamScanIntervalMs;
            if (_zoneLoader.NextChunkToStream(zoneId, playerPositions, StreamRadius) is not { } next)
            {
                return;
            }

            // One decode at a time: the private pool is only ever used by this single background task.
            _streamDecode = Task.Run(() => _zoneLoader.DecodeForStreaming(zoneId, next, _streamPool));
        }
        catch (Exception ex)
        {
            _streamPending = null;
            Serilog.Log.Warning(ex, "Collision streaming failed for zone {ZoneId}", zoneId);
        }
    }

    private void DisposeStreaming()
    {
        try
        {
            _streamDecode?.Wait(5000);
        }
        catch
        {
            // decode failures are irrelevant at shutdown
        }

        _streamPool.Clear();
    }
}
