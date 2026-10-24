using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: implemented as a documented no-op (modifies an item attribute for the effect duration; no server parameters).
/// </summary>
public class ItemAttributeModifierCommand : Command, ICommand
{
    private ItemAttributeModifierCommandDef Params;

    public ItemAttributeModifierCommand(ItemAttributeModifierCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        result.SetPass();
    }
}
