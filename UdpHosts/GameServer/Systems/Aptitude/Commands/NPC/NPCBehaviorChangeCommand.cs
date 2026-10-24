using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.NPC;

/// <summary>
/// AUDIT: documented pass: switches an NPC/turret behaviour profile (server-only parameter not published); the AI keeps its current profile.
/// </summary>
public class NPCBehaviorChangeCommand : Command, ICommand
{
    private NPCBehaviorChangeCommandDef Params;

    public NPCBehaviorChangeCommand(NPCBehaviorChangeCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        result.SetPass();
    }
}
