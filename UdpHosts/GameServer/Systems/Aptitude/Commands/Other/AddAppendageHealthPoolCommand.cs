using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: implemented (no server parameters). Grants Self an absorb pool equal to the register (Bulwark,
/// shield abilities) as bonus shields, removed again when the owning effect ends.
/// </summary>
public class AddAppendageHealthPoolCommand : Command, ICommand
{
    private AddAppendageHealthPoolCommandDef Params;

    public AddAppendageHealthPoolCommand(AddAppendageHealthPoolCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.Self is global::GameServer.Entities.Character.CharacterEntity c && !float.IsNaN(context.Register) && context.Register > 0f)
        {
            int amount = (int)System.MathF.Round(context.Register);
            c.AddBonusShields(amount);
            context.Actives[this] = new PoolContext { Amount = amount };
        }

        result.SetPass();
    }

    public void OnRemove(Context context, ICommandActiveContext activeCommandContext)
    {
        if (activeCommandContext is PoolContext p && context.Self is global::GameServer.Entities.Character.CharacterEntity c)
        {
            c.AddBonusShields(-p.Amount);
        }
    }

    private sealed class PoolContext : ICommandActiveContext
    {
        public int Amount { get; set; }
    }
}
