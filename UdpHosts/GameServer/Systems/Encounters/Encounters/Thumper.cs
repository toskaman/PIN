using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AeroMessages.Common;
using AeroMessages.GSS;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Event;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Entities.Thumper;
using GameServer.Enums;
using GameServer.StaticDB;
using GameServer.Systems.World;
using GameServer.Systems.Resources;
using Shared.Udp;

namespace GameServer.Systems.Encounters.Encounters;

public class Thumper : BaseEncounter, IInteractionHandler
{
    // Wave tuning. These constants control the attack pressure. A thumper
    // without defenders must survive a full cycle with damage, but it must
    // not die.
    private const uint FirstWaveDelayMs = 10_000;
    private const uint WaveIntervalMs = 30_000;
    private const int MaxAliveAttackers = 8;
    private const float SpawnRadiusMin = 25f;
    private const float SpawnRadiusMax = 35f;
    private const float DefenderProximityRadius = 60f;

    // Hive eruption. Aranhas stay below the ground until seismic activity
    // wakes them. A thumper inside an authored hive site (admin command
    // "hive add") replaces the small default waves with a dense and fast
    // eruption. The distance to the hive center controls the strength.
    private const uint HiveWaveIntervalMs = 8_000;
    private const uint HiveFirstWaveDelayMs = 3_000;
    private const int HiveMaxWaveSize = 16;

    // Armed wildlife & hostile monster ids from SDB dbcharacter::Monster.
    private const uint CrystiteAranhaWorker = 1184;
    private const uint CrystiteAranhaSieger = 1198;
    private const uint SpittingThresher = 506;
    private const uint ToxicAranha = 528;
    private const uint MeldedAranha = 2342;
    private const uint ChosenIncursionPatrol = 1196;

    private static readonly uint _updateFrequency = ThumperState.THUMPING.CountdownTime() / 100;
    private readonly List<ulong> _attackerIds = new();
    private readonly ThumperEntity _thumper;
    private ulong _lastUpdate;
    private ulong _nextWaveAt;
    private int _waveNumber;

    public Thumper(IShard shard, ulong entityId, HashSet<INetworkPlayer> participants, ThumperEntity thumperEntity)
        : base(shard, entityId, participants)
    {
        _thumper = thumperEntity;

        Shard.EncounterMan?.StartUpdatingEncounter(this);
    }

    public void OnInteraction(BaseEntity actingEntity, BaseEntity target)
    {
        if (actingEntity is CharacterEntity character && character.Player != null)
        {
            Participants.Add(character.Player);
        }

        switch ((ThumperState)_thumper.StateInfo.State)
        {
            case ThumperState.THUMPING:
                if (_thumper.CompletedAbility != 0)
                {
                    Shard.Abilities.HandleActivateAbility(Shard, _thumper, _thumper.CompletedAbility);
                }

                _thumper.TransitionToState(ThumperState.LEAVING);
                break;
            case ThumperState.COMPLETED:
                _thumper.TransitionToState(ThumperState.LEAVING);
                break;
        }
    }

    public override void OnUpdate(ulong currentTime)
    {
        if (_thumper.IsDestroyed)
        {
            OnFailure();
            return;
        }

        if (_thumper.StateInfo.State == (byte)ThumperState.THUMPING)
        {
            TrySpawnWave(currentTime);
            AutoEnrollNearbyDefenders();
        }

        if (Shard.CurrentTime >= _thumper.StateInfo.CountdownTime)
        {
            switch ((ThumperState)_thumper.StateInfo.State)
            {
                case ThumperState.LANDING:
                    Shard.Abilities.HandleActivateAbility(Shard, _thumper, _thumper.LandedAbility);
                    break;
                case ThumperState.WARMINGUP:
                    Shard.Abilities.HandleActivateAbility(Shard, _thumper, 34579);
                    break;
                case ThumperState.THUMPING:
                    _thumper.SetProgress(1);
                    Shard.Abilities.HandleActivateAbility(Shard, _thumper, 34215);
                    break;
                case ThumperState.CLOSING:
                    break;
                case ThumperState.COMPLETED:
                    Shard.Abilities.HandleActivateAbility(Shard, _thumper, 34216);
                    break;
                case ThumperState.LEAVING:
                    OnSuccess();
                    return;
            }

            if (_thumper.StateInfo.State < (byte)ThumperState.LEAVING)
            {
                _thumper.TransitionToState((ThumperState)(_thumper.StateInfo.State + 1));
            }
        }
        else if (_thumper.StateInfo.State == (byte)ThumperState.THUMPING && currentTime > _lastUpdate + _updateFrequency)
        {
            _thumper.SetProgress((float)(Shard.CurrentTime - _thumper.StateInfo.Time)
                                / (_thumper.StateInfo.CountdownTime - _thumper.StateInfo.Time));

            _lastUpdate = currentTime;
        }
    }

