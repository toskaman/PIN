using System.Collections.Concurrent;
using System.Linq;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Effect;

/// <summary>
/// AUDIT: removes the active status effects carrying one of the command's tags (apt::StatusEffectTags) from the chain
/// targets, or from Self when there are none. The tag ids are not in the published server data; they are reconstructed
/// from the chain context (ReconstructedEffectTags). The effect whose own chain is running is removed on the next tick
/// (never in the middle of its own apply/update chain); other effects are removed immediately so an exclusive effect
/// applied next in the chain replaces its siblings. Without reconstructed tags the command passes (logged once).
/// </summary>
public class RemoveEffectByTagCommand : Command, ICommand
{
    private static readonly ConcurrentDictionary<uint, bool> Warned = new();
    private RemoveEffectByTagCommandDef Params;

    public RemoveEffectByTagCommand(RemoveEffectByTagCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var entry = ReconstructedEffectTags.Get(Id);
        if (entry == null || entry.Tags.Count == 0)
        {
            if (Warned.IsEmpty && Warned.TryAdd(Id, true))
            {
                Logger.Information("RemoveEffectByTag {Id}: tag not reconstructed (no evidence), nothing removed", Id);
            }

            result.SetPass();
            return;
        }

        var targets = context.Targets != null && context.Targets.Any() ? context.Targets.ToList() : [context.Self];
        foreach (var target in targets.Where(t => t != null).Distinct())
        {
            foreach (var state in target.GetActiveEffects())
            {
                if (state?.Effect == null)
                {
                    continue;
                }

                var tags = SDBInterface.GetStatusEffectTag(state.Effect.Id);
                if (tags == null || !entry.Tags.Any(tags.Contains))
                {
                    continue;
                }

                if (ReferenceEquals(state, context.EffectState))
                {
                    state.ExpireAt = 1; // removed by AbilitySystem.ProcessTarget on the next tick
                }
                else
                {
                    context.Abilities?.DoRemoveEffect(state);
                }
            }
        }

        result.SetPass();
    }
}
