using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.NPC;

/// <summary>
/// AUDIT: the chain's NPC self despawns (retail ability 24, whose root chain is only NPCDespawn). The command has no
/// parameters that matter here. Players are never removed; the command then only passes.
/// </summary>
public class NPCDespawnCommand : Command, ICommand
{
    private NPCDespawnCommandDef Params;

    public NPCDespawnCommand(NPCDespawnCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.Self is CharacterEntity { IsPlayerControlled: false } npc && context.Shard?.EntityMan != null)
        {
            context.Shard.EntityMan.Remove(npc);
        }

        result.SetPass();
    }
}
