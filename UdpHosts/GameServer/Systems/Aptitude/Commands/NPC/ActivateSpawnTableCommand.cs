using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.NPC;

public class ActivateSpawnTableCommand : Command, ICommand
{
    private ActivateSpawnTableCommandDef Params;

    public ActivateSpawnTableCommand(ActivateSpawnTableCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        Logger.Debug("ActivateSpawnTable {CommandId} executed on {Self}", Id, context.Self);
        result.SetPass();
    }
}