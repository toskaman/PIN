using GameServer.StaticDB.Records.customdata;
using System.Linq;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: documented pass: item durability damage in an unspecified slot (server-only parameters not published).
/// </summary>
public class DamageItemSlotCommand : Command, ICommand
{
    private DamageItemSlotCommandDef Params;

    public DamageItemSlotCommand(DamageItemSlotCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        result.SetPass();
    }
}
