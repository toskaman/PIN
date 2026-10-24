using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

public class ReviveCommand : Command, ICommand
{
    private ReviveCommandDef Params;

    public ReviveCommand(ReviveCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        bool revivedAny = false;
        if (context.Targets != null)
        {
            foreach (var target in context.Targets)
            {
                if (target is Entities.Character.CharacterEntity charEntity && charEntity.CurrentHealth <= 0)
                {
                    charEntity.SetCurrentHealth(charEntity.MaxHealth.Value);
                    
                    // Knockdown recovery
                    if (charEntity.MovementStateContainer.Movestate == Entities.Character.Movestate.Knockdown ||
                        charEntity.MovementStateContainer.Movestate == Entities.Character.Movestate.KnockdownFalling)
                    {
                        charEntity.MovementStateContainer.Movestate = Entities.Character.Movestate.Standing;
                    }
                    
                    revivedAny = true;
                }
            }
        }
        
        if (revivedAny)
        {
            result.SetPass();
        }
        else
        {
            result.SetFail();
        }
    }
}