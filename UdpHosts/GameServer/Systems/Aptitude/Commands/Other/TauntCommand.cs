using GameServer.StaticDB.Records.customdata;
using System.Linq;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: taunts: every NPC target switches its combat target to the initiator (weapon-ammo 37073: TargetHostiles → Taunt → apply effect).
/// </summary>
public class TauntCommand : Command, ICommand
{
    private TauntCommandDef Params;

    public TauntCommand(TauntCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.Initiator is { } taunter)
        {
            foreach (var t in context.Targets)
            {
                if (t is global::GameServer.Entities.Character.CharacterEntity { IsPlayerControlled: false } npc)
                {
                    context.Shard.AI?.ForceTarget(npc.EntityId, taunter.EntityId);
                }
            }
        }

        result.SetPass();
    }
}
