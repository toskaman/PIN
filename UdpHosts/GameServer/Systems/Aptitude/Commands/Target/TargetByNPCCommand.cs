using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Target;

/// <summary>
/// AUDIT: implemented (no server parameters). Keeps only NPC characters (drops players, deployables, vehicles).
/// </summary>
public class TargetByNPCCommand : Command, ICommand
{
    private TargetByNPCCommandDef Params;

    public TargetByNPCCommand(TargetByNPCCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        // The server-side parameters of this command are not in the client SDB (only its id). Retail evidence
        // (2016-11-15 capture, glider pad proximity ability 35181 = TargetByObjectType > TargetByNPC > ...) shows the
        // player standing on the pad was kept and launched (+8097/+2458/+3419 on the player). So when the chain is
        // run by a world device (deployable initiator: glider pads, launchers), characters are kept, players included;
        // otherwise (player/NPC abilities: Decoy, SIN Scrambler, Cryo Bolt ...) only NPC characters are kept.
        bool deviceInitiated = context.Initiator is global::GameServer.Entities.Deployable.DeployableEntity
            || context.Self is global::GameServer.Entities.Deployable.DeployableEntity;
        var kept = new AptitudeTargets();
        foreach (var t in context.Targets)
        {
            if (t is global::GameServer.Entities.Character.CharacterEntity ch && (deviceInitiated || !ch.IsPlayerControlled))
            {
                kept.Push(t);
            }
        }

        context.FormerTargets = context.Targets;
        context.Targets = kept;
        result.SetPass();
    }
}
