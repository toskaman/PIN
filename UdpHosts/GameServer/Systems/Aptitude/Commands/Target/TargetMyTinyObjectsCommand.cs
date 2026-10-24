using System.Linq;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Target;

public class TargetMyTinyObjectsCommand : Command, ICommand
{
    private TargetMyTinyObjectsCommandDef Params;

    public TargetMyTinyObjectsCommand(TargetMyTinyObjectsCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var character = context.Self as CharacterEntity ?? context.Initiator as CharacterEntity ?? context.Self?.Owner as CharacterEntity;
        if (character == null)
        {
            Logger.Warning("{Command} {CommandId} fails because Self/Initiator is not a Character.", nameof(TargetMyTinyObjectsCommand), Params.Id);
            result.SetFail();
            return;
        }

        context.FormerTargets = new AptitudeTargets(context.Targets);

        foreach (var tiny in character.OwnedTinyObjects)
        {
            if (!context.Targets.Contains(tiny))
            {
                context.Targets.Push(tiny);
            }
        }

        result.SetPass();
    }

    public override void Reset(Context context)
    {
        return;
    }
}