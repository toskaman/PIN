using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Hostility;

/// <summary>
/// AUDIT: implemented (no server parameters; inferred from Decoy / Turret Mode / SIN Scrambler chains). The NPC
/// targets stop attacking the initiator (drop it as their combat target).
/// </summary>
public class ModifyHostilityCommand : Command, ICommand
{
    private ModifyHostilityCommandDef Params;

    public ModifyHostilityCommand(ModifyHostilityCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var initiator = context.Initiator;
        foreach (var t in context.Targets)
        {
            if (t is global::GameServer.Entities.Character.CharacterEntity { IsPlayerControlled: false } npc && initiator != null)
            {
                context.Shard.AI?.DropTarget(npc.EntityId, initiator.EntityId);
            }
        }

        result.SetPass();
    }
}
