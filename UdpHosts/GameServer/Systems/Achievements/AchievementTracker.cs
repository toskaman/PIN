#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using GameServer.Entities.Character;
using Serilog;
using Shared.Common.Economy;

namespace GameServer.Systems.Achievements;

/// <summary>Counted activities that feed achievements.</summary>
public enum AchievementCounter
{
    CrashedLgvDefend,
    CrashedLgvCourier,
    CrashedThumper,
    MeldingTornado,
    WorldEvent,
    ChosenKill,
    MeldingKill,
    GaeaKill,
    BaneclawKill,
}

/// <summary>
/// Round 8 (2026-09-29): counted achievements. prod-1962 achievements are <c>clientmissions::Mission</c> rows with
/// <c>is_achievement = 1</c>; the client has no counting logic, the server unlocks them (AchievementUnlocked). Thresholds
/// are the numbers in each achievement's SDB description:
/// <list type="bullet">
/// <item>381 "One Man's Trash..." - Defend a crashed LGV 25 times.</item>
/// <item>279 "Reuse and Recycle" - Salvage 25 Crashed Thumpers.</item>
/// <item>268 "Tornado Chaser" - Destroy 25 Melding Tornadoes.</item>
/// <item>266 "Legend of the Accord" - Complete 100 World Events (crashed LGV, crashed thumper, tornado).</item>
/// <item>175 "Scourge of the Chosen" - Kill 1000 Chosen; 281 "Melding Enforcer" / 284 "Gaea Enforcer" - 2,500 kills;
/// 690 "The Abyss also Gazes..." - 5000 Chosen + Melded; 290 "Endangered Species" - 10,000 Gaea and 10,000 Melding.</item>
/// <item>522/524/525/526/1024 - any battleframe at level 10/20/30/40/45; 906-916 - Elite rank 1 ... 1000.</item>
/// <item>534 "It's Dangerous to go Alone" - Join a Squad.</item>
/// </list>
/// "Courier a Crashed LGV 25 Times" exists only as orphan text (168774) in prod-1962 - no Mission row - so the courier
/// variant is counted (and feeds 266) but unlocks nothing. Counters persist in the economy ledger.
/// </summary>
public static class AchievementTracker
{
    private static readonly ILogger Logger = Log.ForContext(typeof(AchievementTracker));

    public static readonly IReadOnlyDictionary<AchievementCounter, (uint AchievementId, uint Threshold)[]> Counted =
        new Dictionary<AchievementCounter, (uint, uint)[]>
        {
            [AchievementCounter.CrashedLgvDefend] = [(381, 25)],
            [AchievementCounter.CrashedLgvCourier] = [],
            [AchievementCounter.CrashedThumper] = [(279, 25)],
            [AchievementCounter.MeldingTornado] = [(268, 25)],
            [AchievementCounter.WorldEvent] = [(266, 100)],
            [AchievementCounter.ChosenKill] = [(175, 1000)],
            [AchievementCounter.MeldingKill] = [(281, 2500)],
            [AchievementCounter.GaeaKill] = [(284, 2500)],
            [AchievementCounter.BaneclawKill] = [(388, 10)],
        };

    public static readonly (uint Level, uint AchievementId)[] FrameLevelAchievements = [(10, 522), (20, 524), (30, 525), (40, 526), (45, 1024)];

    public static readonly (uint Rank, uint AchievementId)[] EliteRankAchievements =
        [(1, 906), (10, 907), (50, 908), (100, 909), (150, 910), (200, 911), (300, 912), (400, 913), (500, 914), (750, 915), (1000, 916)];

    public const uint JoinSquadAchievement = 534;

    // Counters are cached per character (masked id, as the ledger keys them) so kills do not hit the disk on the
    // game tick; each change is persisted in the background (EconomyLedger serializes writers).
    private static readonly ConcurrentDictionary<ulong, ConcurrentDictionary<string, uint>> Cache = new();

    /// <summary>Test hook: forget cached counters (pair with EconomyLedger.ResetMemory).</summary>
    public static void ResetCache() => Cache.Clear();

