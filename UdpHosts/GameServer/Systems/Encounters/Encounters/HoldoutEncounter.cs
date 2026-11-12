#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using GameServer.Enums;
using Serilog;

namespace GameServer.Systems.Encounters.Encounters;

/// <summary>
/// Round 9 (2026-09-29): Holdout: Jericho (zone 1163), rebuilt from the retail texts in the SDB:
/// <list type="bullet">
/// <item>748513: "Defend the repulsor from the enemy as long as you can. The longer you keep the repulsor operational,
/// the more assets we can recover. When you don't think you can hold out any longer, get on one of the extraction
/// dropships we'll periodically send you."</item>
/// <item>748517: "That's a good haul. Get on the drop ship to extract and get paid, or stay here and attempt to defend
/// the repulsor for another round to get even greater rewards. You've got 30 seconds to decide."</item>
/// <item>748518: "Melding Repulsor is under attack."</item>
/// </list>
/// Update 1.6 notes (MMOBomb): endless Chosen waves; after each wave cash out or risk another wave.
/// Rewards are banked per wave and paid only on extraction; a destroyed repulsor loses the bank. Wave sizes, reward
/// amounts and repulsor health are reconstruction values. Repulsor = SDB monster 2349 "Repulsor AI", dropship = 2937
/// "Accord Dropship".
/// </summary>
public class HoldoutEncounter : BaseEncounter
{
    private static readonly ILogger Logger = Log.ForContext<HoldoutEncounter>();

    public static readonly uint[] ChosenWave = [1196, 1196, 543, 484, 2066];

    public const uint RepulsorMonsterId = 2349;
    public const uint DropshipMonsterId = 2937;
    public const ulong DecisionWindowMs = 30_000;
    public const int RepulsorMaxHealth = 20_000;
    public const int DamagePerMobPerSecond = 40;
    public const float ExtractRadius = 10f;

    private readonly List<ulong> _alive = [];
    private ulong _nextWaveAt;
    private ulong _decisionEndsAt;
    private ulong _lastDamageTick;
    private ulong _dropshipId;
    private ulong _repulsorId;
    private bool _warned;

    public HoldoutEncounter(IShard shard, ulong entityId, Vector3 repulsor)
        : base(shard, entityId, [])
    {
        Repulsor = repulsor;
        RepulsorHealth = RepulsorMaxHealth;
        _repulsorId = Shard.EntityMan?.SpawnCharacter(RepulsorMonsterId, repulsor)?.EntityId ?? 0;
        _nextWaveAt = Shard.CurrentTimeLong + DecisionWindowMs;
        Shard.EncounterMan?.StartUpdatingEncounter(this);
    }

    public Vector3 Repulsor { get; }

    public Vector3 ExtractionPoint => Repulsor + new Vector3(15f, 0f, 0f);

    public int Wave { get; private set; }

    public int RepulsorHealth { get; private set; }

    public bool Failed { get; private set; }

    public uint BankedXp { get; private set; }

    public uint BankedCrystite { get; private set; }

    public bool ExtractionOpen => _decisionEndsAt != 0;

    public int WaveSize => 4 + (2 * Wave);

    /// <summary>Update 1.7 (26 Apr 2016, Steam): Jericho rewards "per round, with increases ... every five rounds" and is level 45.</summary>
    public static double RoundTierMultiplier(int wave) => 1.0 + (0.5 * (Math.Max(1, wave) - 1) / 5);

    public static uint WaveXp(int wave) => (uint)((1000 + (500 * wave)) * RoundTierMultiplier(wave));

    public static uint WaveCrystite(int wave) => (uint)((300 + (150 * wave)) * RoundTierMultiplier(wave));

    public override void OnUpdate(ulong currentTime)
    {
        if (Failed)
        {
            return;
        }

        foreach (var c in Shard.Clients.Values)
        {
            if (c.CharacterEntity != null)
            {
                Participants.Add(c);
            }
        }

        _alive.RemoveAll(id => !Shard.Entities.TryGetValue(id, out var e) || (e is Entities.Character.CharacterEntity ch && ch.CurrentHealth <= 0));

        // Chosen near the repulsor wear it down.
        if (_alive.Count > 0 && currentTime - _lastDamageTick >= 1000)
        {
            _lastDamageTick = currentTime;
            int attackers = _alive.Count(id => Shard.Entities.TryGetValue(id, out var e) && Vector3.Distance(e.Position, Repulsor) <= 25f);
            if (attackers > 0)
            {
                DamageRepulsor(attackers * DamagePerMobPerSecond);
            }
        }

        if (Wave > 0 && _alive.Count == 0 && _nextWaveAt == 0 && _decisionEndsAt == 0)
        {
            WaveCleared(currentTime);
        }

        if (_decisionEndsAt != 0)
        {
            foreach (var p in Participants.ToList())
            {
                if (p.CharacterEntity != null && Vector3.Distance(p.CharacterEntity.Position, ExtractionPoint) <= ExtractRadius)
                {
                    Extract(p);
                }
            }

            if (currentTime >= _decisionEndsAt)
            {
                _decisionEndsAt = 0;
                RemoveDropship();
                _nextWaveAt = currentTime;
            }
        }

        if (_nextWaveAt != 0 && currentTime >= _nextWaveAt && Participants.Count > 0)
        {
            _nextWaveAt = 0;
            SpawnWave();
        }
    }

