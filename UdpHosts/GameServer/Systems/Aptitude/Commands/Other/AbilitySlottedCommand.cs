using GameServer.StaticDB.Records.customdata;
using System.Linq;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: duration check of toggle/slot effects ("Sniper Rifle", "Unbreakable"): passes while the character is alive; the effect is removed on loadout change by the passive refresh (PassiveExecutionIds).
/// </summary>
public class AbilitySlottedCommand : Command, ICommand
{
    private AbilitySlottedCommandDef Params;

    public AbilitySlottedCommand(AbilitySlottedCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.Self is global::GameServer.Entities.Character.CharacterEntity c && c.IsDeadOrIncapacitated)
        {
            result.SetFail();
            return;
        }

        result.SetPass();
    }
}