    public override void OnSuccess()
    {
        CleanupAttackers();

        var (baseOre, baseCrystite, baseExp) = GetAuthenticThumperProfile(_thumper.BeaconType, _thumper.Scale);
        const uint crystiteResourceId = 10;
        var progressRatio = Math.Clamp(_thumper.Progress > 0f ? _thumper.Progress : 1.0f, 0.1f, 1.0f);

        var rewardCrystite = (uint)(baseCrystite * progressRatio);
        var expReward = (uint)(baseExp * progressRatio);

        RewardWithResource(crystiteResourceId, rewardCrystite);

        var rewardsList = new List<RewardInfoData>
        {
            new()
            {
                Unk = 0,
                Boosted = 0,
                SdbId = crystiteResourceId,
                Quantity = (ushort)Math.Min(ushort.MaxValue, rewardCrystite),
                Quality = 0,
                Module1 = 0,
                Module2 = 0,
            }
        };

        var compositionList = new List<ResourceCompositionData>();
        uint totalOreAwarded = 0;

        var survey = ResourceVeinService.SampleVeinAtPosition(Shard.ZoneId, _thumper.Position);
        if (survey.Valid && survey.Composition.Length > 0)
        {
            // PIN RECONSTRUCTION FIX (BUG-0075/BUG-0077): distribute the thumper's tier capacity
            // across the vein's ORE types only, normalised so the total extracted equals the
            // capacity exactly. Crystite is a separate yield in 0.7/0.8 and is already awarded above
            // at its own flat tier rate; the old code also handed crystite a slice of the ore budget,
            // which both over-paid crystite and left the ore total short of the advertised capacity
            // (e.g. a tier-2 personal thumper yielded 1260 crystite and only part of its 400 ore).
            var oreBudget = (uint)(baseOre * progressRatio);
            var oreShares = DistributeOre(oreBudget, survey.Composition, crystiteResourceId);

            foreach (var r in survey.Composition)
            {
                float weight = r.Percent > 0 ? r.Percent : 1.0f;
                var amount = oreShares.TryGetValue(r.ItemTypeId, out var share) ? share : 0u;

                if (amount > 0)
                {
                    RewardWithResource(r.ItemTypeId, amount, r.ResourceQuality);
                    if (r.ItemTypeId != crystiteResourceId)
                    {
                        totalOreAwarded += amount;
                    }
                    rewardsList.Add(new()
                    {
                        Unk = 0,
                        Boosted = 0,
                        SdbId = r.ItemTypeId,
                        Quantity = (ushort)Math.Min(ushort.MaxValue, amount),
                        Quality = r.ResourceQuality,
                        Module1 = 0,
                        Module2 = 0,
                    });

                    compositionList.Add(new ResourceCompositionData
                    {
                        ItemTypeId = r.ItemTypeId,
                        ResourceQuality = r.ResourceQuality,
                        Percent = weight
                    });
                }
            }
        }
        else
        {
            // Mineral ore reward (e.g. Sifted Earth 30404, or specific node type resource)
            uint oreResourceId = _thumper.NodeType switch
            {
                207 => 86668u, // Iron Ore
                209 => 86668u, // Iron Ore
                210 => 86670u, // Tungsten Ore
                211 => 86670u, // Tungsten Ore
                213 => 86671u, // Titanium Ore
                215 => 86671u, // Titanium Ore
                218 => 86674u, // Uranium Ore
                222 => 86674u, // Uranium Ore
                223 => 86621u, // Dark Crystite
                71 => 82628u,  // Melded Crystite
                // Synthetic node types added 22/09 for the 4 classic-crafting resources with no
                // real SDB vein (see ResourceVeinService.PredefinedVeins synthetic block + claude
                // project doc thumper-resource-verification.md). Kept in sync with that list even
                // though this switch is currently unreachable in practice (SampleVeinAtPosition
                // always returns Valid=true with a non-empty Composition, so the caller's "if
                // (survey.Valid && survey.Composition.Length > 0)" branch is always taken).
                900101 => 86669u, // Tungsten Bars (real name confirmed 22/09)
                900102 => 86672u, // Titanium Bars (real name confirmed 22/09)
                900103 => 86676u, // Tungsten Plating (real name confirmed 22/09)
                900104 => 86678u, // Titanium Plating (real name confirmed 22/09)
                _ => 30404u    // Sifted Earth
            };
            var rewardOre = (uint)(baseOre * progressRatio);
            if (rewardOre > 0)
            {
                RewardWithResource(oreResourceId, rewardOre);
                totalOreAwarded += rewardOre;
                rewardsList.Add(new()
                {
                    Unk = 0,
                    Boosted = 0,
                    SdbId = oreResourceId,
                    Quantity = (ushort)Math.Min(ushort.MaxValue, rewardOre),
                    Quality = 0,
                    Module1 = 0,
                    Module2 = 0,
                });

                compositionList.Add(new ResourceCompositionData
                {
                    ItemTypeId = oreResourceId,
                    ResourceQuality = 200,
                    Percent = 1.0f
                });
            }
        }

        var completedEvt = new ResourceNodeCompletedEvent
        {
            ResourceNodeId = _thumper.AeroEntityId,
            ThumpingCharacterInfo = _thumper.ThumpingCharacterInfo,
            Completion = progressRatio,
            Destroyed = 0,
            ScanId = 0,
            Unk9 = 0,
            Quantity = totalOreAwarded,
            Composition = compositionList.ToArray()
        };

        float thumperHpRatio = _thumper.MaxHealth > 0 ? ((float)_thumper.CurrentHealth / _thumper.MaxHealth) : 1.0f;

        var displayRewards = new DisplayRewards
        {
            ResourceTargetId = new EntityId { Backing = 0 },
            Experience = expReward,
            Reputations = [],
            Rewards1 = [.. rewardsList],
            Rewards2 = [],
            Stats =
            [
                new StatInfo
                {
                    NameId = 10290, // CAPACITY
                    Type = StatInfo.StatType.Percent,
                    Value = progressRatio,
                    Unk3 = string.Empty,
                },
                new StatInfo
                {
                    NameId = 342160, // TRACKER_THUMPER_HEALTH
                    Type = StatInfo.StatType.Percent,
                    Value = thumperHpRatio,
                    Unk3 = string.Empty,
                }
            ],
            Unk1 = 0,
            IndexId = 1,
            DisplayQuality = 0,
            ScreenType = 0,
            ResourceTargetType = 0,
            TitleTextId = 11861, // THUMPER_RETURNED
        };

        foreach (var p in Participants)
        {
            if (p?.NetChannels != null && p.CharacterEntity != null && p.NetChannels.ContainsKey(ChannelType.ReliableGss))
            {
                p.CharacterEntity.AddExperience(expReward, rewardType: (byte)XpRewardType.FromEncounter);
                Systems.Economy.EconomyRewards.OnActivity(p, Systems.Economy.RewardSource.Thumper);
                p.NetChannels[ChannelType.ReliableGss].SendMessage(completedEvt, p.CharacterEntity.EntityId);
                p.NetChannels[ChannelType.ReliableGss].SendMessage(displayRewards, p.CharacterEntity.EntityId);
            }
        }

        Shard.EncounterMan?.StopUpdatingEncounter(this);

        Shard.EntityMan?.Remove(_thumper);

        base.OnSuccess();
    }

