using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Requirement;

/// <summary>
/// AUDIT: implemented. Passes when the weapon Self currently holds uses the given weapon template (weapon type).
/// </summary>
public class RequireWeaponTemplateCommand : Command, ICommand
{
    private RequireWeaponTemplateCommandDef Params;

    public RequireWeaponTemplateCommand(RequireWeaponTemplateCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        bool ok = false;
        if (context.Self is global::GameServer.Entities.Character.CharacterEntity c)
        {
            var details = c.GetActiveWeaponDetails();
            uint itemId = details?.WeaponId ?? 0;
            var weapons = itemId != 0 ? global::GameServer.StaticDB.SDBInterface.GetWeapon(itemId) : null;
            ok = Params.WeaponTemplateId == 0 ? details != null : weapons?.WeaponTypeId == Params.WeaponTemplateId;
        }

        if (Params.Negate != 0)
        {
            ok = !ok;
        }
        if (ok)
        {
            result.SetPass();
        }
        else
        {
            result.SetFail();
        }
    }
}
