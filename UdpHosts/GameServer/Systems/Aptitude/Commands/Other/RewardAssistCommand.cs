using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: implemented as a documented no-op: credits the targets' damage/heal assist to the initiator for XP; the
/// server has no assist-XP system, so it only passes.
/// </summary>
public class RewardAssistCommand : Command, ICommand
{
    private RewardAssistCommandDef Params;

    public RewardAssistCommand(RewardAssistCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        result.SetPass();
    }
}