    /// <summary>The thumper is destroyed. Remove the attackers and the thumper.</summary>
    public override void OnFailure()
    {
        CleanupAttackers();

        Shard.EncounterMan?.StopUpdatingEncounter(this);

        Shard.EntityMan?.Remove(_thumper);

        base.OnFailure();
    }

    /// <summary>
    ///     Spawns attack waves while the thumper drills. The waves grow with
    ///     the wave number. Each wave spawns on a ring around the thumper.
    ///     One half of each wave gets an order to attack the thumper. The
    ///     other half uses the default AI behavior, which prefers players.
    /// </summary>
    private void TrySpawnWave(ulong currentTime)
    {
        HiveSite hive = null;
        var influence = Shard.Hives != null ? Shard.Hives.InfluenceAt(_thumper.Position, out hive) : 0f;

        if (_nextWaveAt == 0)
        {
            // Near a hive center, the first eruption comes fast
            _nextWaveAt = currentTime + (influence > 0.4f ? HiveFirstWaveDelayMs : FirstWaveDelayMs);
            return;
        }

        if (currentTime < _nextWaveAt)
        {
            return;
        }

        if (Shard.EntityMan == null || Shard.AI == null)
        {
            return;
        }

        // A position nearer to the hive center gives faster waves
        var interval = WaveIntervalMs - (ulong)((WaveIntervalMs - HiveWaveIntervalMs) * influence);
        _nextWaveAt = currentTime + interval;
        _waveNumber++;

        // Remove the ids of attackers that no longer exist
        _attackerIds.RemoveAll(id => Shard.Entities == null || !Shard.Entities.ContainsKey(id));

        var beacon = SDBInterface.GetResourceNodeBeacon(_thumper.BeaconType);
        var tier = beacon != null && beacon.Tier > 0 ? (uint)beacon.Tier : 1u;
        var isSquad = _thumper.Scale >= 0.9f;

        var baseMaxAlive = isSquad ? (MaxAliveAttackers * 2) : MaxAliveAttackers;
        var maxAlive = baseMaxAlive;
        if (hive != null && influence > 0f)
        {
            maxAlive = Math.Max(baseMaxAlive, (int)(hive.Burst * influence));
        }

        var budget = maxAlive - _attackerIds.Count;
        var waveSize = Math.Min(Math.Min(2 + _waveNumber + (int)(tier * 2) + (int)(influence * 12), isSquad ? 24 : HiveMaxWaveSize), budget);

        for (var i = 0; i < waveSize; i++)
        {
            // Threat escalation: Workers/Toxic Aranha -> Sieger -> Melded Aranha -> Spitting Thresher -> Chosen Incursion
            uint typeId = (i % 2 == 0) ? CrystiteAranhaWorker : ToxicAranha;
            if (_waveNumber >= 2 && i == 0)
            {
                typeId = CrystiteAranhaSieger;
            }
            else if (_waveNumber >= 3 && i == 1 && tier >= 2)
            {
                typeId = MeldedAranha;
            }
            else if (_waveNumber >= 4 && i <= 2)
            {
                typeId = SpittingThresher;
            }
            else if (_waveNumber >= 5 && isSquad && i == 0)
            {
                typeId = ChosenIncursionPatrol;
            }

            var angle = Rng.NextDouble() * Math.PI * 2;
            var radius = SpawnRadiusMin + ((float)Rng.NextDouble() * (SpawnRadiusMax - SpawnRadiusMin));
            var offset = new Vector3((float)Math.Cos(angle) * radius, (float)Math.Sin(angle) * radius, 0.5f);

            // Put the spawn ring on the terrain. The thumper Z plus a flat
            // offset is wrong when the thumper is on a slope.
            var spawnPosition = _thumper.Position + offset;
            var ground = Shard.Physics?.GetGroundHeight(spawnPosition);
            if (ground.HasValue)
            {
                spawnPosition.Z = ground.Value + 0.5f;
            }

            var attacker = Shard.EntityMan.SpawnCharacter(typeId, spawnPosition);
            _attackerIds.Add(attacker.EntityId);

            if (i % 2 == 0)
            {
                Shard.AI.IssueOrder(attacker.EntityId, new AttackEntityOrder(_thumper.EntityId));
            }
        }
    }

