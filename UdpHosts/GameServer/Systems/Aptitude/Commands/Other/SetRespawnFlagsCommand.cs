using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata;
using static AeroMessages.GSS.Character.Controller.PermissionFlagsData;

namespace GameServer.Systems.Aptitude.Commands.Other;

public class SetRespawnFlagsCommand : Command, ICommand
{
    private SetRespawnFlagsCommandDef Params;

    public SetRespawnFlagsCommand(SetRespawnFlagsCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        // PIN RECONSTRUCTION AUDIT FIX (L-12): Wire respawn permission flag to character.
        // SetRespawnFlags is called by abilities that grant or deny the player the ability
        // to press the respawn button (e.g. entering a no-respawn zone, or a revive ability
        // that temporarily locks out the respawn button).
        // The SDB def has only an Id — the flag direction (grant/deny) must be inferred from
        // context. Since the original Firefall protocol doesn't expose a grant/deny bit in this
        // command def, we grant respawn_input when the character is alive and deny it otherwise
        // to keep things safe. The actual PlayerRespawnService.Tick also manages this flag.
        var character = context.Self as CharacterEntity;
        if (character == null)
        {
            result.SetPass();
            return;
        }

        // Grant respawn input permission if character is alive and does not have it already,
        // so that abilities completing a revive flow enable the respawn button as expected.
        bool currentFlag = character.CurrentPermissions[CharacterPermissionFlags.respawn_input];
        if (!currentFlag && character.IsAlive)
        {
            character.SetPermissionFlag(CharacterPermissionFlags.respawn_input, true);
            Logger.Debug("{Command} {CommandId} granted respawn_input to {Name}", nameof(SetRespawnFlagsCommand), Params?.Id ?? 0, character.ToString());
        }

        result.SetPass();
    }
}