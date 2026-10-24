using System;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Damage;

public class BombardmentCommand : Command, ICommand
{
    private readonly BombardmentCommandDef Params;

    public BombardmentCommand(BombardmentCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.Self is not CharacterEntity character)
        {
            Logger.Warning("{Command} {CommandId} ignored because Self is not a CharacterEntity", nameof(BombardmentCommand), Params.Id);
            result.SetPass();
            return;
        }

        var burstCount = (byte)Math.Clamp(Params.Burstcount > 0 ? Params.Burstcount : 1, 1, 255);
        character.EnqueueAbilityProjectile(new PendingAbilityProjectile
        {
            AmmoType = Params.Ammotype,
            Damage = Params.Damage,
            Range = Params.Range > 0 ? Params.Range : 100f,
            Spread = Params.Spread,
            BurstCount = burstCount,
            Hardpoint = 0,
            AimAtTarget = context.Targets.Count > 0,
            UseHomingTarget = false,
            UseWeaponDamage = false,
            ActivationTime = context.InitTime,
            ExecutionId = context.ExecutionId,
            QueueTime = context.Shard.CurrentTime
        });

        Logger.Information(
            "{Command} {CommandId} queued bombardment ammo={AmmoType} damage={Damage} range={Range} spread={Spread} burst={Burst} for entity={Entity} exec={ExecId}",
            nameof(BombardmentCommand),
            Params.Id,
            Params.Ammotype,
            Params.Damage,
            Params.Range,
            Params.Spread,
            burstCount,
            character.EntityId,
            context.ExecutionId);

        result.SetPass();
    }
}