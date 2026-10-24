using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

public class AddLootTableCommand : Command, ICommand
{
    private AddLootTableCommandDef Params;

    public AddLootTableCommand(AddLootTableCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (Params.Id == 0)
        {
            return;
        }

        foreach (var target in context.Targets)
        {
            if (target is CharacterEntity character)
            {
                character.ExtraLootTables.Add(Params.Id);
            }
        }
    }
}