using AeroMessages.Matrix;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata;
using GameServer.Test;

namespace GameServer.Systems.Aptitude.Commands.Impact;

public class TeleportInstanceCommand : Command, ICommand
{
    private TeleportInstanceCommandDef Params;

    public TeleportInstanceCommand(TeleportInstanceCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (Params.ZoneId == 0)
        {
            result.SetPass();
            return;
        }

        if (!DataUtils.IsPlayableZone(Params.ZoneId))
        {
            result.SetFail();
            return;
        }

        foreach (var target in context.Targets)
        {
            if (target is not CharacterEntity { Player: NetworkPlayer networkPlayer })
            {
                continue;
            }

            NetworkPlayer.BeginExitZone(networkPlayer);

            networkPlayer.EnterZone(DataUtils.GetZone(Params.ZoneId));
        }

        result.SetPass();
        return;
    }
}
