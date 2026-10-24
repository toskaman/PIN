using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Hostility;

/// <summary>
/// AUDIT: reconstructed from chain context (server params were never released). Used only by SIN Scrambler
/// (34681 / 39874): "causes the target to appear as an enemy to its allies, and be able to be damaged by them".
/// Runs in the status effect APPLY chain with Self = the hit NPC; while the effect is active the NPC is flagged
/// as hacked and AIEngine lets its allies acquire and keep it as a target. Players are never flagged.
/// </summary>
public class HostilityHackCommand : Command, ICommand
{
    private HostilityHackCommandDef Params;

    public HostilityHackCommand(HostilityHackCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.Self is global::GameServer.Entities.Character.CharacterEntity { IsPlayerControlled: false } npc
            && context.ExecutionHint == ExecutionHint.ApplyEffect)
        {
            npc.HostilityHackCount++;
            context.Actives[this] = new HackContext();
        }

        result.SetPass();
    }

    public void OnRemove(Context context, ICommandActiveContext activeCommandContext)
    {
        if (activeCommandContext is HackContext && context.Self is global::GameServer.Entities.Character.CharacterEntity npc && npc.HostilityHackCount > 0)
        {
            npc.HostilityHackCount--;
        }
    }

    private sealed class HackContext : ICommandActiveContext
    {
    }
}
