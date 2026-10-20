using System.Collections.Concurrent;
using System.Collections.Generic;
using AeroMessages.GSS.Generic;

namespace GameServer.Systems.Missions;

/// <summary>
/// Round 24: the retail mission voice-over. The client ships every mission's dialogue chains (dbdialogdata::DialogScript,
/// research/MISSION_DIALOG_CHAINS.md); retail played them with PlayDialogScriptMessage (capture 2016-11-15, Unk1 = []).
/// The SDB does not say which chain belongs to which objective, so the mapping below follows the chains' own text.
/// </summary>
public partial class MissionService
{
    /// <summary>mission → objective order → dialogue chains played when that objective becomes current.</summary>
    internal static readonly Dictionary<uint, Dictionary<uint, uint[]>> StageDialogs = new()
    {
        [817] = new() { [0] = [40069] },   // Aero: WARCOM personnel at the loading docks, see Draper
        [810] = new() { [0] = [42034] },   // Bathsheba asks for the Epsilon datavault, see Mullen
        [495] = new() { [0] = [43809] },   // Fuller: distress call from a dropship crashed in Blackwater, see Draper in Copa
        [742] = new() { [0] = [41525] },   // Fuller: Chosen near the Melding curtain, report to Harrelson
        [751] = new() { [0] = [45933], [2] = [45943] }, // Kara's favor, the slow evacuation
        [743] = new() { [1] = [46042], [14] = [41860] }, // Fuller: assault on the Chosen base; Repulsor Bravo lost
        [747] = new() { [1] = [45909] },   // Black Hills Gang distress call
        // Round 25: briefings of the remaining story instances (see MissionService.Sequences.cs for the chain ranges).
        [836] = new() { [1] = [42140], [10] = [40362], [11] = [40368] }, // Harrelson: transport; mag-lift shortcut; Agrievan and the Executioner
        [838] = new() { [2] = [42164] },   // Aero asks Nutretic for a vehicle to the safe house
        [497] = new() { [1] = [46807] },   // Fuller: Hamerkop ADX under Razorwind attack
        [506] = new() { [2] = [46372] },   // Fuller: the Razorwind facility in Antarctica
        [862] = new() { [1] = [47805], [2] = [47811] }, // Fuller: Agrievan's mine; Finch's transport to the Faulkner
        [491] = new() { [1] = [46885], [2] = [46894] }, // Mason: Cognac's silent crystite mine; Cognac's representative
        [863] = new() { [1] = [50738] },   // Fuller ambushed at WARCOM, Bruce waits in Dredge
        [502] = new() { [1] = [47931], [2] = [47933] }, // Fuller: FOB Zephyr staging point; Oilspill straps in
        [1010] = new() { [1] = [51129] },  // Nostromo: the arcfolder portal in Devil's Tusk, Captain Dunai's transport
        [507] = new() { [1] = [50589] },   // Fuller: Mason's team gone dark near Serkan in the Amazon
        [1045] = new() { [2] = [55420] },  // Fong's emergency transmission from the Amazon ARES facility
    };

    /// <summary>mission → dialogue chains played when the mission completes (outro).</summary>
    internal static readonly Dictionary<uint, uint[]> CompletionDialogs = new()
    {
        [817] = [40105, 40111],        // Falcon 3 reinforcements, Bathsheba/Kara thanks
        [495] = [43817],               // Aero debriefs Fuller: Oilspill and Rivers extracted, a Darkslip was sent
        [815] = [40747, 40750, 40756], // datavault handed to Fuller, Serkan transmission
        [751] = [45974],               // Sparrow II lifts off, the target list
        [743] = [41875],               // "Razorwind"
        [747] = [42336],               // Sparrow cargo line for the prisoner
        [836] = [42159],               // Thump Dump secure, Kara with Bathsheba
        [838] = [42277],               // Bathsheba taken, Fuller and Kara
        [506] = [46578],               // out of the blast, everyone accounted for
        [862] = [47921],               // Kara requests extraction: too late for Mitra
        [491] = [49604],               // the Chosen elite's last words
        [502] = [48101],               // FOB Zephyr secure, report to Nostromo
        [1010] = [51319],              // the portal is obliterated
        [507] = [50687],               // Mendraxus withdraws after the Necronus
        [1045] = [55494, 55500],       // Fong found; Fuller's last order
    };

    private readonly ConcurrentDictionary<(ulong Player, uint Mission, uint Order), bool> _playedStageDialogs = new();

    internal void PlayStageDialogs(INetworkPlayer player, uint missionId, uint order)
    {
        if (StageDialogs.TryGetValue(missionId, out var stages) && stages.TryGetValue(order, out var ids) &&
            _playedStageDialogs.TryAdd((player.PlayerId, missionId, order), true))
        {
            SendDialogScripts(player, ids);
        }
    }

    internal static void PlayCompletionDialogs(INetworkPlayer player, uint missionId)
    {
        if (CompletionDialogs.TryGetValue(missionId, out var ids))
        {
            SendDialogScripts(player, ids);
        }
    }

    private static void SendDialogScripts(INetworkPlayer player, uint[] ids)
    {
        if (player?.CharacterEntity == null || player.NetChannels == null ||
            !player.NetChannels.TryGetValue(ChannelType.ReliableGss, out var channel))
        {
            return;
        }

        foreach (var id in ids)
        {
            channel.SendMessage(new PlayDialogScriptMessage { DialogId = id, Unk1 = [] }, player.CharacterEntity.EntityId);
        }
    }
}
