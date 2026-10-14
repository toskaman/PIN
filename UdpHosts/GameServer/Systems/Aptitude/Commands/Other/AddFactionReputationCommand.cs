using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: implemented. faction_id comes from aptgss_AddFactionReputationCommandDef.json (Kisuton 11, ...); the amount
/// there is 0 (not published), so the retail value printed on the items is used: "On Use: Grants 500 reputation points"
/// (141026 Kisuton Commendation, 141027 Astrek Acclaim of Excellence, 141028 Order of Merit Omnidyne-M).
/// </summary>
public class AddFactionReputationCommand : Command, ICommand
{
    public const int ItemDescriptionAmount = 500;

    private AddFactionReputationCommandDef Params;

    public AddFactionReputationCommand(AddFactionReputationCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (Params.FactionId == 0)
        {
            result.SetPass();
            return;
        }

        int amount = Params.Amount != 0 ? (int)Params.Amount : ItemDescriptionAmount;
        if ((context.Self as CharacterEntity ?? context.Initiator as CharacterEntity) is { IsPlayerControlled: true } character)
        {
            character.AddFactionReputation(Params.FactionId, amount);
        }

        result.SetPass();
    }
}
