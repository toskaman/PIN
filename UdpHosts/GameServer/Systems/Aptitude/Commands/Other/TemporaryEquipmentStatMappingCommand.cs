using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: implemented as a documented no-op (maps stats onto the temporary equipment above; no server data).
/// </summary>
public class TemporaryEquipmentStatMappingCommand : Command, ICommand
{
    private TemporaryEquipmentStatMappingCommandDef Params;

    public TemporaryEquipmentStatMappingCommand(TemporaryEquipmentStatMappingCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        result.SetPass();
    }
}
