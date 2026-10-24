using GameServer.Entities.Character;
using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Requirement;

public class TimeCooldownCommand : Command, ICommand
{
    private readonly TimeCooldownCommandDef Params;

    public TimeCooldownCommand(TimeCooldownCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.Self is CharacterEntity character)
        {
            // AUDIT FIX: check local, category and global cooldowns (only local was checked before) on the same
            // clock the cooldowns are written with (activation time), and write the HUD prop of the right slot.
            uint now = AbilityCooldownHelper.Now(context);
            if (AbilityCooldownHelper.IsOnCooldown(character, context.AbilityId, now, Params.CheckLocal != 0, Params.CheckGlobal != 0, Params.Category, Params.CheckCategory != 0))
            {
                result.SetFail();
                return;
            }

            if (Params.Duration > 0 && context.AbilityId != 0)
            {
                AbilityCooldownHelper.Apply(context, character, context.AbilityId, Params.Duration, 0, 0, 0);
            }
        }

        result.SetPass();
    }

    public override void Reset(Context context)
    {
    }
}
