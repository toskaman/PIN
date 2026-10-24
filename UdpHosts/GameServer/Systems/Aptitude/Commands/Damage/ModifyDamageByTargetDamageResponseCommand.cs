using System.Linq;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Damage;

public class ModifyDamageByTargetDamageResponseCommand : Command, ICommand
{
    private readonly ModifyDamageByTargetDamageResponseCommandDef Params;

    public ModifyDamageByTargetDamageResponseCommand(ModifyDamageByTargetDamageResponseCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var target = context.Targets.FirstOrDefault() ?? context.Self;
        if (target is CharacterEntity character)
        {
            byte respId = character.GetDamageResponseId();
            float mult = SDBInterface.GetDamageMitigationMultiplier(respId, 0);
            context.Register *= mult;
        }

        result.SetPass();
    }
}