using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Requirement;

/// <summary>
/// AUDIT: implemented. Passes when the damage type of the initiator's active weapon (SetWeaponDamageType override,
/// else the weapon item's DisplayDamageType) equals Damagetype (inverted with Negate). Used by elemental weapon mods
/// to pick the elemental status effect applied on hit.
/// </summary>
public class RequireDamageTypeCommand : Command, ICommand
{
    private RequireDamageTypeCommandDef Params;

    public RequireDamageTypeCommand(RequireDamageTypeCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var who = context.Initiator as global::GameServer.Entities.Character.CharacterEntity
                  ?? context.Self as global::GameServer.Entities.Character.CharacterEntity;
        bool match = who != null && who.GetActiveWeaponDamageType() == Params.Damagetype;
        if (Params.Negate != 0 ? !match : match)
        {
            result.SetPass();
        }
        else
        {
            result.SetFail();
        }
    }
}
