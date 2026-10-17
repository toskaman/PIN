using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using GameServer.Entities.Character;

namespace GameServer.Systems.Missions;

/// <summary>
/// Round 24: scripted story beats for instanced missions, rebuilt from the client's own mission dialogue
/// (research/STORY_DIALOG_CHAINS.md). Most instances pack a whole scripted run into one or two SDB rows
/// ("Follow Fuller through WARCOM"); the beats replay that run in the retail order: a dialogue chain, a pause,
/// an enemy group that must die, and so on. A sequence either completes its row at the end or leaves it to the
/// row's own binding (an instance boss).
/// </summary>
public partial class MissionService
{
    internal enum BeatKind
    {
        Say,
        Wait,
        Fight,
    }

    internal sealed record Beat(BeatKind Kind, uint DialogId = 0, float Seconds = 0, uint[] Monsters = null, int Count = 0, Vector3? At = null);

    internal sealed record Sequence(Beat[] Beats, bool CompleteStageAtEnd = true);

    internal static Beat Say(uint dialogId, float holdSeconds = 6) => new(BeatKind.Say, dialogId, holdSeconds);

    internal static Beat Wait(float seconds) => new(BeatKind.Wait, 0, seconds);

    internal static Beat Fight(uint[] monsters, int count, Vector3? at = null) => new(BeatKind.Fight, 0, 0, monsters, count, at);

    private static readonly uint[] Aranha = [245, 384];

    private static readonly uint[] ChosenTroops = [1196, 543];

    /// <summary>mission → objective order → scripted beats.</summary>
    internal static readonly Dictionary<uint, Dictionary<uint, Sequence>> Sequences = BuildSequences();

    private static Sequence Seq(params Beat[] beats) => new(beats);

    private static Sequence SeqThenBoss(params Beat[] beats) => new(beats, CompleteStageAtEnd: false);

