using System;
using System.Linq;
using System.Numerics;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.Systems.Aptitude;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>AUDIT pass 9: regression tests for the fixes found by replaying the retail capture (ABILITY_REPLAY.md).</summary>
[Collection("StaticDB")]
public class Pass9FidelityTests
{
    private static (FakeShard Shard, CharacterEntity Ch, TestPlayer Player) NewPlayer(ulong id)
    {
        var shard = new FakeShard { CurrentTimeLong = 1_000_000 };
        var player = new TestPlayer(shard) { PlayerId = id, CharacterId = shard.GetNextGuid() };
        var ch = new CharacterEntity(shard, player.CharacterId) { Position = Vector3.Zero, AimDirection = Vector3.UnitX };
        ch.Load(new BasicCharacterData());
        ch.SetControllingPlayer(player);
        player.CharacterEntity = ch;
        player.Inventory = new CharacterInventory(shard, player, ch);
        ch.ApplyLoadout(new CharacterLoadout(new LoadoutReferenceData { LoadoutId = 1, ChassisId = 76331 }));
        shard.Entities[ch.EntityId] = ch;
        player.Ready();
        ch.EnergyParams = new AeroMessages.GSS.Character.Controller.EnergyParamsData { Max = 1000f, Delay = 0, Recharge = 1000f, Time = 1 };
        return (shard, ch, player);
    }

    private static bool Has(CharacterEntity ch, uint effect) => ch.GetActiveEffects().Any(e => e?.Effect.Id == effect);

    private static void Advance(FakeShard shard, CharacterEntity ch, int ms)
    {
        for (int t = 0; t < ms; t += 25)
        {
            shard.CurrentTimeLong += 25;
            shard.Abilities.ProcessTarget(ch, shard.CurrentTimeLong);
        }
    }

