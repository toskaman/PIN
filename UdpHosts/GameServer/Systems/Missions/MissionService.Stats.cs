using System;
using System.Linq;
using GameServer.Entities.Character;
using GameServer.Systems.CharacterLifecycle;

namespace GameServer.Systems.Missions;

/// <summary>Round 26: player statistics that "counter" objectives (bounties, dailies, events) are made of.</summary>
public enum MissionStat
{
    Revive,
    CrystiteEarned,
    XpEarned,
    Reputation,
    Purchase,
    OnlineMinute,

    /// <summary>Meters driven or ridden in a vehicle while in a squad ("Travel Xm in a bounty group").</summary>
    GroupVehicleDistance,

    /// <summary>Players watching an emote at once ("Party Animal": dance in front of N people at once). Not additive.</summary>
    EmoteAudience,
}

/// <summary>
/// Round 26 (ACT-101, MISSION_NATURAL_AUDIT): 40+ bounty/daily rows ("Revive 5 Players", "Earn X Crystite", "Earn X
/// experience without dying", "Earn X reputation for any faction", "Spend in one purchase", "Remain online for N mins")
/// had no game event feeding them, so these missions could be accepted but never finished. The systems that produce
/// those statistics now report them here; rows are matched on their SDB text like every other objective family.
/// "without dying" rows restart from zero when the player dies. APPROXIMATION: the bounty targets themselves are the
/// row TargetCount parsed from the SDB text (often 1), the original per-bounty numbers are not in the client data.
/// </summary>
public partial class MissionService
{
    private const ulong OnlineMinuteMs = 60_000;
    private ulong _lastOnlineMinute;

    internal static bool StatMatchesObjective(MissionStat stat, string title, string description)
    {
        var text = ((title ?? string.Empty) + " " + (description ?? string.Empty)).ToLowerInvariant();
        return stat switch
        {
            MissionStat.Revive => text.Contains("revive"),
            MissionStat.CrystiteEarned => text.Contains("crystite") && !text.Contains("convert") && !text.Contains("resonator") &&
                (text.Contains("earn") || text.Contains("gather")),
            MissionStat.XpEarned => text.Contains("experience") && text.Contains("earn"),
            MissionStat.Reputation => text.Contains("reputation") && text.Contains("earn"),
            MissionStat.Purchase => text.Contains("purchase") && text.Contains("spend"),
            MissionStat.OnlineMinute => text.Contains("remain online") || text.Contains("online for") || text.Contains("standby for reward"),
            MissionStat.GroupVehicleDistance => text.Contains("travel") && text.Contains("bounty group"),
            MissionStat.EmoteAudience => text.Contains("show-off") || (text.Contains("dance") && text.Contains("people")),
            _ => false,
        };
    }

    /// <summary>Credits <paramref name="amount"/> of <paramref name="stat"/> to the player's matching active rows.</summary>
    public void OnPlayerStat(INetworkPlayer player, MissionStat stat, uint amount = 1)
    {
        if (player == null || amount == 0 || !_playerMissions.TryGetValue(player.PlayerId, out var missions))
        {
            return;
        }

        foreach (var mission in missions.Values.Where(m => m.Status == 2).ToList())
        {
            foreach (var row in mission.Objectives.Values.Where(o => o.Status == 1 && o.Order == mission.CurrentStageOrder).ToList())
            {
                if (!StatMatchesObjective(stat, row.Title, row.Description))
                {
                    continue;
                }

                if (stat == MissionStat.EmoteAudience)
                {
                    // the largest audience gathered at once, not a running total
                    if (amount > row.CurrentCount)
                    {
                        UpdateObjectiveProgress(player, mission.MissionId, row.ObjectiveIdx, amount, row.TargetCount);
                    }
                }
                else
                {
                    AdvanceObjective(player, mission.MissionId, row.ObjectiveIdx, amount);
                }
            }
        }
    }

    private void OnCharacterRevived(CharacterRevivedEvent evt)
    {
        if (evt.Target is { IsPlayerControlled: true } target && evt.Reviver is CharacterEntity { IsPlayerControlled: true } reviver &&
            !ReferenceEquals(target, reviver) && reviver.Player is INetworkPlayer player)
        {
            OnPlayerStat(player, MissionStat.Revive);
        }
    }

    /// <summary>"... without dying" rows start over when their player dies.</summary>
    private void ResetWithoutDyingRows(CharacterEntity victim)
    {
        if (victim.Player is not INetworkPlayer player || !_playerMissions.TryGetValue(player.PlayerId, out var missions))
        {
            return;
        }

        foreach (var mission in missions.Values.Where(m => m.Status == 2))
        {
            foreach (var row in mission.Objectives.Values.Where(o => o.Status == 1 && o.CurrentCount > 0 &&
                         ((o.Title ?? string.Empty) + " " + (o.Description ?? string.Empty)).Contains("without dying", StringComparison.OrdinalIgnoreCase)))
            {
                UpdateObjectiveProgress(player, mission.MissionId, row.ObjectiveIdx, 0, row.TargetCount);
            }
        }
    }

    private void TickOnlineMinutes(ulong currentTime)
    {
        if (_lastOnlineMinute == 0)
        {
            _lastOnlineMinute = currentTime;
            return;
        }

        if (currentTime - _lastOnlineMinute < OnlineMinuteMs)
        {
            return;
        }

        _lastOnlineMinute = currentTime;
        foreach (var client in _shard.Clients.Values)
        {
            if (client is { CharacterEntity: not null } np)
            {
                OnPlayerStat(np, MissionStat.OnlineMinute);
            }
        }
    }
}
