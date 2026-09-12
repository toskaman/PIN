using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Duration;

public class BattleFrameDurationCommand : Command, ICommand
{
    private readonly BattleFrameDurationCommandDef Params;

    public BattleFrameDurationCommand(BattleFrameDurationCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var target = context.Initiator ?? context.Self;
        var passed = false;

        if (target is CharacterEntity character)
        {
            uint chassisId = character.CurrentLoadout?.ChassisID ?? 0;
            if (chassisId != 0)
            {
                var battleframe = SDBInterface.GetBattleframe(chassisId);
                if (battleframe != null)
                {
                    passed = Params.Classtype == 0 || battleframe.Archtype == Params.Classtype;
                }
            }
            else
            {
                passed = Params.Classtype == 0;
            }
        }

        if (Params.Negate == 1)
        {
            passed = !passed;
        }

        if (passed)
        {
            result.SetPass();
        }
        else
        {
            result.SetFail();
        }

        return;
    }
}
