using System.Linq;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: NPC leap. Every retail chain with CalculateTrajectory belongs to an NPC leap ability ("Leap: Applies the
/// status effect to make the actor Leap", "Roach/Grunt/Aranhas/Argonaut Leap", "Feral Pounce", Holmgang boss and
/// Bad Hacks NPC modules). The trajectory parameters are server-only, so the NPC uses the AI's parabolic leap
/// (AIEngine.StartLeap, the same arc as the aranha pounce) towards the chain's target, else its combat target.
/// Players are never moved (their movement is client authoritative); the command then only passes.
/// </summary>
public class CalculateTrajectoryCommand : Command, ICommand
{
    private CalculateTrajectoryCommandDef Params;

    public CalculateTrajectoryCommand(CalculateTrajectoryCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.Self is CharacterEntity { IsPlayerControlled: false } npc && context.Shard?.AI != null)
        {
            var target = context.Targets?.FirstOrDefault(t => t != null && !ReferenceEquals(t, npc));
            System.Numerics.Vector3? destination = target?.Position;
            if (destination == null)
            {
                ulong aiTarget = context.Shard.AI.GetTarget(npc.EntityId);
                if (aiTarget != 0 && context.Shard.Entities.TryGetValue(aiTarget, out var e) && e is IAptitudeTarget at)
                {
                    destination = at.Position;
                }
            }

            if (destination != null)
            {
                context.Shard.AI.StartAbilityLeap(npc, destination.Value);
            }
        }

        if (context.TargetStack.Count == 0)
        {
            context.TargetStack.Push(new AptitudeTargets(context.Targets));
        }

        result.SetPass();
    }
}