    /// <summary>Adds <paramref name="amount"/> to a counter and unlocks every achievement whose threshold is reached.</summary>
    public static uint Record(CharacterEntity? character, AchievementCounter counter, uint amount = 1)
    {
        if (character?.Player == null || amount == 0)
        {
            return 0;
        }

        ulong characterId = character.Player.CharacterId;
        var counters = Counters(characterId);
        string key = counter.ToString();
        uint value = counters.AddOrUpdate(key, amount, (_, current) => (uint)Math.Min(uint.MaxValue, (ulong)current + amount));
        Persist(characterId, key, value);

        if (Counted.TryGetValue(counter, out var achievements))
        {
            foreach (var (id, threshold) in achievements)
            {
                if (value >= threshold)
                {
                    character.UnlockAchievement(id);
                }
            }
        }

        // Kill combinations.
        if (counter is AchievementCounter.ChosenKill or AchievementCounter.MeldingKill or AchievementCounter.GaeaKill)
        {
            uint chosen = Value(counters, AchievementCounter.ChosenKill), melding = Value(counters, AchievementCounter.MeldingKill), gaea = Value(counters, AchievementCounter.GaeaKill);
            if ((ulong)chosen + melding >= 5000)
            {
                character.UnlockAchievement(690);
            }

            if (gaea >= 10000 && melding >= 10000)
            {
                character.UnlockAchievement(290);
            }
        }

        return value;
    }

    /// <summary>Current value of a counter.</summary>
    public static uint Get(ulong characterId, AchievementCounter counter) => Value(Counters(characterId), counter);

    private static ConcurrentDictionary<string, uint> Counters(ulong characterId)
        => Cache.GetOrAdd(characterId & 0xffffffffffffff00ul, _ => new ConcurrentDictionary<string, uint>(EconomyLedger.Get(characterId).AchievementCounters));

    private static uint Value(ConcurrentDictionary<string, uint> counters, AchievementCounter counter)
        => counters.TryGetValue(counter.ToString(), out var v) ? v : 0;

    private static void Persist(ulong characterId, string key, uint value)
    {
        void Write()
        {
            try
            {
                EconomyLedger.Update(characterId, e =>
                {
                    e.AchievementCounters.TryGetValue(key, out var saved);
                    e.AchievementCounters[key] = Math.Max(saved, value);
                });
            }
            catch (Exception ex)
            {
                Logger.Warning(ex, "Achievement counter {Counter} not saved for {CharacterId}", key, characterId);
            }
        }

        if (EconomyLedger.Directory == null)
        {
            Write();
        }
        else
        {
            System.Threading.Tasks.Task.Run(Write);
        }
    }

    /// <summary>World event completion: the event's own counter plus "Legend of the Accord".</summary>
    public static void OnWorldEvent(CharacterEntity? character, AchievementCounter counter)
    {
        Record(character, counter);
        Record(character, AchievementCounter.WorldEvent);
    }

    /// <summary>Kill credit by the victim's faction id (SDB dbcharacter::Faction: 2/47 Chosen, 6 Melding, 7 Gaea).</summary>
    public static void OnKill(CharacterEntity? killer, uint victimFactionId)
    {
        AchievementCounter? counter = victimFactionId switch
        {
            2 or 47 => AchievementCounter.ChosenKill,
            6 => AchievementCounter.MeldingKill,
            7 => AchievementCounter.GaeaKill,
            _ => null,
        };
        if (counter != null)
        {
            Record(killer, counter.Value);
        }
    }

    public static void OnFrameLevel(CharacterEntity? character, uint level)
    {
        if (character == null)
        {
            return;
        }

        foreach (var (required, id) in FrameLevelAchievements)
        {
            if (level >= required)
            {
                character.UnlockAchievement(id);
            }
        }
    }

    public static void OnEliteRank(CharacterEntity? character, uint rank)
    {
        if (character == null)
        {
            return;
        }

        foreach (var (required, id) in EliteRankAchievements)
        {
            if (rank >= required)
            {
                character.UnlockAchievement(id);
            }
        }
    }

    public static void OnSquadJoined(CharacterEntity? character) => character?.UnlockAchievement(JoinSquadAchievement);
}
