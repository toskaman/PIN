using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Damage;

/// <summary>
/// AUDIT: implemented (no server parameters). Registers a damage/healing bonus on Self; what the register holds is
/// told by the item stat loaded just before (core passive: Bonus Ability/Weapon Damage, Bonus Healing/Repairing
/// Dealt). The retail per-type/per-target filters of this command are server data that was never released, so the
/// bonus applies to all damage of that kind.
/// </summary>
public class ModifyDamageByTargetHealthCommand : Command, ICommand
{
    private ModifyDamageByTargetHealthCommandDef Params;

    public ModifyDamageByTargetHealthCommand(ModifyDamageByTargetHealthCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.Self is global::GameServer.Entities.Character.CharacterEntity c && context.LastItemStat != 0)
        {
            string statName = context.LastItemStat != 0 ? (global::GameServer.StaticDB.SDBInterface.GetAttributeDefinition(context.LastItemStat)?.Name ?? string.Empty) : string.Empty;
            string kind = statName.Contains("Weapon", System.StringComparison.OrdinalIgnoreCase) ? "weapon"
                : statName.Contains("Heal", System.StringComparison.OrdinalIgnoreCase) ? "healing"
                : statName.Contains("Repair", System.StringComparison.OrdinalIgnoreCase) ? "repair"
                : "ability";
            float value = float.IsNaN(context.Register) ? 0f : context.Register;
            c.DamageBonuses[(kind, Params.Id)] = value;
        }

        result.SetPass();
    }
}
