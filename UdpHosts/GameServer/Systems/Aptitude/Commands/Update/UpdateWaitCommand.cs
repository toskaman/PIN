#nullable enable
using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Update;

/// <summary>
/// AUDIT reconstruction: UpdateWait pauses an Update chain for <c>Duration</c> milliseconds.
/// In retail the Update chain is executed on every effect tick; each re-execution hits this command.
/// We store the resume timestamp (ms) in <see cref="Context.Actives"/> on first call and
/// yield (pass immediately) until the wall-clock matches.
/// Regop: 0 = set duration once, 1 = add Duration to the running timer.
/// </summary>
public class UpdateWaitCommand : Command, ICommand
{
    private sealed class WaitState : ICommandActiveContext
    {
        public ulong ResumeAt { get; set; }
    }

    private UpdateWaitCommandDef Params;

    public UpdateWaitCommand(UpdateWaitCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (Params.Duration == 0)
        {
            result.SetPass();
            return;
        }

        // Determine current time in ms
        ulong now = context.InitTime;

        if (context.Actives.TryGetValue(this, out var activeCtx) && activeCtx is WaitState state)
        {
            if (Params.Regop == 1)
            {
                // Extend timer
                state.ResumeAt += Params.Duration;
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

        // First call: store timer, yield
        context.Actives[this] = new WaitState { ResumeAt = now + Params.Duration };
        result.SetYield();
    }

    public override void Reset(Context context)
    {
        context.Actives.Remove(this);
    }
}