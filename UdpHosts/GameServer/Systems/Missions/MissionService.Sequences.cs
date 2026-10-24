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

    /// <summary>
    /// True when the stage completes on its own after a scripted timer (dialogue/wait beats only, or a directed Timed
    /// step): nothing the player does or suffers is involved. Used by the QA harness so that a row ending during a
    /// decoy kill or a death/respawn check is not mistaken for a wrong-entity/failure advance.
    /// </summary>
    /// <summary>True when a server script (story sequence or directed step) drives the stage.</summary>
    public static bool IsScriptedStage(uint missionId, uint stageOrder) =>
        (Sequences.TryGetValue(missionId, out var bySequence) && bySequence.ContainsKey(stageOrder)) ||
        (DirectedDungeons.TryGetValue(missionId, out var byStep) && byStep.ContainsKey(stageOrder));

    public static bool IsSelfAdvancingStage(uint missionId, uint stageOrder)
    {
        if (Sequences.TryGetValue(missionId, out var bySequence) && bySequence.TryGetValue(stageOrder, out var sequence))
        {
            return sequence.CompleteStageAtEnd && sequence.Beats.All(b => b.Kind != BeatKind.Fight);
        }

        return DirectedDungeons.TryGetValue(missionId, out var byStep) && byStep.TryGetValue(stageOrder, out var step)
            && step.Kind == DirectedStepKind.Timed;
    }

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

        // ---- Round 25 (2026-10-20): the twelve remaining story instances, rebuilt from the client's own dialogue
        // chains (dbdialogdata::DialogScript, research/STORY_DIALOG_CHAINS.md). Chain ranges were assigned from their
        // text (speakers, places, mission names): 836 Thump Dump 40339-40391/42140-42159/43778-43789, 838 safe house
        // 42164-42277, 497 Hamerkop 46807-46863, 506 Antarctica 46372-46578, 862 Agrievan 47805-47921, 491 Cognac mine
        // 46885-46944/49506-49604, 863 WARCOM 50738-50809, 502 FOB Zephyr 47931-48101 (+46246-46266), 1010 Devil's Tusk
        // 51129-51319, 507 Amazon 50589-50699, 1045 ARES facility 55420-55500. Pauses and enemy groups are reconstructed
        // (APPROXIMATION_REGISTER); rows bound to an instance boss keep their boss binding (SeqThenBoss).

        // M09 Taken (836): Thump Dump tower, the pulse emitter, the reactor forcefield, the Executioner and Kara.
        [836] = new()
        {
            [2] = Seq(Say(40343, 30), Say(40351, 25)),
            [3] = Seq(Say(43778, 8), Wait(4)),
            [4] = Seq(Say(43780, 6), Fight(ChosenTroops, 4), Say(43782, 6), Fight(ChosenTroops, 4), Say(43787, 6), Fight(ChosenTroops, 4), Say(42146, 4)),
            [5] = Seq(Say(42147, 12), Say(42153, 20)),
            [6] = Seq(Say(40359, 8)),
            [7] = Seq(Say(40360, 5), Say(40361, 10)),
            [8] = Seq(Fight(ChosenTroops, 5), Say(43786, 3), Fight(ChosenTroops, 4)),
            [9] = Seq(Say(43789, 6), Wait(10)),
            [12] = Seq(Say(40374, 4), Say(40365, 15), Say(40376, 6)),
            [13] = Seq(Say(40378, 25), Say(40385, 8)),
        },

        // M11 Consequence (838): the overrun safe house, GiGi turned Chosen, the four consoles and Ogrix. The fights,
        // consoles and boss keep their directed/boss content; the sequences only play the retail dialogue on each row.
        [838] = new()
        {
            [3] = SeqThenBoss(Say(42175, 20), Say(42178, 20)),
            [4] = SeqThenBoss(Say(42183, 4), Say(42185, 4)),
            [5] = SeqThenBoss(Say(42186, 4), Say(42188, 6)),
            [6] = SeqThenBoss(Say(42189, 15)),
            [7] = SeqThenBoss(Say(42193, 10), Say(42195, 6)),
            [8] = SeqThenBoss(Say(42192, 4)),
            [9] = SeqThenBoss(Say(42196, 4), Say(42197, 6)),
            [10] = SeqThenBoss(Say(42199, 5), Say(42200, 6)),
            [11] = SeqThenBoss(Say(42202, 15)),
            [12] = SeqThenBoss(Say(42206, 15)),
            [13] = SeqThenBoss(Say(42211, 6), Say(42212, 15)),
            [14] = SeqThenBoss(Say(42215, 4)),
            [16] = SeqThenBoss(Say(42218, 4)),
            [17] = SeqThenBoss(Say(42220, 4)),
            [18] = SeqThenBoss(Say(42225, 6)),
            [19] = SeqThenBoss(Say(46339, 6), Say(42229, 20)),
            [20] = SeqThenBoss(Say(42238, 25), Say(42247, 6), Say(42252, 10)),
            [21] = SeqThenBoss(Say(42273, 2), Say(42274, 8)),
        },

        // M12 Prison Break (497): Hamerkop ADX overrun by Razorwind, Ranok's empty cell, then the warden boss.
        [497] = new()
        {
            [3] = SeqThenBoss(
                Say(46810, 30), Say(46817, 5), Say(46818, 4), Say(46819, 3), Fight(ChosenTroops, 4), Say(46821, 3),
                Say(46823, 3), Fight(ChosenTroops, 5), Say(46827, 12), Say(46829, 12), Say(46832, 4), Fight(ChosenTroops, 4),
                Say(46833, 6), Say(46842, 40), Say(46854, 3), Fight(ChosenTroops, 4), Say(46856, 3), Fight(ChosenTroops, 3),
                Say(46860, 3), Say(46861, 8), Say(46863, 12)),
        },

        // M14 Icebreaker (506): Antarctica, the communications tower, the Razorwind mainframe download and the bomb.
        [506] = new()
        {
            [3] = SeqThenBoss(
                Say(46380, 15), Say(46386, 15), Say(46390, 15), Say(46394, 4), Fight(ChosenTroops, 3), Say(46397, 8),
                Say(46399, 8), Wait(5), Say(46401, 4), Fight(ChosenTroops, 3), Say(46403, 4), Say(46404, 4), Fight(ChosenTroops, 4),
                Say(46406, 4), Fight(Aranha, 4), Say(46409, 4), Say(46410, 6), Say(46412, 30), Say(46453, 5), Say(46454, 15),
                Fight(ChosenTroops, 5), Say(46459, 8), Fight(ChosenTroops, 4), Say(46461, 6), Fight(ChosenTroops, 4), Say(46462, 4),
                Say(46463, 10), Fight(ChosenTroops, 6), Say(46471, 8), Say(46474, 4), Wait(5), Say(46476, 20), Say(46497, 6),
                Fight(Aranha, 3), Say(46499, 15), Say(46504, 4), Fight(ChosenTroops, 5), Say(46506, 15), Say(46510, 5),
                Fight(ChosenTroops, 3), Say(46514, 4), Say(46515, 10), Fight(ChosenTroops, 3), Say(46519, 10), Say(46524, 4),
                Say(46525, 4), Fight(ChosenTroops, 3), Say(46526, 4), Say(46530, 6), Say(46531, 6), Fight(ChosenTroops, 5),
                Say(46555, 10), Fight(ChosenTroops, 5), Say(46556, 10), Fight(ChosenTroops, 5), Say(46557, 15), Say(46562, 10),
                Say(46568, 5), Say(46571, 8), Say(46573, 20), Say(46574, 10), Say(46577, 4)),
        },

        // M15 Agrievan (862): the mine, the detonator, the energy cores and the two Melding runs. Row 19 stays bound to
        // the real instance boss.
        [862] = new()
        {
            [3] = Seq(Say(47812, 20)),
            [4] = Seq(Say(47818, 12)),
            [5] = Seq(Say(47822, 6), Wait(4), Say(47823, 4)),
            [6] = Seq(Say(47824, 4), Fight(Aranha, 4), Say(47827, 3), Say(47829, 8), Say(47832, 4), Fight(ChosenTroops, 3)),
            [7] = Seq(Say(47834, 15), Say(47840, 8), Fight(ChosenTroops, 4)),
            [8] = Seq(Say(47845, 10), Fight(ChosenTroops, 4)),
            [9] = Seq(Say(47849, 5)),
            [10] = Seq(Say(47851, 12)),
            [11] = Seq(Fight(ChosenTroops, 4), Say(47854, 6)),
            [12] = Seq(Say(47856, 10), Say(47864, 15), Say(47868, 10)),
            [13] = Seq(Say(47870, 4), Fight(ChosenTroops, 3), Say(47872, 4), Say(47873, 12)),
            [14] = Seq(Say(47878, 15), Say(47881, 10), Say(47884, 15)),
            [15] = Seq(Say(47888, 8), Say(47890, 4)),
            [16] = Seq(Fight(ChosenTroops, 5), Say(47893, 3), Say(47894, 4)),
            [17] = Seq(Fight(ChosenTroops, 3), Say(47897, 3), Say(47898, 8)),
            [18] = Seq(Say(47904, 8), Say(47907, 12), Say(47914, 4), Say(47915, 4), Wait(6)),
        },

        // M16 Unearthed (491): Cognac's mine with Mason, the locked gates, then the thumper escort to the Chosen elite.
        [491] = new()
        {
            [3] = SeqThenBoss(
                Say(46898, 10), Fight(ChosenTroops, 4), Say(46901, 15), Fight(ChosenTroops, 4), Say(46903, 8), Fight(ChosenTroops, 4),
                Say(46913, 15), Fight(ChosenTroops, 4), Say(46914, 6), Say(46918, 10), Fight(ChosenTroops, 4), Say(46924, 6),
                Say(46928, 12), Say(46930, 4), Fight(ChosenTroops, 4), Say(46933, 6), Say(46934, 20), Fight(ChosenTroops, 4),
                Say(46940, 15), Say(46942, 4), Say(46943, 8), Say(49506, 6), Say(49510, 8), Fight(ChosenTroops, 4), Say(49530, 5),
                Say(49531, 10), Say(49545, 8), Say(49554, 4), Say(49555, 4), Say(49556, 10), Fight(ChosenTroops, 4), Say(49563, 4),
                Say(49564, 4), Say(49565, 10), Fight(ChosenTroops, 4), Say(49570, 10), Say(49576, 10), Fight(ChosenTroops, 5),
                Say(49581, 6), Say(49582, 8), Fight(ChosenTroops, 5), Say(49586, 8), Fight(ChosenTroops, 4), Say(49594, 10), Say(49601, 6)),
        },

        // M17 S.O.S. (863): WARCOM under Razorwind's twins, Mason restoring security, the Consul's cell.
        [863] = new()
        {
            [3] = SeqThenBoss(
                Say(50746, 20), Fight(ChosenTroops, 4), Say(50761, 4), Say(50763, 10), Fight(ChosenTroops, 4), Say(50767, 20),
                Say(50772, 8), Fight(ChosenTroops, 4), Say(50774, 15), Say(50778, 4), Say(50779, 12), Fight(ChosenTroops, 5),
                Say(50784, 10), Say(50788, 15), Say(50793, 5), Say(50794, 6), Say(50795, 8), Fight(ChosenTroops, 5), Say(50855, 4),
                Fight(ChosenTroops, 4), Say(50856, 4), Fight(ChosenTroops, 4), Say(50809, 15)),
        },

        // M18 Vagrant Dawn (502): FOB Zephyr, the repulsors, the SIN tower, ground control and the last waves.
        [502] = new()
        {
            [3] = SeqThenBoss(
                Say(47934, 20), Say(47942, 4), Say(47943, 8), Say(47945, 10), Fight(ChosenTroops, 5), Say(47949, 6),
                Fight(ChosenTroops, 4), Say(47951, 12), Say(47955, 10), Say(47960, 6), Say(47962, 4), Fight(ChosenTroops, 4),
                Say(47963, 8), Fight(ChosenTroops, 5), Say(47967, 3), Say(47968, 3), Say(47969, 4), Fight(ChosenTroops, 4),
                Say(47970, 10), Say(47974, 5), Say(47979, 12), Fight(ChosenTroops, 5), Say(47983, 10), Wait(5), Say(47987, 4),
                Say(46246, 3), Say(46247, 3), Say(46248, 4), Say(46249, 2), Say(46250, 3), Say(46251, 2), Say(46252, 3),
                Say(46253, 2), Say(46254, 4), Say(46255, 2), Say(46256, 3), Say(46257, 5), Say(46258, 4), Say(46259, 4),
                Say(46260, 4), Say(46261, 3), Say(46262, 3), Say(46263, 4), Say(46264, 8), Say(46265, 8), Say(46266, 5),
                Say(48019, 6), Say(48021, 8), Fight(ChosenTroops, 5), Say(48023, 8), Wait(6), Say(48024, 5), Wait(6),
                Say(48026, 8), Say(48030, 10), Say(48046, 3), Fight(ChosenTroops, 6), Say(48048, 5), Fight(ChosenTroops, 6),
                Say(48050, 3), Say(48051, 4), Say(48053, 3), Fight(ChosenTroops, 6), Say(48058, 5), Say(48060, 4),
                Fight(ChosenTroops, 7), Say(48062, 5), Say(48067, 3), Fight(ChosenTroops, 7), Say(48069, 6), Say(48071, 3),
                Fight(ChosenTroops, 8), Say(48076, 10), Say(48081, 4), Say(48082, 4), Fight(ChosenTroops, 6), Say(48084, 15),
                Say(48090, 6), Say(48092, 4), Wait(8)),
        },

        // M19 Gatecrasher (1010): the Devil's Tusk strike team, the containment generators, the conduit charges and
        // the arcfolder portal.
        [1010] = new()
        {
            [4] = SeqThenBoss(
                Say(51136, 6), Say(51139, 20), Say(51146, 3), Fight(ChosenTroops, 4), Say(51148, 3), Fight(ChosenTroops, 4),
                Say(51152, 4), Say(51153, 5), Say(51156, 4), Say(51157, 15), Fight(ChosenTroops, 4), Wait(5), Fight(ChosenTroops, 4),
                Say(51169, 8), Say(51173, 4), Say(51174, 4), Say(51175, 6), Say(51176, 5), Say(51178, 8), Fight([543], 1),
                Fight(ChosenTroops, 4), Say(51187, 3), Say(51188, 5), Say(51192, 15), Say(51197, 8), Say(51202, 6),
                Say(51204, 12), Say(51206, 10), Say(51210, 15), Say(51215, 6), Fight(ChosenTroops, 5), Say(51219, 6),
                Fight(ChosenTroops, 4), Say(51222, 4), Fight(ChosenTroops, 4), Say(51224, 15), Say(51229, 5), Say(51231, 4),
                Say(51232, 4), Fight(ChosenTroops, 6), Say(51235, 4), Say(51237, 6), Say(51241, 3), Fight(ChosenTroops, 5),
                Say(51244, 2), Say(51245, 8), Say(51250, 10), Say(51254, 4), Say(51255, 5), Say(51256, 4), Say(51257, 12),
                Say(51263, 3), Fight(ChosenTroops, 4), Say(51266, 5), Say(51267, 12), Say(51273, 5), Say(51274, 10),
                Fight(ChosenTroops, 5), Say(51279, 4), Say(51280, 6), Say(51282, 8), Say(51285, 12), Say(51291, 15),
                Say(51298, 6), Say(51299, 5), Say(51300, 12), Say(51305, 6), Say(51308, 6), Say(51309, 4), Say(51310, 8),
                Say(51311, 10), Say(51315, 4), Say(51316, 4)),
        },

        // M20 Razor's Edge (507): Serkan's Amazon position, Mason the lone survivor, Mendraxus and the Necronus.
        [507] = new()
        {
            [3] = SeqThenBoss(Say(50659, 15), Fight(ChosenTroops, 5), Say(50671, 4), Wait(4), Say(50674, 20)),
        },

        // M22 Homecoming (1045): the ARES facility in the Amazon, the recruits in the training yard and the gas boss.
        [1045] = new()
        {
            [3] = SeqThenBoss(
                Say(55426, 5), Say(55427, 20), Say(55433, 15), Fight(ChosenTroops, 5), Say(55449, 10), Say(55466, 10),
                Say(55468, 10), Fight(ChosenTroops, 6), Say(55472, 10), Fight(ChosenTroops, 5), Say(55476, 15), Say(55488, 15),
                Say(55490, 8)),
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
