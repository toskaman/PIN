using GameServer.Entities.Character;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Requirement;

/// <summary>
/// AUDIT: implemented. Passes when the acting character's equipped items provide the attribute (non-zero), which is
/// how the SDB gates optional ability upgrades ("if this module/perk is equipped, also do X").
/// </summary>
public class RequireItemAttributeCommand : Command, ICommand
{
    private RequireItemAttributeCommandDef Params;

    public RequireItemAttributeCommand(RequireItemAttributeCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var character = context.Self as CharacterEntity ?? context.Initiator as CharacterEntity ?? context.Self?.Owner;
        float value = character?.GetItemAttribute((ushort)Params.AttributeId) ?? 0f;
        if (value != 0f)
        {
            result.SetPass();
        }
        else
        {
            result.SetFail();
        }
    }
}
