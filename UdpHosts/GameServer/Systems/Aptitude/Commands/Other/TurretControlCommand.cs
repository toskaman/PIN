#nullable enable
using System.Linq;
using System.Numerics;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

public class TurretControlCommand : Command, ICommand
{
    private TurretControlCommandDef Params;

    public TurretControlCommand(TurretControlCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.Initiator is CharacterEntity character && character.Shard?.Entities != null)
        {
            var target = context.Targets?.FirstOrDefault();

            foreach (var entity in character.Shard.Entities.Values)
            {
                if (entity is DeployableEntity deployable && (deployable.Owner == character || (character.Player != null && deployable.Player == character.Player)))
                {
                    if (target is IEntity targetEntity)
                    {
                        deployable.AimPosition = targetEntity.Position;
                        var dir = targetEntity.Position - deployable.Position;
                        if (dir.LengthSquared() > 0.001f)
                        {
                            deployable.AimDirection = Vector3.Normalize(dir);
                        }

                        if (deployable.Turret != null)
                        {
                            deployable.Turret.AimDirection = deployable.AimDirection;
                        }
                    }
                }
            }
        }

        result.SetPass();
    }
}