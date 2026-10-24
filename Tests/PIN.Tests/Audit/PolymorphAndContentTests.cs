using System;
using System.Linq;
using AeroMessages.GSS.Character;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.NPC;
using GameServer.Systems.Aptitude.Commands.Other;
using GameServer.Systems.Aptitude.Commands.Unlock;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>AUDIT pass 3: polymorph consumables (NPCEquipMonster / EquipLoadout) and emote unlocks (UnlockContent).</summary>
public class PolymorphAndContentTests
{
    private static CharacterEntity NewCharacter(FakeShard shard, ulong id)
    {
        var c = new CharacterEntity(shard, id);
        shard.Entities[c.EntityId] = c;
        c.SetStaticInfo(new StaticInfoData
        {
            DisplayName = "Tester",
            UniqueName = "tester",
            CharInfoId = 2,
            HeadAccessories = [],
            Visuals = new VisualsBlock { Decals = [], Gradients = [], Colors = [], Palettes = [], Patterns = [], OrnamentGroupIds = [], CziMapAssetIds = [], MorphWeights = [], Overlays = [] },
            ArmyTag = string.Empty,
        });
        c.ApplyLoadout(new CharacterLoadout { ChassisID = 76331 });
        return c;
    }

    [Fact]
    public void NPCEquipMonster_ChosenFiendPolymorph_EndsWithTheEffect()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        var shard = new FakeShard { CurrentTimeLong = 100_000 };
        var c = NewCharacter(shard, 5301);

        var cmd = new NPCEquipMonsterCommand(new NPCEquipMonsterCommandDef { Id = 1629483 });
        var ctx = new Context(shard, c) { Self = c, ExecutionHint = ExecutionHint.ApplyEffect };
        var r = new CommandResult();
        cmd.Execute(ctx, ref r);

        Assert.True(r.Success);
        Assert.Equal(3251u, c.PolymorphMonsterId); // "Player Chosen Fiend"
        Assert.Equal(3251u, c.StaticInfo.CharacterTypeId);
        Assert.Equal("Tester", c.StaticInfo.DisplayName);
        Assert.Equal(143851u, c.CurrentLoadout.ChassisID);
        Assert.True(ctx.Actives.ContainsKey(cmd));

