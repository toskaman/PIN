#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace GameServer.Data;

public static partial class LocalCharacterPersistence
{
    private static readonly object MissionQueueLock = new();
    private static readonly Dictionary<(string Path, ulong Guid), MissionWriteQueue> MissionQueues = new();

    static LocalCharacterPersistence()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { FlushAllMissionWritesAsync().Wait(TimeSpan.FromSeconds(5)); }
            catch (Exception ex) { Logger.Error(ex, "Mission checkpoint process-exit flush failed"); }
        };
    }

    private sealed record MissionSnapshot(string Path, ulong Guid, uint ActiveMissionId,
        List<MissionCheckpointRecord> States, List<uint> CompletedMissions);

    private sealed class MissionWriteQueue
    {
        public MissionSnapshot? Pending;
        public bool Running;
        public Task<bool> Worker = Task.FromResult(true);
    }

    /// <summary>
    /// Captures detached values on the caller thread; one worker and one latest pending snapshot per
    /// character keep disk I/O off the simulation tick and bound work during bursts of kill progress.
    /// Every snapshot includes completed IDs, so coalescing cannot drop a completion before a chain activation.
    /// </summary>
    public static Task<bool> QueueMissionCheckpoint(ulong characterGuid, uint activeMissionId,
        IReadOnlyList<MissionCheckpointRecord> states, IEnumerable<uint> completedMissions)
    {
        var path = FindStoragePath();
        if (path == null) return Task.FromResult(false);
        // Serialize/copy now: never allow the worker to observe mutable game state or a changed test storage path.
        var detached = JsonSerializer.Deserialize<List<MissionCheckpointRecord>>(JsonSerializer.Serialize(states))!;
        var snapshot = new MissionSnapshot(path, characterGuid, activeMissionId, detached, completedMissions.Distinct().ToList());
        var key = MissionQueueKey(path, characterGuid);
        lock (MissionQueueLock)
        {
            if (MissionQueues.TryGetValue(key, out var existing))
            {
                existing.Pending = snapshot;
                // Failed queues retain their completed result so a late flush remains honest.
                // Running is updated under this lock, unlike Task.IsCompleted which can lag
                // behind DrainMissionQueue returning and strand a newly queued snapshot.
                if (!existing.Running)
                {
                    existing.Running = true;
                    existing.Worker = Task.Run(() => DrainMissionQueue(key, existing));
                }
                return existing.Worker;
            }

            var queue = new MissionWriteQueue { Pending = snapshot, Running = true };
            MissionQueues[key] = queue;
            queue.Worker = Task.Run(() => DrainMissionQueue(key, queue));
            return queue.Worker;
        }
    }

    private static (string, ulong) MissionQueueKey(string path, ulong guid)
        => (Path.GetFullPath(path).ToUpperInvariant(), (guid & 0xffffffffffffff00ul) is var masked && masked != 0 ? masked : guid);

    private static bool DrainMissionQueue((string Path, ulong Guid) key, MissionWriteQueue queue)
    {
        bool success = true;
        while (true)
        {
            MissionSnapshot snapshot;
            lock (MissionQueueLock)
            {
                if (queue.Pending == null)
                {
                    queue.Running = false;
                    // Keep one failure result per path/character, without retained snapshots
                    // or automatic retries. A later successful write removes this entry.
                    if (success) MissionQueues.Remove(key);
                    return success;
                }

                snapshot = queue.Pending;
                queue.Pending = null;
            }

            // The latest detached checkpoint supersedes earlier progress for this character.
            success = SaveMissionSnapshot(snapshot);
        }
    }

    public static Task<bool> FlushMissionWritesAsync(ulong characterGuid)
    {
        var path = FindStoragePath();
        if (path == null) return Task.FromResult(true);
        lock (MissionQueueLock)
        {
            return MissionQueues.TryGetValue(MissionQueueKey(path, characterGuid), out var queue)
                ? queue.Worker : Task.FromResult(true);
        }
    }

    public static async Task<bool> FlushAllMissionWritesAsync()
    {
        Task<bool>[] workers;
        lock (MissionQueueLock) workers = MissionQueues.Values.Select(q => q.Worker).ToArray();
        return (await Task.WhenAll(workers)).All(success => success);
    }

    private static bool SaveMissionSnapshot(MissionSnapshot snapshot)
    {
        lock (FileLock)
        {
            try
            {
                using var crossProcessLock = Shared.Common.CrossProcessFileLock.Acquire();
                var characters = JsonSerializer.Deserialize<List<CharacterFileRecord>>(File.ReadAllText(snapshot.Path),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (characters == null) return false;
                var masked = snapshot.Guid & 0xffffffffffffff00ul;
                var found = characters.FirstOrDefault(c => c.CharacterGuid == snapshot.Guid)
                    ?? (masked != 0 ? characters.FirstOrDefault(c => (c.CharacterGuid & 0xffffffffffffff00ul) == masked) : null)
                    ?? (snapshot.Guid == 0 ? characters.FirstOrDefault(c => c.IsActive) : null);
                if (found == null) return false;
                found.CompletedMissions ??= [];
                foreach (var completed in snapshot.CompletedMissions)
                {
                    if (!found.CompletedMissions.Contains(completed)) found.CompletedMissions.Add(completed);
                }

                found.ActiveMissionId = snapshot.ActiveMissionId;
                found.ActiveMissionStates = snapshot.States;
                found.LastSeenAt = DateTime.UtcNow;
                SaveCharactersList(snapshot.Path, characters);
                Logger.Debug("Saved mission checkpoints for character {Guid}: {Count} active, primary {MissionId}",
                    snapshot.Guid, snapshot.States.Count, snapshot.ActiveMissionId);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Failed to save mission checkpoints for character {Guid}", snapshot.Guid);
                return false;
            }
        }
    }
}

/// <summary>Server-owned checkpoint extension; objective text and targets are rebuilt from the current SDB.</summary>
public sealed class MissionCheckpointRecord
{
    public int Version { get; set; } = 1;
    public uint MissionId { get; set; }
    public string SchemaFingerprint { get; set; } = string.Empty;
    public uint CurrentStageOrder { get; set; }
    public bool InstanceEncounterWon { get; set; }
    public int InstanceEncounterVictoryVersion { get; set; }
    public List<MissionObjectiveCheckpointRecord> Objectives { get; set; } = [];
}

public sealed class MissionObjectiveCheckpointRecord
{
    public uint ObjectiveIdx { get; set; }
    public uint Order { get; set; }
    public uint WaypointId { get; set; }
    public byte Status { get; set; }
    public uint CurrentCount { get; set; }
    public uint TargetCount { get; set; }
}