    private static Dictionary<uint, Dictionary<uint, Sequence>> BuildSequences() => new()
    {
        // M01 Everything Is Shadow (815): the WARCOM walk-through with Fuller (dialogue 40697-40759). The row is
        // closed by the instance boss, so the sequence only plays the run before it.
        [815] = new()
        {
            [3] = SeqThenBoss(
                Say(40697, 5), Say(40698, 25), Say(40703, 5), Say(40525, 6), Fight(Aranha, 4),
                Say(40714, 8), Say(40538, 15), Say(40720, 6), Say(40548, 12), Fight(ChosenTroops, 4),
                Say(45896, 6), Say(40555, 6), Say(40558, 6), Say(40560, 6), Fight(ChosenTroops, 4),
                Say(40564, 40), Say(40738, 15), Say(40743, 6), Say(40580, 8), Say(40585, 20), Fight(ChosenTroops, 5),
                Say(42029, 25)),
        },

        // M02 Bathsheba (817): Kara's turret briefing, three Chosen waves with dropship countdowns (40618-40688).
        [817] = new()
        {
            [3] = Seq(Say(40071, 8), Say(40073, 45)),
            [4] = Seq(Say(46274, 12), Wait(6)),
            [5] = Seq(Say(40083, 6), Say(40618, 6), Say(40619, 6), Say(40620, 6), Say(40621, 10)),
            [6] = Seq(Say(40084, 12), Say(40085, 50)),
            [7] = Seq(Say(40624, 10), Say(40625, 10), Say(40626, 5), Say(40627, 5), Say(40092, 2), Fight(ChosenTroops, 6), Say(40646, 20)),
            [8] = Seq(Say(40647, 10), Say(40648, 10), Say(40649, 5), Say(40650, 5), Say(40098, 2), Fight(ChosenTroops, 6), Say(40099, 2), Fight(ChosenTroops, 4), Say(40657, 40)),
            [9] = Seq(Say(40661, 3), Say(40663, 5), Say(40664, 10), Say(40665, 10), Say(40666, 5), Say(40667, 5), Fight(ChosenTroops, 6), Say(40685, 2), Fight([543], 1)),
        },

        // M06 Safe House (837): Kara and GiGi reclaim the bunker (40452-40495, 46056-46073).
        [837] = new()
        {
            [2] = Seq(
                Say(40452, 25), Say(40455, 15), Wait(5), Say(40463, 5), Fight(Aranha, 4), Say(40464, 6), Say(40467, 6),
                Say(40474, 8), Fight(Aranha, 4), Say(46056, 6), Fight([384], 1), Say(46058, 15), Wait(8),
                Say(40480, 30), Say(40484, 8), Say(40486, 12), Say(40489, 4), Say(40490, 6), Say(46064, 6), Say(46065, 4),
                Say(46066, 8), Fight([384], 3), Say(46073, 6), Say(40495, 35)),
        },

        // M07 Trespass (810): stealth infiltration with Bathsheba on comms (42049-42125). The Mullen module disables
        // weapons in the original, so there is no fight.
        [810] = new()
        {
            [2] = Seq(Say(42049, 30), Say(42058, 12), Say(42060, 4)),
            [3] = Seq(Say(42061, 15)),
            [4] = Seq(Say(42069, 8), Say(41734, 12)),
            [5] = Seq(Say(42070, 10), Say(42073, 20)),
            [6] = Seq(Say(42077, 8), Say(42082, 6)),
            [7] = Seq(Wait(8)),
            [8] = Seq(Say(42084, 4), Say(42085, 10), Say(41737, 30)),
            [9] = Seq(Say(42106, 6)),
            [10] = Seq(Say(42107, 15), Say(42111, 10)),
            [11] = Seq(Say(42115, 6), Say(42119, 8), Say(42121, 6), Say(42125, 10)),
        },

        // M10 Off The Grid (742): Thump Dump tunnel hatch, turrets and the Chosen virus (41540-41615).
        [742] = new()
        {
            [2] = Seq(Say(41540, 30)),
            [3] = Seq(Say(41552, 30)),
            [4] = Seq(Say(41555, 4), Fight(ChosenTroops, 5), Say(41557, 15)),
            [5] = Seq(Say(41572, 6), Say(41574, 4), Fight(ChosenTroops, 6), Say(41576, 18)),
            [6] = Seq(Say(41595, 40), Say(41594, 20), Say(41601, 4), Fight(ChosenTroops, 6), Say(41602, 4), Fight(ChosenTroops, 4), Say(41608, 15)),
            [7] = Seq(Wait(5)),
            [8] = Seq(Say(41612, 12), Say(41615, 30)),
        },

        // M05 No Exit (751): the evacuation, Sparrow I shot down, Ogrix and the wait for Sparrow II (45943-45974).
        [751] = new()
        {
            [3] = Seq(Say(45947, 8)),
            [4] = Seq(Say(46027, 10)),
            [5] = Seq(Say(45956, 15), Say(45960, 8)),
            [6] = Seq(Say(45962, 8), Fight([543], 2), Say(46037, 4)),
            [7] = Seq(Say(46001, 4), Fight(ChosenTroops, 4), Say(45965, 8)),
            [8] = Seq(Say(45989, 4), Fight([543], 2), Say(46039, 4)),
            [9] = Seq(Say(46004, 4), Fight(ChosenTroops, 4)),
            [10] = Seq(Say(46036, 6), Fight([543], 2), Say(46040, 4)),
            [11] = Seq(Say(46006, 4), Fight(ChosenTroops, 5), Say(45968, 10)),
            [12] = Seq(Say(46008, 4), Fight([543], 3)),
            [13] = Seq(Say(45972, 6), Fight(ChosenTroops, 6)),
        },

        // M04 Razorwind (743): the assault on the Chosen fortress, data download and bike escape (41808-41875).
        [743] = new()
        {
            [3] = Seq(Say(41808, 6), Say(46048, 6)),
            [4] = Seq(Say(41820, 3), Wait(5)),
            [5] = Seq(Say(41823, 3), Fight(ChosenTroops, 4), Say(41827, 5)),
            [6] = Seq(Say(41830, 8), Fight(ChosenTroops, 3), Say(41832, 4)),
            [7] = Seq(Say(41833, 4)),
            [8] = Seq(Say(41824, 3), Fight(ChosenTroops, 4)),
            [9] = Seq(Say(46052, 5)),
            [10] = Seq(Say(41841, 8), Say(41843, 3)),
            [11] = Seq(Say(41845, 8), Fight(ChosenTroops, 6), Say(41825, 3)),
            [12] = Seq(Say(41826, 3), Fight(ChosenTroops, 4)),
            [13] = Seq(Say(41851, 8), Say(41854, 3), Fight(ChosenTroops, 5), Say(41856, 15)),
            [15] = Seq(Say(41866, 6)),
            [16] = Seq(Say(41871, 5)),
            [17] = Seq(Say(41873, 5), Wait(10), Say(41874, 5)),
        },

        // M08 Catch Of The Day (747): Kara, the bandit cave and the live Chosen commander (41953-41998).
        [747] = new()
        {
            [4] = SeqThenBoss(
                Say(41953, 6), Say(41954, 25), Say(41959, 20), Say(41968, 4), Fight(ChosenTroops, 5), Say(41970, 15),
                Say(41974, 6), Wait(10), Say(41975, 5), Wait(8), Say(41977, 35), Say(41987, 20), Fight(ChosenTroops, 4),
                Say(41990, 5), Say(41992, 4), Fight(ChosenTroops, 3), Say(41993, 10), Say(41997, 5)),
        },

        // Lab 16 / Arcfield Stabilization Matrix (861): four Chosen assaults, then the Matrix is destroyed (46112, 47411-47555).
        [861] = new()
        {
            [3] = Seq(Say(46112, 45)),
            [4] = Seq(Say(47411, 40)),
            [5] = Seq(Say(47420, 8), Say(47422, 20)),
            [6] = Seq(Say(47429, 5), Say(47430, 8), Fight(ChosenTroops, 5), Say(47434, 8), Say(47437, 6)),
            [7] = Seq(Say(47441, 40)),
            [8] = Seq(Say(47453, 10), Fight(ChosenTroops, 6), Say(47463, 5)),
            [9] = Seq(Say(47481, 35), Say(47490, 4), Fight(ChosenTroops, 6), Say(47491, 8), Say(47494, 5), Say(47497, 5)),
            [10] = Seq(Say(47501, 5), Say(47502, 25), Say(47511, 3), Fight(ChosenTroops, 6), Say(47512, 8), Say(47515, 6), Say(47517, 5)),
            [11] = Seq(Say(47521, 40), Say(47530, 30), Say(47539, 3), Fight(ChosenTroops, 7)),
            [12] = Seq(Say(47540, 6), Say(47543, 6), Say(47545, 8), Say(47550, 6)),
            [13] = Seq(Say(47553, 5), Fight(ChosenTroops, 5), Say(47555, 15)),
        },
    };

