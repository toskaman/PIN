using System.Numerics;
using Aero.Protocol;
using AeroMessages.GSS.Turret.Command;
using AeroMessages.GSS.Turret.View;
using GameServer.Entities.Turret;
using GameServer.Extensions;
using GameServer.Packets;
using Serilog;

namespace GameServer.Controllers.Turret;

[Typecode(GssTurretView.BaseController)]
public class BaseController : Base
{
    private ILogger _logger;

    public override void Init(INetworkClient client, IPlayer player, IShard shard, ILogger logger)
    {
        _logger = logger.ForContext<TurretEntity>();
    }

    [MessageID(GssTurretCommand.PoseUpdate)]
    public void PoseUpdate(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var poseUpdate = packet.Unpack<PoseUpdate>();
        var turret = GetTurret(client, entityId);

        if (turret != null && turret.ControllingPlayer == player)
        {
            turret.SetAimPose(poseUpdate.Unk1);
            client.AssignedShard.EntityMan?.FlushChanges(turret);
        }
    }

    [MessageID(GssTurretCommand.FireBurst)]
    public void FireBurst(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var fireBurst = packet.Unpack<FireBurst>();
        var turret = GetTurret(client, entityId);

        if (turret != null && turret.ControllingPlayer == player)
        {
            turret.SetFireBurst(fireBurst.Time);
            client.AssignedShard.EntityMan?.FlushChanges(turret);
        }
    }

    [MessageID(GssTurretCommand.FireEnd)]
    public void FireEnd(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var fireEnd = packet.Unpack<FireEnd>();
        var turret = GetTurret(client, entityId);

        if (turret != null && turret.ControllingPlayer == player)
        {
            turret.SetFireEnd(fireEnd.Time);
            client.AssignedShard.EntityMan?.FlushChanges(turret);
        }
    }

    [MessageID(GssTurretCommand.FireWeaponProjectile)]
    public void FireWeaponProjectile(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var projectile = packet.Unpack<FireWeaponProjectile>();
        var turret = GetTurret(client, entityId);

        if (turret != null && turret.ControllingPlayer == player)
        {
            Vector3? moreData = projectile.HaveMoreData == 1 ? projectile.MoreData : null;
            turret.FireProjectile(projectile.Time, projectile.Aim, moreData);
            client.AssignedShard.EntityMan?.FlushChanges(turret);
        }
    }

    [MessageID(GssTurretCommand.ReportProjectileHit)]
    public void ReportProjectileHit(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var hit = packet.Unpack<ReportProjectileHit>();
        var turret = GetTurret(client, entityId);

        if (turret != null && turret.ControllingPlayer == player)
        {
            turret.HandleProjectileHit(hit);
        }
    }

    private static TurretEntity GetTurret(INetworkClient client, ulong entityId)
    {
        return client.AssignedShard.Entities.TryGetValue(entityId & 0xffffffffffffff00, out var entity)
            ? entity as TurretEntity
            : null;
    }
}