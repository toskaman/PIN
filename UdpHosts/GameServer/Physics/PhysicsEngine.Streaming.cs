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

    /// <summary>Streamed chunks farther than this from every player (or in another zone) are unloaded.</summary>
    public const float UnloadRadius = 600f;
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
                    _streamPending.Pool.Clear(); // zone switched: drop it, it will be decoded again if we come back
                    _streamPending = null;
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

            // memory: drop one far streamed chunk per scan (never the hubs' chunks, which are not streamed)
            if (_zoneLoader.FarStreamedChunk(zoneId, playerPositions, UnloadRadius) is { } far)
            {
                lock (SimulationGate)
                {
                    _zoneLoader.UnloadStreamedChunk(far);
                }
            }

            if (_zoneLoader.NextChunkToStream(zoneId, playerPositions, StreamRadius) is not { } next)
            {
                return;
            }

            // One decode at a time; each decoded chunk owns its own pool.
            _streamDecode = Task.Run(() =>
            {
                // Background work must never compete with the shard tick or a client running on the same machine.
                var thread = System.Threading.Thread.CurrentThread;
                var priority = thread.Priority;
                thread.Priority = System.Threading.ThreadPriority.Lowest;
                try
                {
                    BuildMissingCache(next);
                    return _zoneLoader.DecodeForStreaming(zoneId, next);
                }
                finally
                {
                    thread.Priority = priority;
                }
            });
        }
        catch (Exception ex)
        {
            _streamPending = null;
            Serilog.Log.Warning(ex, "Collision streaming failed for zone {ZoneId}", zoneId);
        }
    }

    /// <summary>
    /// Only the hubs' chunks were ever cached. A chunk without a cache is converted once from its .gtchunk (Havok
    /// collision layers) inside a throwaway simulation on this background thread, which writes the cache file; the
    /// live simulation is never touched.
    /// </summary>
    private void BuildMissingCache(ZoneChunkRef chunk)
    {
        var chunkPath = _zoneLoader.ChunkFilePath(chunk.Name);
        if (System.IO.File.Exists(_zoneLoader.CacheFilePath(chunk.Name)) || !System.IO.File.Exists(chunkPath))
        {
            return;
        }

        var pool = new BufferPool();
        BepuPhysics.Simulation scratch = null;
        try
        {
            scratch = BepuPhysics.Simulation.Create(pool, new NarrowPhaseCallbacks(), new PoseIntegratorCallbacks(Vector3.Zero), new BepuPhysics.SolveDescription(1, 1));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var statics = ChunkProcessor.ProcessChunk(chunkPath, _zoneLoader.CachePath, scratch, pool, null);
            Serilog.Log.Information("Collision streaming: built cache for chunk {ChunkName} ({Count} statics) in {Ms} ms", chunk.Name, statics.Length, watch.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Collision streaming: could not build the cache of chunk {ChunkName}", chunk.Name);
        }
        finally
        {
            scratch?.Dispose();
            pool.Clear();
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

        _streamPending?.Pool.Clear();
        _zoneLoader.ReleaseStreamedChunks();
    }
}