    private void AutoEnrollNearbyDefenders()
    {
        if (Shard?.Clients == null || _thumper == null)
        {
            return;
        }

        foreach (var client in Shard.Clients.Values)
        {
            if (client?.CharacterEntity != null && client.CharacterEntity.IsAlive &&
                Vector3.Distance(client.CharacterEntity.Position, _thumper.Position) <= DefenderProximityRadius)
            {
                Participants.Add(client);
            }
        }
    }

    private void CleanupAttackers()
    {
        foreach (var id in _attackerIds)
        {
            Shard.EntityMan.Remove(id);
        }
    }

    /// <summary>
    /// PIN RECONSTRUCTION (0.7/0.8 extraction rules): splits a thumper's ore capacity across the ore
    /// types present in the vein, in proportion to the vein composition, so that the awarded total is
    /// exactly <paramref name="capacity"/>. Crystite is excluded - in open beta it is a separate yield
    /// paid at the thumper's own flat tier rate, not a slice of the ore capacity. Rounding remainder
    /// goes to the richest ore type, so no capacity is lost to truncation.
    /// </summary>
    public static Dictionary<uint, uint> DistributeOre(uint capacity, IReadOnlyList<ResourceCompositionData> composition, uint crystiteResourceId = 10)
    {
        var result = new Dictionary<uint, uint>();
        if (capacity == 0 || composition == null || composition.Count == 0)
        {
            return result;
        }

        var ores = composition.Where(r => r.ItemTypeId != crystiteResourceId).ToList();
        if (ores.Count == 0)
        {
            return result;
        }

        var totalWeight = ores.Sum(r => r.Percent > 0 ? r.Percent : 1.0f);
        if (totalWeight <= 0f)
        {
            totalWeight = ores.Count;
        }

        uint awarded = 0;
        var richestId = ores.OrderByDescending(r => r.Percent).First().ItemTypeId;

        foreach (var r in ores)
        {
            var weight = (r.Percent > 0 ? r.Percent : 1.0f) / totalWeight;
            var amount = (uint)(capacity * weight);
            if (result.TryGetValue(r.ItemTypeId, out var existing))
            {
                result[r.ItemTypeId] = existing + amount;
            }
            else
            {
                result[r.ItemTypeId] = amount;
            }

            awarded += amount;
        }

        if (awarded < capacity)
        {
            result[richestId] += capacity - awarded;
        }

        return result;
    }

