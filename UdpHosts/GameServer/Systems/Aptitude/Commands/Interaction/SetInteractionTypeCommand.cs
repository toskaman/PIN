using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Interaction;

public class SetInteractionTypeCommand : Command, ICommand
{
    private SetInteractionTypeCommandDef Params;

    public SetInteractionTypeCommand(SetInteractionTypeCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (Params?.Type is > 0)
        {
            if (context.Targets.Count > 0)
            {
                foreach (var t in context.Targets)
                {
                    if (t is Entities.BaseEntity baseEnt)
                    {
                        baseEnt.Interaction ??= new Entities.InteractionComponent();
                        baseEnt.Interaction.Type = (InteractionType)Params.Type;
                    }
                }
            }
            else if (context.Self is Entities.BaseEntity selfEnt)
            {
                selfEnt.Interaction ??= new Entities.InteractionComponent();
                selfEnt.Interaction.Type = (InteractionType)Params.Type;
            }
        }

        result.SetPass();
    }
}