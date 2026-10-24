using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: implemented. Copies the initiation position of Self's active effect SrcEffectId (e.g. the spot a beacon
/// was thrown to) into this context; fails when FailNoEffect and the effect is absent.
/// </summary>
public class CopyInitiationPositionCommand : Command, ICommand
{
    private CopyInitiationPositionCommandDef Params;

    public CopyInitiationPositionCommand(CopyInitiationPositionCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var state = context.Self is global::GameServer.Entities.BaseAptitudeEntity e ? e.FindEffect(Params.SrcEffectId) : null;
        if (state?.Context != null)
        {
            context.InitPosition = state.Context.InitPosition;
            result.SetPass();
        }
        else if (Params.FailNoEffect != 0)
        {
            result.SetFail();
        }
        else
        {
            result.SetPass();
        }
    }
}
