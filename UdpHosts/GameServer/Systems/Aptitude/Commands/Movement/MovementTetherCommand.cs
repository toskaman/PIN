using System;
using System.Numerics;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Movement;

public class MovementTetherCommand : Command, ICommand
{
    private readonly MovementTetherCommandDef Params;

    public MovementTetherCommand(MovementTetherCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var anchorPos = context.Initiator.Position;
        float maxRange = Params.MaxRange > 0f ? Params.MaxRange : 50f;
        float targetRange = Params.TargetRange > 0f ? Params.TargetRange : 5f;

        foreach (var target in context.Targets)
        {
            if (target is CharacterEntity targetChar)
            {
                var delta = anchorPos - targetChar.Position;
                float distance = delta.Length();
                if (distance > targetRange && distance <= maxRange)
                {
                    var dir = Vector3.Normalize(delta);
                    float pullSpeed = Params.MaxVelocity > 0f ? Math.Min(Params.MaxVelocity, distance * 2f) : 10f;
                    var newPos = targetChar.Position + (dir * pullSpeed * 0.1f);
                    targetChar.SetPosition(newPos);
                }
            }
        }

        result.SetPass();
    }
}