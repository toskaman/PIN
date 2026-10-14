using System;
using System.Linq;
using System.Numerics;
using AeroMessages.GSS;
using AeroMessages.GSS.Character.Event;
using GameServer.Entities.Character;

namespace GameServer.Systems.Admin.Commands;

[ServerCommand("Fire active weapon at target or nearest hostile", "fire [damage]", "fire", "shoot", "attack")]
public class FireServerCommand : ServerCommand
{
    public override void Execute(string[] parameters, ServerCommandContext context)
    {
        var player = context.SourcePlayer;
        if (player?.CharacterEntity == null)
        {
            SourceFeedback("Player character required to fire weapon", context);
            return;
        }

        var character = player.CharacterEntity;
        var shard = context.Shard;

        // Find target: either explicit target or nearest living hostile character
        var target = context.Target as CharacterEntity;
        if (target == null || !target.IsAlive)
        {
            target = shard.Entities.Values
                .OfType<CharacterEntity>()
                .Where(e => e.EntityId != character.EntityId && e.IsAlive && e.TypeId != 0)
                .OrderBy(e => Vector3.Distance(e.Position, character.Position))
                .FirstOrDefault();
        }

        Vector3 aim = character.AimDirection;
        if (target != null)
        {
            aim = Vector3.Normalize((target.Position + new Vector3(0, 0, 1.0f)) - (character.Position + new Vector3(0, 0, 1.5f)));
            character.AimDirection = aim;
        }

        uint time = shard.CurrentTime;
        ushort shortTime = shard.CurrentShortTime;

        // 1. Simulate server projectile via WeaponSim
        shard.WeaponSim.OnFireWeaponProjectile(character, time, aim);

        // 2. Notify client to render visual tracer / muzzle flash
        var firedMsg = new WeaponProjectileFired
        {
            ShortTime = shortTime,
            Aim = aim,
            HaveShooterVelocity = 0,
            ShooterVelocity = default
        };
        player.NetChannels[ChannelType.ReliableGss].SendMessage(firedMsg, character.EntityId);

        // 3. If target found, apply weapon damage
        if (target != null)
        {
            int damage = 250;
            if (parameters.Length > 0 && int.TryParse(parameters[0], out int customDmg) && customDmg > 0)
            {
                damage = customDmg;
            }

            shard.Damage.ApplyDamage(target, damage, character);
            SourceFeedback($"[COMBAT] Fired at {target} dealing {damage} damage. Target HP: {target.CurrentHealth}/{target.MaxHealth.Value}", context);
        }
        else
        {
            SourceFeedback("[COMBAT] Fired weapon forward into empty space.", context);
        }
    }
}
