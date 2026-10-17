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
        [742] = new() { [0] = [41525] },   // Fuller: Chosen near the Melding curtain, report to Harrelson
        [751] = new() { [0] = [45933], [2] = [45943] }, // Kara's favor, the slow evacuation
        [743] = new() { [1] = [46042], [14] = [41860] }, // Fuller: assault on the Chosen base; Repulsor Bravo lost
        [747] = new() { [1] = [45909] },   // Black Hills Gang distress call
    };

    /// <summary>mission → dialogue chains played when the mission completes (outro).</summary>
    internal static readonly Dictionary<uint, uint[]> CompletionDialogs = new()
    {
        [817] = [40105, 40111],        // Falcon 3 reinforcements, Bathsheba/Kara thanks
        [815] = [40747, 40750, 40756], // datavault handed to Fuller, Serkan transmission
        [751] = [45974],               // Sparrow II lifts off, the target list
        [743] = [41875],               // "Razorwind"
        [747] = [42336],               // Sparrow cargo line for the prisoner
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
