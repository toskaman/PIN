using System;
using System.Threading.Tasks;
using AeroMessages.GSS.Character;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

public class AwardRedBeansCommand : Command, ICommand
{
    private AwardRedBeansCommandDef Params;

    public AwardRedBeansCommand(AwardRedBeansCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var target = context.Self;

        if (target is CharacterEntity character && (character.IsPlayerControlled || character.Character_BaseController != null))
        {
            if (character.Character_BaseController != null)
            {
                uint newBeans = character.RedBeans + Params.Amount;
                character.SetRedBeans(newBeans);

                // saved through the autosave so the external-change merge does not apply the award twice
                if (character.Player is INetworkPlayer netPlayer)
                {
                    Task.Run(() => Systems.Persistence.InventoryAutosave.SaveNow(netPlayer));
                }
            }
        }
        else
        {
            Logger.Warning("{Command} {CommandId} fails because self is not a character.", nameof(AwardRedBeansCommand), Params.Id);
            result.SetFail();
            return;
        }

        result.SetPass();
    }

    public override void Reset(Context context)
    {
    }
}