    public void DamageRepulsor(int amount)
    {
        RepulsorHealth = Math.Max(0, RepulsorHealth - amount);
        if (!_warned && RepulsorHealth < RepulsorMaxHealth)
        {
            _warned = true;
            Broadcast("[HOLDOUT] Melding Repulsor is under attack.");
        }

        if (RepulsorHealth == 0)
        {
            Failed = true;
            Broadcast($"[HOLDOUT] The repulsor has fallen. Jericho is lost - unextracted assets ({BankedXp} XP, {BankedCrystite} Crystite) are gone.");
            BankedXp = 0;
            BankedCrystite = 0;
            foreach (var id in _alive)
            {
                Shard.EntityMan?.Remove(id);
            }

            RemoveDropship();
            if (_repulsorId != 0)
            {
                Shard.EntityMan?.Remove(_repulsorId);
                _repulsorId = 0;
            }

            OnFailure();
        }
    }

    private void WaveCleared(ulong currentTime)
    {
        BankedXp += WaveXp(Wave);
        BankedCrystite += WaveCrystite(Wave);
        _decisionEndsAt = currentTime + DecisionWindowMs;
        _warned = false;
        _dropshipId = Shard.EntityMan?.SpawnCharacter(DropshipMonsterId, ExtractionPoint)?.EntityId ?? 0;
        Broadcast($"[HOLDOUT] Wave {Wave} held - that's a good haul ({BankedXp} XP, {BankedCrystite} Crystite). Get on the drop ship to extract and get paid, or stay and defend the repulsor for another round. You've got 30 seconds to decide.");
        foreach (var p in Participants)
        {
            Shard.Missions?.OnEncounterCompleted(p, "holdout", "jericho");
        }
    }

    /// <summary>Pays the banked rewards to one player and sends them back to the open world.</summary>
    public void Extract(INetworkPlayer p)
    {
        Participants.Remove(p);
        p.CharacterEntity?.AddExperience(BankedXp, rewardType: (byte)XpRewardType.FromEncounter);
        p.Inventory?.AddItemOrResource(10, BankedCrystite);
        p.SendChat($"[HOLDOUT] Extracted after {Wave} waves: {BankedXp} XP and {BankedCrystite} Crystite.", ChatChannel.Encounter);
        Logger.Information("Holdout {Id}: player 0x{Player:X} extracted after wave {Wave}", EntityId, p.PlayerId, Wave);
        try
        {
            p.NetChannels[ChannelType.Matrix].SendMessage(new AeroMessages.Matrix.ExitZone());
            var returnZone = p.ReturnZoneId != 0 ? p.ReturnZoneId : Controllers.GenericShard.ResolveDefaultReturnZoneId(Shard.ZoneId);
            p.EnterZone(Test.DataUtils.GetZone(returnZone));
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Holdout extraction transfer skipped");
        }
    }

    private void SpawnWave()
    {
        Wave++;
        for (int i = 0; i < WaveSize; i++)
        {
            float a = (float)(i * Math.PI * 2 / WaveSize);
            var pos = Repulsor + new Vector3(MathF.Cos(a) * 40f, MathF.Sin(a) * 40f, 0.5f);
            var ground = Shard.Physics?.GetGroundHeight(pos);
            if (ground.HasValue)
            {
                pos.Z = ground.Value + 0.5f;
            }

            var mob = Shard.EntityMan?.SpawnCharacter(ChosenWave[i % ChosenWave.Length], pos);
            if (mob != null)
            {
                _alive.Add(mob.EntityId);
                Shard.AI?.IssueOrder(mob.EntityId, new DefendPointOrder(Repulsor, 15f));
            }
        }

        Broadcast($"[HOLDOUT] Wave {Wave}: {WaveSize} Chosen incoming. Defend the repulsor!");
    }

    private void RemoveDropship()
    {
        if (_dropshipId != 0)
        {
            Shard.EntityMan?.Remove(_dropshipId);
            _dropshipId = 0;
        }
    }

    private void Broadcast(string message)
    {
        foreach (var p in Participants)
        {
            p.SendChat(message, ChatChannel.Encounter);
        }
    }
}
