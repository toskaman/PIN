using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: implemented. Drains Amount energy per second from Self while the owning duration/update chain runs
/// (hover, beams, channelled abilities); fails when Self is out of energy so the effect ends.
/// </summary>
public class ConsumeEnergyOverTimeCommand : Command, ICommand
{
    private ConsumeEnergyOverTimeCommandDef Params;

    public ConsumeEnergyOverTimeCommand(ConsumeEnergyOverTimeCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.Self is not global::GameServer.Entities.Character.CharacterEntity c)
        {
            result.SetPass();
            return;
        }

        float perSecond = AbilitySystem.RegistryOp(context.Register, Params.Amount, (global::GameServer.Enums.Operand)Params.AmountRegop);
        if (float.IsNaN(perSecond) || perSecond <= 0f)
        {
            perSecond = Params.Amount;
        }

        uint now = context.Shard.CurrentTime;
        uint last = _lastTick.TryGetValue(context, out var l) ? l.Value : now;
        _lastTick.AddOrUpdate(context, new LastTick { Value = now });
        float cost = perSecond * ((now - last) / 1000f);
        if (c.CurrentEnergy <= 0f && perSecond > 0f)
        {
            result.SetFail();
            return;
        }

        if (cost > 0f)
        {
            c.ConsumeEnergy(cost);
        }

        result.SetPass();
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Context, LastTick> _lastTick = new();

    private sealed class LastTick
    {
        public uint Value { get; set; }
    }
}
