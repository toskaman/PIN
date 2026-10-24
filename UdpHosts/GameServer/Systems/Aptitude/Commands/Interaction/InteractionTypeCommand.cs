using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Interaction;

public class InteractionTypeCommand : Command, ICommand
{
    private InteractionTypeCommandDef Params;

    public InteractionTypeCommand(InteractionTypeCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var character = context.Self as CharacterEntity;
        var interactionTarget = character?.InteractionTarget ?? character?.LastInteractionTarget;
        if (character == null || interactionTarget == null)
        {
            Logger.Warning("{Command} {CommandId} Called with bad state. Self {Self}, InteractionTarget null", nameof(InteractionTypeCommand), Id, context.Self);
            result.SetFail(StatusCode.PINError);
            return;
        }

        var source = character;
        var target = (BaseEntity)interactionTarget;
        var targetType = (InteractionType)target.GetInteractionType();
        var paramsType = (InteractionType)Params.Type;

        Logger.Debug("{Command} {CommandId} Compared {TargetType} with {ParamsType}", nameof(InteractionTypeCommand), Params.Id, targetType, paramsType);

        if (targetType == paramsType)
        {
            result.SetPass(StatusCode.None);
        }
        else
        {
            result.SetFail(StatusCode.Status1);
        }

        return;
    }
}