    private sealed class SequenceRun
    {
        public int Index;
        public long DueMs;
        public HashSet<ulong> Group = [];
    }

    private readonly ConcurrentDictionary<(ulong Player, uint Mission, uint Order), SequenceRun> _sequenceRuns = new();

    internal static bool HasSequence(uint missionId, uint order) =>
        Sequences.TryGetValue(missionId, out var stages) && stages.ContainsKey(order);

    private void StartSequence(INetworkPlayer player, PlayerMissionState state)
    {
        if (!Sequences.TryGetValue(state.MissionId, out var stages) || !stages.ContainsKey(state.CurrentStageOrder))
        {
            return;
        }

        if (_sequenceRuns.TryAdd((player.PlayerId, state.MissionId, state.CurrentStageOrder), new SequenceRun { DueMs = (long)_shard.CurrentTimeLong + 1500 }))
        {
            Logger.Information("Story sequence started for Mission {MissionId} stage {Order}", state.MissionId, state.CurrentStageOrder);
        }
    }

    private void TickSequences()
    {
        if (_sequenceRuns.IsEmpty)
        {
            return;
        }

        var now = (long)_shard.CurrentTimeLong;
        foreach (var (key, run) in _sequenceRuns.ToArray())
        {
            var player = _shard.Clients.Values.FirstOrDefault(p => p.PlayerId == key.Player);
            PlayerMissionState state = null;
            if (player?.CharacterEntity == null || !_playerMissions.TryGetValue(key.Player, out var missions) ||
                !missions.TryGetValue(key.Mission, out state) || state.Status != 2 || state.CurrentStageOrder != key.Order)
            {
                // Player left or the row moved on (e.g. the boss died first): drop the run.
                _sequenceRuns.TryRemove(key, out _);
                continue;
            }

            run.Group.RemoveWhere(id => !_shard.Entities.TryGetValue(id, out var e) || e is not CharacterEntity { Alive: true });
            if (run.Group.Count > 0 || now < run.DueMs)
            {
                continue;
            }

            var seq = Sequences[key.Mission][key.Order];
            if (run.Index >= seq.Beats.Length)
            {
                _sequenceRuns.TryRemove(key, out _);
                if (seq.CompleteStageAtEnd)
                {
                    CompleteCurrentDirectedStage(player, state);
                }

                continue;
            }

            var beat = seq.Beats[run.Index++];
            switch (beat.Kind)
            {
                case BeatKind.Say:
                    SendDialogScripts(player, [beat.DialogId]);
                    run.DueMs = now + (long)(beat.Seconds * 1000);
                    break;
                case BeatKind.Wait:
                    run.DueMs = now + (long)(beat.Seconds * 1000);
                    break;
                case BeatKind.Fight:
                    run.Group = SpawnSequenceGroup(player, beat);
                    run.DueMs = now + 1000;
                    break;
            }
        }
    }

    private HashSet<ulong> SpawnSequenceGroup(INetworkPlayer player, Beat beat)
    {
        var group = new HashSet<ulong>();
        var anchor = beat.At ?? player.CharacterEntity.Position;
        var level = (byte)Math.Clamp(player.CharacterEntity.CurrentLevel, 1u, 50u);
        for (int i = 0; i < beat.Count; i++)
        {
            var angle = (float)(i * 2 * Math.PI / beat.Count);
            var pos = anchor + new Vector3(MathF.Cos(angle) * 12f, MathF.Sin(angle) * 12f, 1f);
            var npc = _shard.EntityMan?.SpawnCharacter(beat.Monsters[i % beat.Monsters.Length], pos, null, false, level);
            if (npc != null)
            {
                group.Add(npc.EntityId);
            }
        }

        return group;
    }
}
