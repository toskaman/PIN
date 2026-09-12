using GameServer.Entities.Character;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Target;

public class TargetSquadmatesCommand : Command, ICommand
{
    private readonly TargetSquadmatesCommandDef Params;

    public TargetSquadmatesCommand(TargetSquadmatesCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var source = (context.Initiator ?? context.Self) as CharacterEntity;
        if (source == null || source.SquadId == 0)
        {
            if (Params.FailNone == 1)
            {
                result.SetFail();
            }
            else
            {
                result.SetPass();
            }

            return;
        }

        context.FormerTargets = new AptitudeTargets(context.Targets);
        var foundCount = 0;

        if (Params.Filter == 1)
        {
            var filteredTargets = new AptitudeTargets();
            foreach (var target in context.FormerTargets)
            {
                if (target is CharacterEntity character && character.SquadId == source.SquadId)
                {
                    filteredTargets.Push(character);
                    foundCount++;
                }
            }

            context.Targets = filteredTargets;
        }
        else
        {
            foreach (var pair in context.Shard.Entities)
            {
                if (pair.Value is CharacterEntity character && character.SquadId == source.SquadId)
                {
                    context.Targets.Push(character);
                    foundCount++;
                }
            }
        }

        if (foundCount == 0 && Params.FailNone == 1)
        {
            result.SetFail();
            return;
        }

        result.SetPass();
        return;
    }

    public override void Reset(Context context)
    {
        return;
    }
}
