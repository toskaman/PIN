using System.Linq;
using GameServer.Entities.Character;
using GameServer.Systems.Aptitude;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Target;

/// <summary>
/// AUDIT reconstruction: TargetFromStatusEffect finds the caster of a specific status effect
/// currently applied to the targets, and adds them to the target list.
/// Used for "hit the attacker who applied debuff X" mechanics (e.g. Nighthawk Ambush).
/// Params.StatusfxId = the effect ID to look for.
/// Params.AlsoInitiator = 1: also add the initiator of this aptitude chain.
/// </summary>
public class TargetFromStatusEffectCommand : Command, ICommand
{
    private TargetFromStatusEffectCommandDef Params;

    public TargetFromStatusEffectCommand(TargetFromStatusEffectCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (Params.AlsoInitiator == 1)
        {
            if (context.Initiator != null)
            {
                context.Targets.Push(context.Initiator);
            }
        }

        // Find the caster of the specified status effect on each target
        if (Params.StatusfxId != 0)
        {
            foreach (var target in context.Targets.ToArray())
            {
                if (target is not CharacterEntity character)
                {
                    continue;
                }

                var matchingEffect = character.GetActiveEffects()
                    .FirstOrDefault(e => e?.Effect?.Id == Params.StatusfxId);

                if (matchingEffect?.Context?.Initiator is IAptitudeTarget caster)
                {
                    context.Targets.Push(caster);
                }
            }
        }

        result.SetPass();
    }

    public override void Reset(Context context)
    {
    }
}