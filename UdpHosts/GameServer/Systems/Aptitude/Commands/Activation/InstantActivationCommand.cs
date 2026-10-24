using GameServer.Entities.Character;
using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Activation;

public class InstantActivationCommand : Command, ICommand
{
    private InstantActivationCommandDef Params;

    public InstantActivationCommand(InstantActivationCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        context.ActivationCommitted = true;

        if (context.Self is CharacterEntity character)
        {
            // AUDIT FIX: cooldowns are resolved with their regop (most player abilities author "1000 ms x register"
            // where the register holds the item-stat cooldown in seconds), and category/global cooldowns are stored.
            uint local = AbilityCooldownHelper.Resolve(context, Params.LocalCooldown, Params.DurationRegop);
            uint category = AbilityCooldownHelper.Resolve(context, Params.CategoryCooldown, Params.DurationRegop);
            AbilityCooldownHelper.Apply(context, character, context.AbilityId, local, Params.Category, category, Params.GlobalCooldown);
            AbilitySystem.SendAbilityActivated(context, character);
        }

        result.SetPass();
    }
}
