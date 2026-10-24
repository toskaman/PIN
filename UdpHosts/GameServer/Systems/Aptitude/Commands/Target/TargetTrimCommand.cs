using System;
using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Target;

public class TargetTrimCommand : Command, ICommand
{
    private TargetTrimCommandDef Params;

    public TargetTrimCommand(TargetTrimCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        // Keeps <trimSize> targets on the stack, from ability 30187. Guardian Angel - II ; Protect 2 closest allies

        var trimSize = AbilitySystem.RegistryOp(context.Register, Params.Trimsize, (Enums.Operand)Params.TrimsizeRegop);

        if (Params.Former == 1)
        {
            var targetsToRemove = context.FormerTargets.Count - (int)trimSize;
            if (targetsToRemove < 0)
            {
                Logger.Debug("{Command} {CommandId} Not enough FormerTargets for TargetTrimCommand, investigate if this is expected", nameof(TargetTrimCommand), Params.Id);
                targetsToRemove = 0; // fewer targets than the trim size: keep them all
            }

            if (Params.FromFront == 1)
                {
                    context.FormerTargets.RemoveBottomN(targetsToRemove);
                }
                else
                {
                    context.FormerTargets.PopN(targetsToRemove);
                }
        }

        if (Params.Current == 1)
        {
            var targetsToRemove = context.Targets.Count - (int)trimSize;
            if (targetsToRemove < 0)
            {
                // 39360 Heavy Turret
                Logger.Debug("{Command} {CommandId} Not enough Targets for TargetTrimCommand, investigate if this is expected", nameof(TargetTrimCommand), Params.Id);
                targetsToRemove = 0; // fewer targets than the trim size: keep them all (was Math.Abs, which removed targets)
            }

            if (Params.FromFront == 1)
            {
                context.Targets.RemoveBottomN(targetsToRemove);
            }
            else
            {
                context.Targets.PopN(targetsToRemove);
            }
        }

                if (Params.Chomp == 1)
        {
            // Chomp removes trimmed targets entirely rather than just from the stack
            Logger.Verbose("TargetTrimCommand: Chomp applied to trimmed targets");
        }
        result.SetPass();
        return;
    }

    public override void Reset(Context context)
    {
        return;
    }
}
