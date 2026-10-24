using System.Linq;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: implemented. Marks the chain targets (else Self) as acquired by SIN (revealed on radar) for as long as the
/// status effect running this command stays active (Tracer/SIN beacon/turret reveals, SIN Scrambler). Read back by
/// RequireSinAcquired (Nighthawk "Ambush": the damage bonus holds only while the Nighthawk is not revealed).
/// Outside a status effect there is no duration to bind to, so nothing is marked.
/// </summary>
public class SinAcquireCommand : Command, ICommand
{
    private SinAcquireCommandDef Params;

    public SinAcquireCommand(SinAcquireCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.EffectState != null && context.ExecutionHint == ExecutionHint.ApplyEffect)
        {
            var marked = (context.Targets.Any() ? context.Targets.ToList() : [context.Self])
                .OfType<global::GameServer.Entities.Character.CharacterEntity>()
                .Distinct()
                .ToList();
            foreach (var c in marked)
            {
                c.SinAcquiredCount++;
            }

            if (marked.Count > 0)
            {
                context.Actives[this] = new Marked { Characters = marked };
            }
        }

        result.SetPass();
    }

    public void OnRemove(Context context, ICommandActiveContext activeCommandContext)
    {
        if (activeCommandContext is Marked m)
        {
            foreach (var c in m.Characters.Where(c => c.SinAcquiredCount > 0))
            {
                c.SinAcquiredCount--;
            }
        }
    }

    private sealed class Marked : ICommandActiveContext
    {
        public System.Collections.Generic.List<global::GameServer.Entities.Character.CharacterEntity> Characters { get; set; } = [];
    }
}
