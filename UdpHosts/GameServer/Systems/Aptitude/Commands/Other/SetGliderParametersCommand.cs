using AeroMessages.GSS.Character.Controller;
using GameServer.Entities.Character;
using GameServer.Forensics;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

public class SetGliderParametersCommand : Command, ICommand
{
    private SetGliderParametersCommandDef Params;

    public SetGliderParametersCommand(SetGliderParametersCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var target = context.Self is CharacterEntity sc
            ? sc
            : (context.Initiator as CharacterEntity ?? (context.Targets.Count > 0 && context.Targets.Peek() is CharacterEntity tc ? tc : null));

        if (target is CharacterEntity character)
        {
            uint profileId = Params.Value != null && (uint)Params.Value > 0 ? (uint)Params.Value : 4;
            character.SetGliderProfileId(profileId);
            character.SetPermissionFlag(PermissionFlagsData.CharacterPermissionFlags.glider, true);
            character.SetPermissionFlag(PermissionFlagsData.CharacterPermissionFlags.glider_hud, true);
            character.SetPermissionFlag(PermissionFlagsData.CharacterPermissionFlags.movement, true);
            if (context.Shard != null)
            {
                character.GliderActivationTime = context.Shard.CurrentTimeLong;
                ForensicInstrumentor.OnGliderLaunch(character, context.Shard);
            }
        }

        result.SetPass();
        return;
    }

    public override void Reset(Context context)
    {
        var target = context.Self is CharacterEntity sc
            ? sc
            : (context.Initiator as CharacterEntity ?? (context.Targets.Count > 0 && context.Targets.Peek() is CharacterEntity tc ? tc : null));
        if (target is CharacterEntity character)
        {
            character.SetGliderProfileId(0);
            character.SetPermissionFlag(PermissionFlagsData.CharacterPermissionFlags.glider, false);
            character.SetPermissionFlag(PermissionFlagsData.CharacterPermissionFlags.glider_hud, false);
            character.SetPermissionFlag(PermissionFlagsData.CharacterPermissionFlags.jetpack, true);
            character.SetPermissionFlag(PermissionFlagsData.CharacterPermissionFlags.movement, true);
            character.GliderActivationTime = 0;
        }
    }
}