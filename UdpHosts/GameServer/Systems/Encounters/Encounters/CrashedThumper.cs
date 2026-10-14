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

public class CrashedThumper : BaseEncounter, ICanTimeout
{
    private static readonly ILogger Logger = Log.ForContext<CrashedThumper>();
    private const uint DefaultInvaderMonsterId = 1196; // Chosen / Hostile Mob
    private const float WaveSpawnRadius = 22.0f;

    public Vector3 ThumperPosition { get; }
    public int MaxWaves { get; init; } = 3;
    public int CurrentWave { get; private set; } = 0;
    public int MaxHealth { get; } = 15000;
    public int CurrentHealth { get; private set; }
    public bool IsCompleted { get; private set; }

    public uint RewardXp { get; init; } = 3000;
    public uint RewardCrystite { get; init; } = 1200;
    public uint RewardOreQuantity { get; init; } = 250;
    public uint RewardOreResourceId { get; init; } = 10; // Crystite or Ore resource

    public List<ulong> ActiveWaveMobIds { get; } = [];

    public CrashedThumper(
        IShard shard,
        ulong entityId,
        HashSet<INetworkPlayer>? participants,
        Vector3 thumperPosition,
        uint lifetimeSeconds = 300)
        : base(shard, entityId, participants ?? [])
    {
        ThumperPosition = thumperPosition;
        CurrentHealth = MaxHealth;

        // Spawn Wave 1
        SpawnNextWave();

        Shard.EncounterMan?.SetRemainingLifetime(this, lifetimeSeconds * 1000);
        Shard.EncounterMan?.StartUpdatingEncounter(this);
    }

    public CrashedThumper(IShard shard, ulong entityId, HashSet<INetworkPlayer>? participants)
        : this(shard, entityId, participants, Vector3.Zero, 300)
    {
    }

    public void TakeDamage(int damage)
    {
        if (IsCompleted || damage <= 0)
        {
            return;
        }

        CurrentHealth = Math.Max(0, CurrentHealth - damage);
        Logger.Information("CrashedThumper {EncounterId} took {Damage} damage (HP: {Current}/{Max})", EntityId, damage, CurrentHealth, MaxHealth);

        if (CurrentHealth <= 0)
        {
            OnFailure();
        }
    }

    private void SpawnNextWave()
    {
        if (IsCompleted || Shard.EntityMan == null)
        {
            return;
        }

        CurrentWave++;
        ActiveWaveMobIds.Clear();

        int mobCount = 3 + CurrentWave; // Wave 1: 4, Wave 2: 5, Wave 3: 6
        var angleStep = (Math.PI * 2.0) / mobCount;

        for (int i = 0; i < mobCount; i++)
        {
            var angle = (float)(i * angleStep);
            var offset = new Vector3(MathF.Cos(angle) * WaveSpawnRadius, MathF.Sin(angle) * WaveSpawnRadius, 0.5f);
            var spawnPos = ThumperPosition + offset;
            var ground = Shard.Physics?.GetGroundHeight(spawnPos);
            if (ground.HasValue)
            {
                spawnPos.Z = ground.Value + 0.5f;
            }

            try
            {
                var mob = Shard.EntityMan.SpawnCharacter(DefaultInvaderMonsterId, spawnPos);
                if (mob != null)
                {
                    ActiveWaveMobIds.Add(mob.EntityId);
                }
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Failed to spawn wave mob for CrashedThumper {EncounterId}", EntityId);
            }
        }

        Logger.Information("CrashedThumper {EncounterId}: Wave {Wave}/{MaxWaves} spawned ({Count} mobs)", EntityId, CurrentWave, MaxWaves, ActiveWaveMobIds.Count);
    }

    public override void OnUpdate(ulong currentTime)
    {
        if (IsCompleted)
        {
            return;
        }

        // Auto-enroll nearby players within 60m of the thumper
        if (Shard.Clients != null)
        {
            foreach (var client in Shard.Clients.Values)
            {
                if (client?.CharacterEntity != null && !Participants.Contains(client))
                {
                    if (Vector3.Distance(client.CharacterEntity.Position, ThumperPosition) <= 60.0f)
                    {
                        Participants.Add(client);
                    }
                }
            }
        }

        Participants.RemoveWhere(p => p == null || p.CharacterEntity == null);

        if (Shard.Entities != null)
        {
            // Prune dead mobs
            ActiveWaveMobIds.RemoveAll(id =>
                !Shard.Entities.ContainsKey(id) ||
                (Shard.Entities[id] is CharacterEntity c && (c.CurrentHealth <= 0 || !c.Alive)));

            // If wave cleared, advance or complete
            if (ActiveWaveMobIds.Count == 0)
            {
                if (CurrentWave < MaxWaves)
                {
                    SpawnNextWave();
                }
                else
                {
                    OnSuccess();
                }
            }
        }
    }

    public void OnTimeOut()
    {
        if (IsCompleted)
        {
            return;
        }

        Logger.Information("CrashedThumper encounter {EncounterId} timed out", EntityId);
        OnFailure();
    }

    public override void OnSuccess()
    {
        if (IsCompleted)
        {
            return;
        }

        IsCompleted = true;
        Logger.Information("CrashedThumper encounter {EncounterId} successfully defended all {Waves} waves!", EntityId, MaxWaves);

        // Distribute rewards
        foreach (var p in Participants)
        {
            if (p?.CharacterEntity != null)
            {
                p.CharacterEntity.AddExperience(RewardXp, rewardType: (byte)XpRewardType.FromEncounter);
                if (RewardCrystite > 0)
                {
                    p.Inventory?.AddItemOrResource(10, RewardCrystite);
                }
                if (RewardOreQuantity > 0 && RewardOreResourceId != 10)
                {
                    p.Inventory?.AddItemOrResource(RewardOreResourceId, RewardOreQuantity);
                }

                Systems.Economy.EconomyRewards.OnActivity(p, Systems.Economy.RewardSource.CrashedThumper);
                Systems.Achievements.AchievementTracker.OnWorldEvent(p.CharacterEntity, Systems.Achievements.AchievementCounter.CrashedThumper);
                Shard.Missions?.OnEncounterCompleted(p, "crashed thumper", "salvage a crashed", "thumper that");
            }
        }

        DespawnActiveMobs();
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
        Logger.Information("CrashedThumper encounter {EncounterId} destroyed or failed", EntityId);

        DespawnActiveMobs();
        Shard.EncounterMan?.StopUpdatingEncounter(this);
        Shard.EncounterMan?.Remove(this);
    }

    private void DespawnActiveMobs()
    {
        if (Shard.EntityMan == null)
        {
            return;
        }

        foreach (var mobId in ActiveWaveMobIds.ToList())
        {
            if (Shard.Entities != null && Shard.Entities.TryGetValue(mobId, out var entity) && entity is IEntity e)
            {
                Shard.EntityMan.Remove(e);
            }
        }
        ActiveWaveMobIds.Clear();
    }
}
