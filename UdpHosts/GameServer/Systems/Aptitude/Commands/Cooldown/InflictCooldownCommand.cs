using GameServer.Entities.Character;
using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Cooldown;

public class InflictCooldownCommand : Command, ICommand
{
    private readonly InflictCooldownCommandDef Params;

    public InflictCooldownCommand(InflictCooldownCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        // AUDIT FIX: MainSlot=1 means "the ability this chain belongs to" (every def in the SDB sets it), not HUD slot 1.
        // The cooldown is now also stored server-side (it was only written to a HUD prop before) with category/global.
        if (context.Self is CharacterEntity character)
        {
            uint local = AbilityCooldownHelper.Resolve(context, Params.LocalCooldown, Params.DurationRegop);
            uint category = AbilityCooldownHelper.Resolve(context, Params.CategoryCooldown, Params.DurationRegop);
            AbilityCooldownHelper.Apply(context, character, context.AbilityId, local, Params.Category, category, Params.GlobalCooldown);
        }

        result.SetPass();
    }
}
