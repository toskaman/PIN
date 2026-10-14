using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Target;

/// <summary>
/// AUDIT: keeps the targets whose battleframe archetype is <c>Classtype</c> (the same field and meaning as
/// BattleFrameDuration.Classtype: dbcharacter::Battleframe.Archtype); Negate keeps the others. Classtype 0 matches every
/// character. Non-characters never match.
/// </summary>
public class TargetClassTypeCommand : Command, ICommand
{
    private TargetClassTypeCommandDef Params;

    public TargetClassTypeCommand(TargetClassTypeCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var kept = new AptitudeTargets();
        foreach (var t in context.Targets)
        {
            bool match = false;
            if (t is CharacterEntity character)
            {
                uint chassisId = character.CurrentLoadout?.ChassisID ?? 0;
                var frame = chassisId != 0 ? SDBInterface.GetBattleframe(chassisId) : null;
                match = Params.Classtype == 0 || (frame != null && frame.Archtype == Params.Classtype);
            }

            if (match != (Params.Negate == 1))
            {
                kept.Push(t);
            }
        }

        context.FormerTargets = context.Targets;
        context.Targets = kept;
        result.SetPass();
    }

    public override void Reset(Context context)
    {
        return;
    }
}