    public static (uint capacity, uint crystite, uint xp) GetAuthenticThumperProfile(uint beaconType, float scale = 0.5f)
    {
        // PIN RECONSTRUCTION (user decision, BUG-0075): the 0.7/0.8 open beta system is
        // authoritative for thumpers. Beacons 3701-3708 are the open beta personal/squad tiers, so
        // their tier and class come from that table and are NOT overridden by whatever the shipped
        // 1.7 client SDB says - the shipped DB carries the later, rebalanced values.
        var isOpenBetaBeacon = beaconType is >= 3701 and <= 3708;
        var beacon = isOpenBetaBeacon ? null : SDBInterface.GetResourceNodeBeacon(beaconType);
        var tier = isOpenBetaBeacon
            ? ((beaconType - 3701u) % 4u + 1u)
            : (beacon != null && beacon.Tier > 0 ? (uint)beacon.Tier : 1u);
        var isSquad = isOpenBetaBeacon ? beaconType >= 3705 : scale >= 0.9f;

        if (isSquad)
        {
            uint baseOre = tier switch { 1 => 350u, 2 => 600u, 3 => 900u, _ => 1250u };
            uint baseCrystite = tier switch { 1 => 3500u, 2 => 8000u, 3 => 15000u, _ => 25000u };
            uint baseExp = tier switch { 1 => 3500u, 2 => 7000u, 3 => 12000u, _ => 20000u };
            return (baseOre, baseCrystite, baseExp);
        }
        else
        {
            uint baseOre = tier switch { 1 => 250u, 2 => 400u, 3 => 650u, _ => 1000u };
            uint baseCrystite = tier switch { 1 => 500u, 2 => 1200u, 3 => 2500u, _ => 4000u };
            uint baseExp = tier switch { 1 => 1200u, 2 => 2400u, 3 => 4000u, _ => 6000u };
            return (baseOre, baseCrystite, baseExp);
        }
    }
}