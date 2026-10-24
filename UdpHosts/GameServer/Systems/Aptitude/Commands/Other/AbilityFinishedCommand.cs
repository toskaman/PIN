using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: implemented (no server parameters). Marks the end of a (NPC) ability sequence. The server keeps no
/// "ability in progress" state that needs clearing, so it only passes.
/// </summary>
public class AbilityFinishedCommand : Command, ICommand
{
    private AbilityFinishedCommandDef Params;

    public AbilityFinishedCommand(AbilityFinishedCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        result.SetPass();
    }
}
