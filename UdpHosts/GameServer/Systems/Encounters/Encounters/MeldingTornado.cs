#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Enums;
using Serilog;

namespace GameServer.Systems.Encounters.Encounters;

public class MeldingTornado : BaseEncounter, ICanTimeout
{
    private static readonly ILogger Logger = Log.ForContext<MeldingTornado>();
    private const uint DefaultCoreBossMonsterId = 1196; // Elite Melded Core Boss / Fiend
    private const float CrystalRadius = 25.0f;

    public Vector3 TornadoCenter { get; }
    public int RequiredCrystals { get; init; } = 4;
    public int CrystalsDestroyed { get; private set; } = 0;
    public bool BossSpawned { get; private set; }
    public ulong? BossEntityId { get; private set; }
    public bool BossDefeated { get; set; } = false;
    public bool IsCompleted { get; private set; }

    public uint RewardXp { get; init; } = 5000;
    public uint RewardCrystite { get; init; } = 2000;

    public List<Vector3> CrystalPositions { get; } = [];
    public HashSet<int> DestroyedCrystalIndices { get; } = [];

    // SDB monsters (verified in-server): 552 Melding Tornado Funnel, 553/559/560/561 Melding Shard 1-4.
    // Before this the crystals were bare positions: nothing was visible client-side and nothing called
    // TryDestroyCrystal, so a tornado could never be completed by a real player.
    private const uint FunnelMonsterId = 552;
    private static readonly uint[] ShardMonsterIds = [553, 559, 560, 561];
    private bool _worldSpawned;
    private ulong? _funnelEntityId;
    private readonly Dictionary<int, ulong> _shardEntityIds = [];

    public MeldingTornado(
        IShard shard,
        ulong entityId,
        HashSet<INetworkPlayer>? participants,
        Vector3 tornadoCenter,
        uint lifetimeSeconds = 600)
        : base(shard, entityId, participants ?? [])
    {
        TornadoCenter = tornadoCenter;

        // Position 4 orbiting Melding Crystals around the vortex
        for (int i = 0; i < RequiredCrystals; i++)
        {
            var angle = (float)(i * (Math.PI * 2.0 / RequiredCrystals));
            var offset = new Vector3(MathF.Cos(angle) * CrystalRadius, MathF.Sin(angle) * CrystalRadius, 1.5f);
            var pos = TornadoCenter + offset;
            var ground = Shard.Physics?.GetGroundHeight(pos);
            if (ground.HasValue)
            {
                pos.Z = ground.Value + 1.5f;
            }

            CrystalPositions.Add(pos);
        }

        Shard.EncounterMan?.SetRemainingLifetime(this, lifetimeSeconds * 1000);
        Shard.EncounterMan?.StartUpdatingEncounter(this);
    }

    public MeldingTornado(IShard shard, ulong entityId, HashSet<INetworkPlayer>? participants)
        : this(shard, entityId, participants, Vector3.Zero, 600)
    {
    }

    public bool TryDestroyCrystal(int crystalIndex)
    {
        if (IsCompleted || crystalIndex < 0 || crystalIndex >= RequiredCrystals)
        {
            return false;
        }

        if (!DestroyedCrystalIndices.Add(crystalIndex))
        {
            return false;
        }

        CrystalsDestroyed++;
        Logger.Information("MeldingTornado {EncounterId}: crystal {Index} shattered ({Destroyed}/{Required})", EntityId, crystalIndex, CrystalsDestroyed, RequiredCrystals);

        if (CrystalsDestroyed >= RequiredCrystals && !BossSpawned)
        {
            SpawnCoreBoss();
        }

        return true;
    }