    [Fact]
    public void ImpactRemoveEffect_OfItsOwnId_InTheApplyChain_KeepsTheNewInstance()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        var (shard, ch, _) = NewPlayer(9301);
        // glider launch 3419 runs ImpactRemoveEffect(3419) in its APPLY chain; retail: it lives 647–850 ms (7 of 7)
        shard.Abilities.DoApplyEffect(3419, ch, new Context(shard, ch) { Self = ch, InitTime = shard.CurrentTime, Targets = new AptitudeTargets(), ExecutionId = Guid.NewGuid() });
        Assert.True(Has(ch, 3419));
        Advance(shard, ch, 500);
        Assert.True(Has(ch, 3419));
        Advance(shard, ch, 800);
        Assert.False(Has(ch, 3419));
    }

    [Fact]
    public void ItemModuleActions_MedicalSystemPrefix_AddsItsEffects()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        var (shard, ch, player) = NewPlayer(9302);
        // retail loadout 184538131: Medical System 129056 with module 130415 "Medical System Prefix: Adrenal/Restoring" (action 40070)
        var guid = player.Inventory.CreateItem(129056);
        player.Inventory.UpdateItemModules(guid, [130415]);
        player.Inventory.AddLoadout(new AeroMessages.GSS.Character.Event.Loadout
        {
            FrameLoadoutId = 184538131,
            LoadoutName = "Mammoth",
            LoadoutType = "battleframe",
            ChassisID = 76331,
            LoadoutConfigs =
            [
                new AeroMessages.GSS.Character.Event.LoadoutConfig { ConfigName = "pve", Items = [new AeroMessages.GSS.Character.Event.LoadoutConfig_Item { SlotIndex = (byte)LoadoutSlotType.GearMedicalSystem, ItemGUID = guid }], Visuals = [], Perks = [] },
            ],
        });
        ch.ApplyLoadout(new CharacterLoadout(player.Inventory.GetLoadoutReferenceData(184538131)));
        Assert.Equal(129056u, ch.CurrentLoadout.SlottedItems.TryGetValue(LoadoutSlotType.GearMedicalSystem, out var med) ? med : 0u);
        Assert.Equal(184538131, ch.CurrentLoadout.LoadoutID);
        Assert.Equal(new uint[] { 130415 }, player.Inventory.GetSlottedItemModules(184538131, LoadoutSlotType.GearMedicalSystem));
        Assert.Equal(40070u, SDBInterface.GetItemModule(130415)?.ActionAbilityId);
        Assert.Same(player.Inventory, ch.Player?.Inventory);

        Assert.Equal(1, shard.Abilities.RunItemModuleActions(ch, 129056, shard.CurrentTime));
        Assert.True(Has(ch, 12206)); // Adrenal: +10 % damage dealt, 5 s
        Assert.True(Has(ch, 12208)); // Restoring: energy, 3 s
        Assert.Equal(0, shard.Abilities.RunItemModuleActions(ch, 129010, shard.CurrentTime)); // not slotted
    }

    [Fact]
    public void HealthSurge_HealsAfterFrameAbilitiesOnly_ForTenSeconds()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        var (shard, ch, _) = NewPlayer(9303);
        shard.Abilities.ExecuteAbility(shard, ch, 36581, shard.CurrentTime, new AptitudeTargets()); // perk passive: RegisterAbilityTrigger
        Assert.Contains(shard.Abilities.GetTriggers(ch.EntityId), t => t.AbilityId == 36580 && t.Event == AbilityTriggerEvent.FrameAbilityActivated);

        shard.Abilities.OnAbilityActivationCommitted(ch, 0, 5, shard.CurrentTime); // auxiliary weapon: no heal (retail: 0 of 8 sword swings)
        Assert.False(Has(ch, 5487));

        shard.Abilities.OnAbilityActivationCommitted(ch, 0, 3, shard.CurrentTime); // HKM slot (retail: 10 of 10 Charges)
        Assert.True(Has(ch, 5487));
        Advance(shard, ch, 8000);
        Assert.True(Has(ch, 5487)); // retail: 9347–9559 ms
        Advance(shard, ch, 3500);
        Assert.False(Has(ch, 5487));
    }

    [Fact]
    public void EffectTicks_StartHalfAPeriodAfterApply_LikeTheRetailLifetimes()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        var (shard, ch, _) = NewPlayer(9304);
        // 12639: TimeDuration 500 ms ticked every 500 ms — retail 756–834 ms (13 of 13); ticking from the apply time gave 550 ms
        shard.Abilities.DoApplyEffect(12639, ch, new Context(shard, ch) { Self = ch, InitTime = shard.CurrentTime, Targets = new AptitudeTargets(), ExecutionId = Guid.NewGuid() });
        Advance(shard, ch, 650);
        Assert.True(Has(ch, 12639));
        Advance(shard, ch, 400);
        Assert.False(Has(ch, 12639));
    }

    [Fact]
    public void ItemInstanceStats_ApplyModulesPerLevelAndPerks_LikeRetail()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        // retail capture 2016-11-15, Mammoth loadout: RC-06 Behemoth (level 60) with "Weapon Prefix: Energy + Rate of
        // Fire/Chargeup", Rate Enhancer Mk.5, Capacity Booster Mk.7, Range Amplifier Mk.5
        var weapon = CharacterLoadout.ComputeItemInstanceAttributes(134616, [138495, 123221, 123374, 123404], null);
        Assert.Equal(125.145f, weapon[17], 0.02f);  // rate of fire: 150 / (1 + 0.47 × (24 + 10 + 0.14 × 59) / 100)
        Assert.Equal(264.368f, weapon[956], 0.02f); // magazine: 120 × (1 + 31 × 3.881 / 100)
        Assert.Equal(124f, weapon[957], 0.02f);     // range: 100 × 1.24

        // Dreadfield with Force Enhancer Mk.3 (+17 power), Precision Booster Mk.1, Gifted Radial Amplifier Mk.4
        var dreadfield = CharacterLoadout.ComputeItemInstanceAttributes(113931, [123355, 123384, 124672], null);
        Assert.Equal(1250.56f * 1.17f, dreadfield[1835], 0.2f); // damage ×1.17
        Assert.Equal(10.75f, dreadfield[2042], 0.02f);          // damage reduction: 10 × (1 + 10 × 1.5 × 0.5 / 100)
        Assert.Equal(11.4f, dreadfield[186], 0.02f);            // AoE: 10 × (1 + 20 × 0.7 / 100)

        // Dragonfly gear per_level: Jet Energy 500 + (10 + 0.15 × 49) + 2 × (20 + 0.3 × 49) = 586.75
        var refData = new LoadoutReferenceData { LoadoutId = 1, ChassisId = 76335 };
        foreach (var (slot, item) in new (LoadoutSlotType, uint)[] { (LoadoutSlotType.GearTorso, 126539), (LoadoutSlotType.GearHead, 125725), (LoadoutSlotType.GearArms, 128000), (LoadoutSlotType.GearLegs, 128730), (LoadoutSlotType.GearReactor, 127144) })
        {
            refData.SlottedItemsPvE[slot] = item;
        }

        refData.PerksPvE = [86138]; // Combat Veteran: reload / weapon swap −15
        var lo = new CharacterLoadout(refData);
        Assert.Equal(586.756f, lo.ItemAttributes[35], 0.2f);
        Assert.Equal(87.967f, lo.ItemAttributes[5], 0.2f);
        Assert.Equal(85f, lo.ItemAttributes[1370], 0.02f);
        Assert.Equal(85f, lo.ItemAttributes[1367], 0.02f);
        Assert.Equal(6.25f, lo.ItemAttributes[12], 0.02f); // no +2.5 run speed placeholder
    }

    [Fact]
    public void CaptureReplays_KeepTheirMatchCounts()
    {
        var dir = CaptureDecodeTests.OutDir("2016-11-15");
        var replay = System.IO.Path.Combine(dir, "ABILITY_REPLAY.md");
        var lifetimes = System.IO.Path.Combine(dir, "EFFECT_LIFETIME_REPLAY.md");
        if (!System.IO.File.Exists(replay) || !System.IO.File.Exists(lifetimes))
        {
            return;
        }

        // generated by CaptureAbilityReplayTests / EffectLifetimeReplayTests; the remaining differences are documented
        var m = System.Text.RegularExpressions.Regex.Match(System.IO.File.ReadAllText(replay), @"Matched (\d+) of (\d+)");
        Assert.True(m.Success && int.Parse(m.Groups[1].Value) >= 11, "ability replay regressed: " + m.Value);
        var l = System.Text.RegularExpressions.Regex.Match(System.IO.File.ReadAllText(lifetimes), @"(\d+) of (\d+) effects live");
        Assert.True(l.Success && int.Parse(l.Groups[1].Value) >= 28, "effect lifetimes regressed: " + l.Value);

        // item stats of the two retail loadouts (per-level values, instance modules, perks, character scalars)
        var (match, total, _) = CharacterStatsReplayTests.Compare();
        if (total > 0)
        {
            Assert.True(match >= total - 2, $"character stats: {match} of {total}");
        }
    }
}
