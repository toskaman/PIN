using GameServer.Entities.Character;
using GameServer.Systems.CharacterLifecycle;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

public class ResetTraumaCommand : Command, ICommand
{
    private ResetTraumaCommandDef Params;

    public ResetTraumaCommand(ResetTraumaCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        // PIN RECONSTRUCTION AUDIT FIX (M-6): Wire trauma reset to CharacterLifecycleService.
        // Healing/revive abilities call ResetTrauma to clear bleedout state so the character
        // can be revived cleanly. We use TryRevive if in bleedout, or Reset to clear the tracker
        // state if the character is alive (e.g. a healing consumable clearing residual trauma).
        var lifecycle = context.Shard?.CharacterLifecycle;
        if (lifecycle == null)
        {
            result.SetPass();
            return;
        }

        // Apply to Self first, then all targets
        var targets = new System.Collections.Generic.List<CharacterEntity>();
        if (context.Self is CharacterEntity selfChar)
        {
            targets.Add(selfChar);
        }

        foreach (IAptitudeTarget t in context.Targets)
        {
            if (t is CharacterEntity tc && !targets.Contains(tc))
            {
                targets.Add(tc);
            }
        }

        // Resolve reviver entity (initiator if it's an entity, otherwise null)
        var reviverEntity = context.Initiator as Entities.IEntity;

        foreach (var character in targets)
        {
            var state = lifecycle.GetState(character);
            if (state == CharacterLifecycleState.Bleedout)
            {
                // Revive from bleedout — reviver is the ability initiator
                lifecycle.TryRevive(character, reviverEntity);
                Logger.Debug("{Command} {CommandId} revived {Name} from bleedout (trauma reset)", nameof(ResetTraumaCommand), Params?.Id ?? 0, character.ToString());
            }
            else if (state == CharacterLifecycleState.Living)
            {
                // Clear any residual bleedout timing data without killing the character
                lifecycle.Reset(character);
                Logger.Debug("{Command} {CommandId} reset lifecycle tracker for {Name}", nameof(ResetTraumaCommand), Params?.Id ?? 0, character.ToString());
            }
        }

        result.SetPass();
    }
}