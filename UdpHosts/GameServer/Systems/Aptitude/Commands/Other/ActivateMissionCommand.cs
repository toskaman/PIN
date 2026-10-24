using System.Linq;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

public class ActivateMissionCommand : Command, ICommand
{
    private ActivateMissionCommandDef Params;

    public ActivateMissionCommand(ActivateMissionCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        uint missionId = Params?.GetMissionId() ?? 0;
        if (missionId == 0 || context?.Shard?.Missions == null)
        {
            return;
        }

        INetworkPlayer player = null;
        if (context.Targets != null && context.Targets.Count > 0)
        {
            var firstTarget = context.Targets.FirstOrDefault();
            if (firstTarget is CharacterEntity charEntity && charEntity.Player != null)
            {
                player = charEntity.Player;
            }
        }

        if (player == null && context.Initiator is CharacterEntity initChar)
        {
            player = initChar.Player;
        }

        if (player != null)
        {
            context.Shard.Missions.ActivateMission(player, missionId);
        }
    }
}