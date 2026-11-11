#nullable enable
using System;
using System.Collections.Concurrent;
using AeroMessages.GSS.Character.Controller;

namespace GameServer.Systems.Economy;

/// <summary>
/// PIN (BUG-0154): Dashboard "Playtime Reward" (TimedDailyReward). Every spawn used to force State=ROLLED with no
/// result: the client never sent RequestTimedDailyRewardRoll from "Claim reward!" (already rolled) and FieldReport
/// tried an automatic commit ("Requires user interaction"). Now the timer is STARTED and ready at the first spawn,
/// kept across respawns, and each committed stage starts the next one after <see cref="StageDelayMs"/>.
/// </summary>
public static class PlaytimeReward
{
    /// <summary>Last stage that pays out (stages 0..MaxStage).</summary>
    public const byte MaxStage = 3;

    /// <summary>Played time before the next stage can be claimed (shard time is in milliseconds).</summary>
    public const uint StageDelayMs = 15 * 60 * 1000;

    // Progress of the day per character, so a relog does not restart the rewards (kept for the server's lifetime).
    private static readonly ConcurrentDictionary<ulong, (DateTime Day, byte Stage, bool Done, DateTime ReadyAtUtc)> _progress = new();

    /// <summary>State to send on spawn/respawn: a fresh character gets stage 0 ready now; an existing timer is kept.</summary>
    public static TimedDailyRewardData OnSpawn(TimedDailyRewardData current, uint now) => OnSpawn(current, now, 0, DateTime.UtcNow);

    /// <summary>As above, resuming today's progress of <paramref name="characterId"/> after a relog.</summary>
    public static TimedDailyRewardData OnSpawn(TimedDailyRewardData current, uint now, ulong characterId, DateTime utcNow)
    {
        bool fresh = current.State == TimedDailyRewardData.TimedDailyRewardState.IDLE && current.Stage == 0 && current.MaxRolls == 0;
        if (!fresh)
        {
            return current;
        }

        if (characterId != 0 && _progress.TryGetValue(characterId, out var saved) && saved.Day == utcNow.Date)
        {
            if (saved.Done)
            {
                return AfterCommit(MaxStage, now);
            }

            var wait = saved.ReadyAtUtc - utcNow;
            uint waitMs = wait > TimeSpan.Zero ? (uint)Math.Min(wait.TotalMilliseconds, StageDelayMs) : 0;
            return Started(saved.Stage, unchecked(now + waitMs));
        }

        return Started(0, now);
    }

    /// <summary>Records a committed stage for <paramref name="characterId"/> (relog resume).</summary>
    public static void Remember(ulong characterId, byte committedStage, DateTime utcNow)
    {
        if (characterId == 0)
        {
            return;
        }

        bool done = committedStage >= MaxStage;
        _progress[characterId] = (utcNow.Date, done ? MaxStage : (byte)(committedStage + 1), done, utcNow.AddMilliseconds(StageDelayMs));
    }

    /// <summary>State after a committed stage: the next stage starts its countdown, or IDLE once all stages are paid.</summary>
    public static TimedDailyRewardData AfterCommit(byte committedStage, uint now)
    {
        if (committedStage >= MaxStage)
        {
            return new TimedDailyRewardData
            {
                Stage = (byte)(MaxStage + 1),
                State = TimedDailyRewardData.TimedDailyRewardState.IDLE,
                MaxRolls = 1,
            };
        }

        return Started((byte)(committedStage + 1), unchecked(now + StageDelayMs));
    }

    private static TimedDailyRewardData Started(byte stage, uint readyAt) => new()
    {
        Stage = stage,
        State = TimedDailyRewardData.TimedDailyRewardState.STARTED,
        RollNumber = 0,
        MaxRolls = 1,
        CountdownToTime = readyAt,
    };
}
