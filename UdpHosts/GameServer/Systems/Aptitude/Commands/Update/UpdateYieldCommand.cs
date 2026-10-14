#nullable enable
using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Update;

/// <summary>
/// AUDIT reconstruction: UpdateYield pauses an Update chain for <c>Period</c> milliseconds,
/// allowing periodic execution inside ongoing effect chains.
/// Regop: 0 = set period once, 1 = extend active period.
/// </summary>
public class UpdateYieldCommand : Command, ICommand
{
    private sealed class YieldState : ICommandActiveContext
    {
        public ulong ResumeAt { get; set; }
    }

    private UpdateYieldCommandDef Params;

    public UpdateYieldCommand(UpdateYieldCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (Params.Period == 0)
        {
            result.SetPass();
            return;
        }

        ulong now = context.InitTime;

        if (context.Actives.TryGetValue(this, out var activeCtx) && activeCtx is YieldState state)
        {
            if (Params.Regop == 1)
            {
                state.ResumeAt += Params.Period;
            }

            if (now >= state.ResumeAt)
            {
                context.Actives.Remove(this);
                result.SetPass();
            }
            else
            {
                result.SetYield();
            }

            return;
        }

        context.Actives[this] = new YieldState { ResumeAt = now + Params.Period };
        result.SetYield();
    }

    public override void Reset(Context context)
    {
        context.Actives.Remove(this);
    }
}