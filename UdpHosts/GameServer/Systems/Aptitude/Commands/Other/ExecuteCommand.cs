using GameServer.StaticDB.Records.customdata;
using System.Linq;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: finishes off downed characters: the targets (else Self) that are incapacitated die (TargetByCharacterState Incapacitated → Execute; Feral Devour).
/// </summary>
public class ExecuteCommand : Command, ICommand
{
    private ExecuteCommandDef Params;

    public ExecuteCommand(ExecuteCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var list = context.Targets.Any() ? context.Targets.ToList() : new System.Collections.Generic.List<IAptitudeTarget> { context.Self };
        foreach (var t in list)
        {
            if (t is global::GameServer.Entities.Character.CharacterEntity c && c.CharacterStatus == AeroMessages.GSS.Character.CharacterStateData.CharacterStatus.Incapacitated)
            {
                context.Shard.CharacterLifecycle?.ForceDeath(c);
            }
        }

        result.SetPass();
    }
}