        ((ICommand)cmd).OnRemove(ctx, ctx.Actives[cmd]);
        Assert.False(c.IsPolymorphed);
        Assert.Equal(0u, c.StaticInfo.CharacterTypeId);
        Assert.Equal(76331u, c.CurrentLoadout.ChassisID);
    }

    [Fact]
    public void EquipLoadout_PolymorphBattleframe_KeptByMonster_AndRevertedByRemoveChain()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        var shard = new FakeShard { CurrentTimeLong = 100_000 };
        var c = NewCharacter(shard, 5302);
        var ctx = new Context(shard, c) { Self = c, ExecutionHint = ExecutionHint.ApplyEffect };

        // "Polymorph: Turret Bot, Developer": APPLY = EquipLoadout 1105307 + NPCEquipMonster 1105306, REMOVE = 1105308
        var r = new CommandResult();
        new EquipLoadoutCommand(new EquipLoadoutCommandDef { Id = 1105307 }).Execute(ctx, ref r);
        Assert.Equal(122649u, c.CurrentLoadout.ChassisID); // "Polymorph: Turret Bot Battleframe"
        new NPCEquipMonsterCommand(new NPCEquipMonsterCommandDef { Id = 1105306 }).Execute(ctx, ref r);
        Assert.Equal(345u, c.StaticInfo.CharacterTypeId);
        Assert.Equal(122649u, c.CurrentLoadout.ChassisID);

        new NPCEquipMonsterCommand(new NPCEquipMonsterCommandDef { Id = 1105308 }).Execute(new Context(shard, c) { Self = c, ExecutionHint = ExecutionHint.RemoveEffect }, ref r);
        Assert.False(c.IsPolymorphed);
        Assert.Equal(76331u, c.CurrentLoadout.ChassisID);
    }

    [Fact]
    public void UnlockContent_EmoteUnlock_IsStoredServerSide()
    {
        var shard = new FakeShard { CurrentTimeLong = 100_000 };
        var c = new CharacterEntity(shard, 5303);
        var player = new TestPlayer(shard);
        c.Player = player;
        player.CharacterEntity = c;
        shard.Entities[c.EntityId] = c;
        GameServer.StaticDB.ReconstructedUnlocks.Set([new GameServer.StaticDB.ReconstructedUnlocks.Entry { Id = 1207781, Group = "emotes", Ids = [1402] }]);

        var r = new CommandResult();
        new UnlockContentCommand(new UnlockContentCommandDef { Id = 1207781 }).Execute(new Context(shard, c), ref r);

        Assert.True(r.Success);
        Assert.True(c.HasUnlock("emotes", 1402)); // Emote Unlock: Cutthroat
        Assert.Contains("emotes", CharacterEntity.ServerOnlyUnlockGroups);
    }

    [Fact]
    public void TinyObjectCreate_UsesReconstructedType_AndSpawnEffectReadsCreatorStats()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        var shard = new FakeShard { CurrentTimeLong = 100_000 };
        var c = NewCharacter(shard, 5304);

        // Smoke Screen (Recon): TinyObjectCreate 1634373 has no type in the aptgss dump; reconstructed → TinyObject 91
        Assert.Equal(91u, GameServer.StaticDB.TinyObjectCreateParams.TypeFor(1634373));
        var cmd = new GameServer.Systems.Aptitude.Commands.TinyObject.TinyObjectCreateCommand(new TinyObjectCreateCommandDef { Id = 1634373 });
        var ctx = new Context(shard, c) { Self = c };
        var r = new CommandResult();
        cmd.Execute(ctx, ref r);

        Assert.True(r.Success);
        var tiny = Assert.Single(c.OwnedTinyObjects);
        Assert.Equal(91u, tiny.Info.Id);
        Assert.Contains(tiny.GetActiveEffects(), e => e.Effect.Id == tiny.SpawnEffectId);
        Assert.Same(c, tiny.GetActiveEffects().First(e => e.Effect.Id == tiny.SpawnEffectId).Context.Initiator);
    }

    [Fact]
    public void TemporaryEquipment_ChemicalSprayer_ReplacesSecondaryUntilTheEffectEnds()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        var shard = new FakeShard { CurrentTimeLong = 100_000 };
        var c = NewCharacter(shard, 5305);
        c.CurrentLoadout.SlottedItems[LoadoutSlotType.Secondary] = 77668; // Stock Sticky Grenade Launcher
        c.CurrentLoadout.ItemAttributes[1096] = 15000; // Accord Chemical Sprayer Duration

        var cmd = new GameServer.Systems.Aptitude.Commands.Self.TemporaryEquipmentCommand(new TemporaryEquipmentCommandDef { Id = 1224674 });
        var ctx = new Context(shard, c) { Self = c, ExecutionHint = ExecutionHint.ApplyEffect };
        var r = new CommandResult();
        cmd.Execute(ctx, ref r);

        Assert.Equal(77932u, c.CurrentLoadout.SlottedItems[LoadoutSlotType.Secondary]); // Accord Chemical Sprayer I
        Assert.Equal(15000f, c.GetItemAttribute(1096)); // the frame's stats are kept

        ((ICommand)cmd).OnRemove(ctx, ctx.Actives[cmd]);
        Assert.Equal(77668u, c.CurrentLoadout.SlottedItems[LoadoutSlotType.Secondary]);
    }

    [Fact]
    public void TemporaryEquipment_StormChamber_EquipsTheWeaponModuleUntilTheEffectEnds()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        // pass 9: consumable "Storm Chamber" (77205, ability 35027, effect 2959 for 15 min) → weapon module
        // "Basic Storm Chamber" (77440), whose module ability 35215 applies effect 3364: SetWeaponDamageType 35 (Energy)
        var entry = GameServer.StaticDB.TemporaryEquipmentParams.Get(415558);
        Assert.NotNull(entry);
        Assert.Equal(77440u, entry!.ItemId);
        Assert.Equal("WeaponModule", entry.Slot);
        Assert.Equal(77441u, GameServer.StaticDB.TemporaryEquipmentParams.Get(415545)?.ItemId); // Thermal → Basic Thermal Chamber - 10%
        Assert.Equal(77442u, GameServer.StaticDB.TemporaryEquipmentParams.Get(415567)?.ItemId); // Chemical → Basic Chemical Chamber
        Assert.Equal(77443u, GameServer.StaticDB.TemporaryEquipmentParams.Get(669240)?.ItemId); // Heavy Melding → Heavy Melding Chamber - 10%

        var shard = new FakeShard { CurrentTimeLong = 100_000 };
        var c = NewCharacter(shard, 5316);
        var primary = (c.CurrentLoadout.SlottedItems.TryGetValue(LoadoutSlotType.Primary, out var p1) ? p1 : 0u);
        var cmd = new GameServer.Systems.Aptitude.Commands.Self.TemporaryEquipmentCommand(new TemporaryEquipmentCommandDef { Id = 415558 });
        var ctx = new Context(shard, c) { Self = c, ExecutionHint = ExecutionHint.ApplyEffect };
        var r = new CommandResult();
        cmd.Execute(ctx, ref r);

        Assert.True(r.Success);
        Assert.Contains(c.GetActiveEffects(), e => e?.Effect.Id == 3364);
        Assert.Equal((byte)35, c.WeaponDamageTypeOverrides[byte.MaxValue]);
        Assert.Equal(primary, (c.CurrentLoadout.SlottedItems.TryGetValue(LoadoutSlotType.Primary, out var p2) ? p2 : 0u)); // the weapon is not replaced

        ((ICommand)cmd).OnRemove(ctx, ctx.Actives[cmd]);
        Assert.DoesNotContain(c.GetActiveEffects(), e => e?.Effect.Id == 3364);
        Assert.False(c.WeaponDamageTypeOverrides.ContainsKey(byte.MaxValue));
    }

    [Fact]
    public void TemporaryEquipment_GliderChallengeAndGlowingOrb_GiveTheirNamedWeapons()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        // pass 9: effect 8552 (TemporaryEquipment 844262) is applied through 8559 ← 9289 ← 9287 ← 8558 from ability 38143
        // 'Glider Challenge GliderPAD Launch Method' → weapon 'Glider Challenge AR' (118230), primary (SwitchWeapon 2);
        // players could shoot optional targets during the glider challenge (Steam forum)
        var glider = GameServer.StaticDB.TemporaryEquipmentParams.Get(844262);
        Assert.Equal(118230u, glider?.ItemId);
        Assert.Equal("Primary", glider?.Slot);
        Assert.Equal(118287u, GameServer.StaticDB.TemporaryEquipmentParams.Get(842019)?.ItemId); // Glowing Orb Interact → Glowing Orb Weapon

        // frame skills reviewed as "own weapon kept": Mammoth Shield Wall, PvP Eruption Rifle
        Assert.Null(GameServer.StaticDB.TemporaryEquipmentParams.Get(1581244));
        Assert.Null(GameServer.StaticDB.TemporaryEquipmentParams.Get(1606561));
    }

    [Fact]
    public void NPCSpawn_Decoy_SpawnsReconstructedMonster_AndTheChainTargetsIt()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        var shard = new FakeShard { CurrentTimeLong = 100_000 };
        var c = NewCharacter(shard, 5306);
        c.SetPosition(new System.Numerics.Vector3(10, 20, 30));

        // Recon Decoy: NPCSpawn 1141646 has no monster in the aptgss dump; reconstructed → 1032 'Decoy NPC'
        Assert.Equal(1032u, GameServer.StaticDB.NpcSpawnParams.MonsterFor(1141646));
        var ctx = new Context(shard, c) { Self = c, ExecutionHint = ExecutionHint.ApplyEffect };
        ctx.Targets = new AptitudeTargets();
        var r = new CommandResult();
        new NPCSpawnCommand(new NPCSpawnCommandDef { Id = 1141646 }).Execute(ctx, ref r);

        Assert.True(r.Success);
        var decoy = Assert.IsType<CharacterEntity>(Assert.Single(ctx.Targets));
        Assert.Equal(1032u, decoy.TypeId);
        Assert.NotSame(c, decoy);
    }

    [Fact]
    public void NPCSpawn_Clones_AreSpreadByRepositionClones()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        var shard = new FakeShard { CurrentTimeLong = 100_000 };
        var c = NewCharacter(shard, 5307);
        var ctx = new Context(shard, c) { Self = c, ExecutionHint = ExecutionHint.ApplyEffect, InitPosition = new System.Numerics.Vector3(100, 100, 0) };
        ctx.Targets = new AptitudeTargets();
        var r = new CommandResult();
        foreach (uint id in new uint[] { 1520093, 1520092, 1520091 })
        {
            new NPCSpawnCommand(new NPCSpawnCommandDef { Id = id }).Execute(ctx, ref r);
        }

        new RepositionClonesCommand(new RepositionClonesCommandDef()).Execute(ctx, ref r);
        var clones = ctx.Targets.OfType<CharacterEntity>().ToList();
        Assert.Equal(3, clones.Count);
        Assert.Equal(3, clones.Select(x => (System.Math.Round(x.Position.X, 2), System.Math.Round(x.Position.Y, 2))).Distinct().Count());
        Assert.All(clones, x => Assert.InRange(System.Numerics.Vector2.Distance(new(x.Position.X, x.Position.Y), new(100, 100)), 2.9f, 3.1f));
    }

    [Fact]
    public void DeployableSpawn_SupplyStation_UsesReconstructedType()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;

        // Engineer Supply Station: DeployableSpawn 899520 has no type in the aptgss dump; reconstructed → deployable 683
        Assert.Equal(683u, GameServer.StaticDB.DeployableSpawnParams.TypeFor(899520));
        var shard = new FakeShard { CurrentTimeLong = 100_000 };
        var c = NewCharacter(shard, 5308);
        var ctx = new Context(shard, c) { Self = c };
        var r = new CommandResult();
        new GameServer.Systems.Aptitude.Commands.Deployable.DeployableSpawnCommand(new DeployableSpawnCommandDef { Id = 899520 }).Execute(ctx, ref r);
        Assert.Contains(shard.Entities.Values, e => e is GameServer.Entities.Deployable.DeployableEntity d && d.Type == 683);
    }

    [Fact]
    public void DeployableAbilities_RunWithTheOwnerAsInitiator_AsInTheRetailCapture()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        var shard = new FakeShard { CurrentTimeLong = 100_000 };
        var c = NewCharacter(shard, 5309);

        // Heavy Turret - Rank I (3117) spawn ability 39415: 3918 and 757 are applied without override (retail initiator:
        // the owner), 8281 with OverrideInitiator (retail initiator: the turret itself)
        var turret = shard.EntityMan.SpawnDeployable(3117, new System.Numerics.Vector3(10, 10, 0), System.Numerics.Quaternion.Identity, c, true);
        Assert.NotNull(turret);
        var fx = turret.GetActiveEffects().Where(e => e?.Effect != null).ToDictionary(e => e.Effect.Id, e => e.Context.Initiator);
        Assert.Same(c, fx[3918]);
        Assert.Same(c, fx[757]);
        Assert.Same(turret, fx[8281]);
    }

    [Fact]
    public void BoostConsumable_GrantsTheGainStatusEffect_AndTheGainSlotsCombineLikeRetail()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        var shard = new FakeShard { CurrentTimeLong = 100_000 };
        var c = NewCharacter(shard, 5310);

        // "XP Boost 20%, 1 hour" (cmd 674080) → statusfx 2791 (stat 28 ×1.2) for one hour
        var r = new CommandResult();
        new GameServer.Systems.Aptitude.Commands.Effect.ApplyPermanentEffectCommand(new ApplyPermanentEffectCommandDef { Id = 674080 }).Execute(new Context(shard, c) { Self = c }, ref r);
        Assert.True(c.HasUnlock("statusfx", 2791));
        Assert.True(c.UnlockExpiry.ContainsKey("statusfx:2791"));
        Assert.Equal(1.2f, c.GetGainModifier(GainKind.Xp, GainSlot.Boost).Value, 3);

        // retail founder bonuses 2754/2755/2756 (stat 32 ×1.05/1.1/1.15): only the highest counts (XpPermanentModifier 1.15)
        c.GrantUnlocks("statusfx", [2754u, 2755u, 2756u]);
        Assert.Equal((2756u, 1.15f), (c.GetGainModifier(GainKind.Xp, GainSlot.Permanent).EffectId, (float)Math.Round(c.GetGainModifier(GainKind.Xp, GainSlot.Permanent).Value, 3)));

        // retail RewardInfo: 4 XP at ×1.15 → bonus 1, 29 → 4, 14 → 2 (the boost is removed first to measure the slot alone)
        c.Unlocks["statusfx"].Remove(2791);
        foreach (var e in c.GetActiveEffects().Where(e => e?.Effect?.Id == 2791).ToList())
        {
            shard.Abilities.DoRemoveEffect(c, 2791);
        }

        Assert.Equal(1u, c.GainBonus(GainKind.Xp, 4));
        Assert.Equal(4u, c.GainBonus(GainKind.Xp, 29));
        Assert.Equal(2u, c.GainBonus(GainKind.Xp, 14));
    }

    [Fact]
    public void DailyRewardPowerup_GrantsTheSameStatusEffectsAsTheRetailRoll()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        var shard = new FakeShard { CurrentTimeLong = 100_000 };
        var c = NewCharacter(shard, 5311);

        // retail roll 96769 "+10% XP, CY, and Reputation for the next 60 minutes" (ability 37619) → statusfx 7479, 6878,
        // 6917 for 3600 s in the 2016 capture
        Assert.Contains(GameServer.StaticDB.DailyRewardPool.Items, e => e.ItemId == 96769 && e.AbilityId == 37619);
        shard.Abilities.ExecuteAbility(shard, c, 37619, shard.CurrentTime, new AptitudeTargets());
        foreach (uint fx in new uint[] { 6878, 6917, 7479 })
        {
            Assert.True(c.HasUnlock("statusfx", fx), $"statusfx {fx}");
        }

        Assert.Equal(1.1f, c.GetGainModifier(GainKind.Xp, GainSlot.Zone).Value, 3);
        Assert.Equal(1.1f, c.GetGainModifier(GainKind.Money, GainSlot.Zone).Value, 3);
        Assert.Equal(1.1f, c.GetGainModifier(GainKind.Reputation, GainSlot.Zone).Value, 3);
    }

    [Fact]
    public void TartCandy_AppliesTheRetailTwentyPercentCrystiteGain()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        var shard = new FakeShard { CurrentTimeLong = 100_000 };
        var c = NewCharacter(shard, 5312);

        // Valentine's 2016 tooltip "V: Tart Candy — 20% Crystite Gain": cmd 1421285 → effect 14035 (stat 30 ×1.2, 30 min)
        var r = new CommandResult();
        new GameServer.Systems.Aptitude.Commands.Effect.ApplyPermanentEffectCommand(new ApplyPermanentEffectCommandDef { Id = 1421285 }).Execute(new Context(shard, c) { Self = c }, ref r);
        Assert.Contains(c.GetActiveEffects(), e => e?.Effect?.Id == 14035);
        Assert.Equal(1.2f, c.GetGainModifier(GainKind.Money, GainSlot.Boost).Value, 3);
        Assert.Equal(20u, c.GainBonus(GainKind.Money, 100));
    }

    [Fact]
    public void ExperimentalStimulants_LockTheUserOutForTwentyFourHours()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        var shard = new FakeShard { CurrentTimeLong = 100_000 };
        var c = NewCharacter(shard, 5313);

        // pass 7: "Inject Experimental Stimulants" refuses characters that have 8347 (ConditionalBranch); its else branch's
        // ApplyPermanentEffect grants 8347 for 24 h (forums: "only use the item once each 24 hour period")
        var r = new CommandResult();
        new GameServer.Systems.Aptitude.Commands.Effect.ApplyPermanentEffectCommand(new ApplyPermanentEffectCommandDef { Id = 833553 }).Execute(new Context(shard, c) { Self = c }, ref r);
        Assert.True(c.HasUnlock("statusfx", 8347));
        uint now = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        Assert.InRange(c.UnlockExpiry["statusfx:8347"], now + 86400 - 120, now + 86400 + 120);
        Assert.Contains(c.GetActiveEffects(), e => e?.Effect?.Id == 8347);
    }

    [Fact]
    public void WintertideLogAndPresent_GrantTheSmallXpBoost()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        var shard = new FakeShard { CurrentTimeLong = 100_000 };
        var c = NewCharacter(shard, 5314);

        // pass 7: Wintertide Log (warmth 10004 at 5 stacks) → 10005, Present (effect 10017) → 10016: stat 47 ×1.05
        foreach (var (cmd, fx) in new (uint, uint)[] { (963192, 10005), (1109446, 10016) })
        {
            var r = new CommandResult();
            new GameServer.Systems.Aptitude.Commands.Effect.ApplyPermanentEffectCommand(new ApplyPermanentEffectCommandDef { Id = cmd }).Execute(new Context(shard, c) { Self = c }, ref r);
            Assert.True(c.HasUnlock("statusfx", fx), $"statusfx {fx}");
        }

        Assert.Equal(1.05f, c.GetGainModifier(GainKind.Xp, GainSlot.Event).Value, 3);
        Assert.Equal(5u, c.GainBonus(GainKind.Xp, 100));
    }

    [Fact]
    public void TimedDailyReward_RollsTheRetailItemOfEachStage()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        // 2016 capture and forum: first playtime reward 124612 (+10% CY 15 min), second 96769 (+10% XP/CY/Rep 60 min)
        Assert.Equal(124612u, GameServer.StaticDB.DailyRewardPool.ForStage(0)!.ItemId);
        Assert.Equal(96769u, GameServer.StaticDB.DailyRewardPool.ForStage(1)!.ItemId);
        Assert.Contains(GameServer.StaticDB.DailyRewardPool.Items, e => e.ItemId == GameServer.StaticDB.DailyRewardPool.ForStage(2, new Random(1))!.ItemId);
    }

    [Fact]
    public void NpcSpawn_TriageDroneAndCallDownTiki_SpawnTheirChassisMonsters()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        Assert.Equal(2954u, GameServer.StaticDB.NpcSpawnParams.MonsterFor(1317811)); // Rescue Drone, "Triage Drone Battleframe"
        Assert.Equal(569u, GameServer.StaticDB.NpcSpawnParams.MonsterFor(171357)); // Boon Boon, "Tiki Guy Pet Battleframe 1"
    }

    [Fact]
    public void StatModifierOp5_BelowOne_ReducesLikeTheItemTexts()
    {
        // pass 8: Op 5 keeps the strongest modifier; below 1 it used to do nothing ("Damage Taken -15%" was a no-op)
        static ActiveStatModifier Op5(float v) => new() { Multi = v, Cap = v, HasCap = true };
        Assert.Equal(0.85f, CharacterEntity.FoldStatModifier(1f, Op5(0.85f)), 3);
        Assert.Equal(0.85f, CharacterEntity.FoldStatModifier(CharacterEntity.FoldStatModifier(1f, Op5(0.9f)), Op5(0.85f)), 3);
        Assert.Equal(0.85f, CharacterEntity.FoldStatModifier(CharacterEntity.FoldStatModifier(1f, Op5(0.85f)), Op5(0.9f)), 3);
        Assert.Equal(1.2f, CharacterEntity.FoldStatModifier(CharacterEntity.FoldStatModifier(1f, Op5(1.05f)), Op5(1.2f)), 3);
        Assert.Equal(1.2f, CharacterEntity.FoldStatModifier(CharacterEntity.FoldStatModifier(1f, Op5(1.2f)), Op5(1.05f)), 3);
    }

    [Fact]
    public void Enhancers_ApplyTheirItemDescriptionsForOneHour()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        var shard = new FakeShard { CurrentTimeLong = 100_000 };
        var c = NewCharacter(shard, 5315);

        // pass 8: item descriptions — The Militant "Damage Dealt +15%, Damage Taken -15%, last for 1 hour" (12758),
        // The Wind Runner "+20% Movement Speed" (12759), HKM Enhancer "+25% HKM Ability Charge Up Speed" (12757, stat 56)
        foreach (var (cmd, fx) in new (uint, uint)[] { (1336402, 12758), (1336412, 12759), (1564485, 12757) })
        {
            var r = new CommandResult();
            new GameServer.Systems.Aptitude.Commands.Effect.ApplyPermanentEffectCommand(new ApplyPermanentEffectCommandDef { Id = cmd }).Execute(new Context(shard, c) { Self = c }, ref r);
            Assert.True(c.HasUnlock("statusfx", fx), $"statusfx {fx}");
            uint now = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            Assert.InRange(c.UnlockExpiry[$"statusfx:{fx}"], now + 3600 - 120, now + 3600 + 120);
        }

        Assert.Equal(0.85f, c.GetCurrentStatModifierValue(GameServer.Enums.AptitudeStat.DamageTaken), 3);
        Assert.Equal(1.15f, c.GetCurrentStatModifierValue(GameServer.Enums.AptitudeStat.DamageDealt), 3);
        Assert.Equal(1.2f, c.GetCurrentStatModifierValue(GameServer.Enums.AptitudeStat.Speed), 3);
    }

    [Fact]
    public void NpcSpawn_CallDownTurret_SpawnsTheFriendlyTurretGunner()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        // deployables 2303 / 2439 (DefaultFaction 1) run it: 2169 'Turret' f1, not the invisible zone-event 3138 f2
        Assert.Equal(2169u, GameServer.StaticDB.NpcSpawnParams.MonsterFor(724112));
    }

    [Fact]
    public void ModifyPermission_GliderPadEffects_MatchTheRetailPermissionFlags()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        // pass 8, retail capture: effect 3419 (glider launch) turns weapon / abilities / jetpack off, 3758 turns the weapon
        // off for ~0.4 s, 3418 (gliding) turns glider + glider HUD on (the community values, unchanged)
        var launch = new uint[] { 1508702, 1508703, 1508705 }.Select(GameServer.StaticDB.CustomDBInterface.GetModifyPermissionCommandDef).ToList();
        Assert.All(launch, d => Assert.NotNull(d));
        Assert.Contains(launch, d => d.Weapon == false);
        Assert.Contains(launch, d => d.Abilities == false);
        Assert.Contains(launch, d => d.Jetpack == false);
        Assert.Equal(false, GameServer.StaticDB.CustomDBInterface.GetModifyPermissionCommandDef(367312)?.Weapon);
        Assert.Equal(true, GameServer.StaticDB.CustomDBInterface.GetModifyPermissionCommandDef(1508828)?.Glider);
        Assert.Equal(true, GameServer.StaticDB.CustomDBInterface.GetModifyPermissionCommandDef(1508827)?.GliderHud);

        var shard = new FakeShard { CurrentTimeLong = 100_000 };
        var c = NewCharacter(shard, 5316);
        c.SetPermissionFlag(AeroMessages.GSS.Character.Controller.PermissionFlagsData.CharacterPermissionFlags.weapon, true);
        var cmd = new GameServer.Systems.Aptitude.Commands.Self.ModifyPermissionCommand(GameServer.StaticDB.CustomDBInterface.GetModifyPermissionCommandDef(367312));
        var r = new CommandResult();
        var ctx = new Context(shard, c) { Self = c };
        cmd.Execute(ctx, ref r);
        Assert.False(c.CurrentPermissions[AeroMessages.GSS.Character.Controller.PermissionFlagsData.CharacterPermissionFlags.weapon]);
        cmd.OnRemove(ctx, null);
        Assert.True(c.CurrentPermissions[AeroMessages.GSS.Character.Controller.PermissionFlagsData.CharacterPermissionFlags.weapon]);
    }
}