    private void SpawnCoreBoss()
    {
        if (BossSpawned || Shard.EntityMan == null)
        {
            return;
        }

        BossSpawned = true;
        try
        {
            var spawnPos = TornadoCenter;
            var ground = Shard.Physics?.GetGroundHeight(spawnPos);
            if (ground.HasValue)
            {
                spawnPos.Z = ground.Value + 0.5f;
            }

            var boss = Shard.EntityMan.SpawnCharacter(DefaultCoreBossMonsterId, spawnPos);
            if (boss != null)
            {
                BossEntityId = boss.EntityId;
                Logger.Information("MeldingTornado {EncounterId}: Core Boss spawned (EntityId: {BossId})", EntityId, boss.EntityId);
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to spawn core boss for MeldingTornado {EncounterId}", EntityId);
        }
    }

    public override void OnUpdate(ulong currentTime)
    {
        if (IsCompleted)
        {
            return;
        }

        // Auto-enroll nearby players within 80m of tornado
        if (Shard.Clients != null)
        {
            foreach (var client in Shard.Clients.Values)
            {
                if (client?.CharacterEntity != null && !Participants.Contains(client))
                {
                    if (Vector3.Distance(client.CharacterEntity.Position, TornadoCenter) <= 80.0f)
                    {
                        Participants.Add(client);
                    }
                }
            }
        }

        Participants.RemoveWhere(p => p == null || p.CharacterEntity == null);

        SpawnWorldEntities();
        if (Shard.Entities != null)
        {
            foreach (var (index, shardId) in _shardEntityIds.ToList())
            {
                if (!Shard.Entities.TryGetValue(shardId, out var se) || (se is CharacterEntity sc && (sc.CurrentHealth <= 0 || !sc.Alive)))
                {
                    _shardEntityIds.Remove(index);
                    TryDestroyCrystal(index);
                }
            }
        }

        // Check if boss has been defeated
        if (BossSpawned && BossEntityId.HasValue && Shard.Entities != null)
        {
            if (!Shard.Entities.TryGetValue(BossEntityId.Value, out var entity) ||
                (entity is CharacterEntity c && (c.CurrentHealth <= 0 || !c.Alive)))
            {
                BossDefeated = true;
            }
        }

        if (BossDefeated && CrystalsDestroyed >= RequiredCrystals)
        {
            OnSuccess();
        }
    }

    public void OnTimeOut()
    {
        if (IsCompleted)
        {
            return;
        }

        Logger.Information("MeldingTornado encounter {EncounterId} timed out", EntityId);
        OnFailure();
    }

    public override void OnSuccess()
    {
        if (IsCompleted)
        {
            return;
        }

        IsCompleted = true;
        Logger.Information("MeldingTornado encounter {EncounterId} completely cleared! Melding anomaly neutralized.", EntityId);

        // Distribute rewards to participants
        const uint crystiteResourceId = 10;
        foreach (var p in Participants)
        {
            if (p?.CharacterEntity != null)
            {
                p.CharacterEntity.AddExperience(RewardXp, rewardType: (byte)XpRewardType.FromEncounter);
                if (RewardCrystite > 0)
                {
                    p.Inventory?.AddItemOrResource(crystiteResourceId, RewardCrystite);
                }

                Systems.Economy.EconomyRewards.OnActivity(p, Systems.Economy.RewardSource.Tornado);
                Systems.Achievements.AchievementTracker.OnWorldEvent(p.CharacterEntity, Systems.Achievements.AchievementCounter.MeldingTornado);
                Shard.Missions?.OnEncounterCompleted(p, "melding tornado", "tornado");
            }
        }

        DespawnBoss();
        Shard.EncounterMan?.StopUpdatingEncounter(this);
        Shard.EncounterMan?.Remove(this);
    }

    public override void OnFailure()
    {
        if (IsCompleted)
        {
            return;
        }

        IsCompleted = true;
        Logger.Information("MeldingTornado encounter {EncounterId} collapsed or failed", EntityId);

        DespawnBoss();
        Shard.EncounterMan?.StopUpdatingEncounter(this);
        Shard.EncounterMan?.Remove(this);
    }

    private void SpawnWorldEntities()
    {
        if (_worldSpawned || Shard.EntityMan == null)
        {
            return;
        }

        _worldSpawned = true;
        try
        {
            var funnel = Shard.EntityMan.SpawnCharacter(FunnelMonsterId, TornadoCenter);
            _funnelEntityId = funnel?.EntityId;
            for (var i = 0; i < Math.Min(RequiredCrystals, CrystalPositions.Count); i++)
            {
                var shard = Shard.EntityMan.SpawnCharacter(ShardMonsterIds[i % ShardMonsterIds.Length], CrystalPositions[i]);
                if (shard != null)
                {
                    _shardEntityIds[i] = shard.EntityId;
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "MeldingTornado {EncounterId}: failed to spawn funnel/shards", EntityId);
        }
    }

    private void DespawnBoss()
    {
        if (Shard.EntityMan != null && Shard.Entities != null)
        {
            foreach (var id in _shardEntityIds.Values.Append(_funnelEntityId ?? 0).Where(id => id != 0).ToList())
            {
                if (Shard.Entities.TryGetValue(id, out var we) && we is IEntity wie)
                {
                    Shard.EntityMan.Remove(wie);
                }
            }

            _shardEntityIds.Clear();
            _funnelEntityId = null;
        }

        if (BossEntityId.HasValue && Shard.EntityMan != null && Shard.Entities != null)
        {
            if (Shard.Entities.TryGetValue(BossEntityId.Value, out var entity) && entity is IEntity e)
            {
                Shard.EntityMan.Remove(e);
            }
            BossEntityId = null;
        }
    }
}
