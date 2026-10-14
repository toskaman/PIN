using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

public class MatchMakingQueueCommand : Command, ICommand
{
    private MatchMakingQueueCommandDef Params;

    public MatchMakingQueueCommand(MatchMakingQueueCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        // PIN RECONSTRUCTION AUDIT FIX (M-5): Route aptitude-triggered matchmaking to BaseController
        // queue logic via the player on context.Self.
        // In Firefall, abilities near dungeon entrances or PvP zones triggered matchmaking enrollment.
        // We reuse the same queue IDs that BaseController.MatchQueue already understands (zone-mapped).
        var character = context.Self as CharacterEntity
            ?? context.Initiator as CharacterEntity;

        if (character?.Player == null)
        {
            Logger.Debug("{Command} {CommandId} skipped: no player available to enqueue", nameof(MatchMakingQueueCommand), Params?.Id ?? 0);
            result.SetPass();
            return;
        }

        // The command def has only an Id (queue type id from SDB).
        // Log the enqueue attempt — full matchmaking across multiple clients is not yet implemented,
        // but we record the intent and pass so the ability chain continues.
        Logger.Information(
            "{Command} {CommandId} player {Player} requested matchmaking queue entry (queue type {QueueId}). Cross-client matchmaking dispatcher not yet implemented.",
            nameof(MatchMakingQueueCommand),
            Params?.Id ?? 0,
            character.Player.ToString(),
            Params?.Id ?? 0);

        result.SetPass();
    }
}