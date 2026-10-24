using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Unlock;

public class UnlockTitlesCommand : Command, ICommand
{
    private UnlockTitlesCommandDef Params;

    public UnlockTitlesCommand(UnlockTitlesCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (Params.TitleId == 0)
        {
            result.SetPass();
            return;
        }

        if (context.Self is CharacterEntity character)
        {
            var info = character.StaticInfo;
            info.TitleId = (ushort)Params.TitleId;
            character.SetStaticInfo(info);

            Logger.Information("UnlockTitlesCommand: Character {EntityId} unlocked/equipped TitleId {TitleId}", character.EntityId, Params.TitleId);
        }

        result.SetPass();
        return;
    }

    public override void Reset(Context context)
    {
        return;
    }
}