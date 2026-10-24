using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Target;

/// <summary>
/// AUDIT: implemented. Keeps the targets whose damage response (armour class) is DamageresponseId (Negate: the
/// others). The vulnerability-tolerance fields are not applied (their exact server meaning is unknown).
/// </summary>
public class TargetByDamageResponseCommand : Command, ICommand
{
    private TargetByDamageResponseCommandDef Params;

    public TargetByDamageResponseCommand(TargetByDamageResponseCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        bool Match(IAptitudeTarget t)
        {
            byte resp = t switch
            {
                global::GameServer.Entities.Character.CharacterEntity c => c.GetDamageResponseId(),
                _ => (byte)0,
            };
            return Params.DamageresponseId == 0 || resp == Params.DamageresponseId;
        }

        var kept = new AptitudeTargets();
        foreach (var t in context.Targets)
        {
            if (t != null && (Match(t) != (Params.Negate != 0)))
            {
                kept.Push(t);
            }
        }

        context.FormerTargets = context.Targets;
        context.Targets = kept;
        result.SetPass();
    }
}
