using System.Collections.Generic;
using System.Linq;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Effect;

public class RemovePermanentEffectCommand : Command, ICommand
{
    private readonly RemovePermanentEffectCommandDef Params;

    public RemovePermanentEffectCommand(RemovePermanentEffectCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        IEnumerable<IAptitudeTarget> targets = context.Targets.Count > 0 ? context.Targets : [context.Self];
        foreach (var target in targets)
        {
            var activeEffects = target.GetActiveEffects();
            if (activeEffects == null)
            {
                continue;
            }

            var toRemove = activeEffects.FirstOrDefault(e => e != null && (e.Effect.Id == Params.Id || e.Context.ExecutionId == context.ExecutionId));
            if (toRemove != null)
            {
                context.Shard.Abilities.DoRemoveEffect(toRemove);
            }
        }

        result.SetPass();
    }
}