using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

public class MindControlCommand : Command, ICommand
{
    private MindControlCommandDef Params;

    public MindControlCommand(MindControlCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.Self is Entities.Character.CharacterEntity { IsPlayerControlled: false } npc
            && context.Initiator is Entities.BaseEntity initEnt)
        {
            var hostility = npc.HostilityInfo;
            hostility.FactionId = initEnt.HostilityInfo.FactionId;
            npc.SetHostilityInfo(hostility);
        }

        result.SetPass();
    }
}