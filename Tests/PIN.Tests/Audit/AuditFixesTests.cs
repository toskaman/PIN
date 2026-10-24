using System.Numerics;
using GameServer.Entities.Character;
using GameServer.Enums;
using GameServer.StaticDB.Records.apt;
using GameServer.StaticDB.Records.aptfs;
using GameServer.StaticDB.Records.customdata;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.Activation;
using GameServer.Systems.Aptitude.Commands.Damage;
using GameServer.Systems.Aptitude.Commands.Duration;
using GameServer.Systems.Aptitude.Commands.Hostility;
using GameServer.Systems.Aptitude.Commands.Other;
using GameServer.Systems.Aptitude.Commands.Requirement;
using GameServer.Systems.Combat;
using GameServer.Systems.NpcDeath;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>Regression tests for the ability/item audit fixes (no SDB needed).</summary>
public class AuditFixesTests
{
    private static (FakeShard Shard, CharacterEntity Character) NewCharacter()
    {
        var shard = new FakeShard { CurrentTimeLong = 100_000 };
        var c = new CharacterEntity(shard, 5001);
        shard.Entities[c.EntityId] = c;
        return (shard, c);
    }

    [Fact]
    public void InstantActivation_ResolvesCooldownRegop_AndStoresCategoryAndGlobal()
    {
        var (shard, c) = NewCharacter();
        var ctx = new Context(shard, c) { AbilityId = 900, InitTime = shard.CurrentTime, Register = 30f };
        var cmd = new InstantActivationCommand(new InstantActivationCommandDef { LocalCooldown = 1000, DurationRegop = (byte)Operand.MULTIPLY, Category = 84, CategoryCooldown = 1000, GlobalCooldown = 300 });
        var r = new CommandResult();
        cmd.Execute(ctx, ref r);

        Assert.True(r.Success);
        Assert.True(ctx.ActivationCommitted);
        Assert.Equal(shard.CurrentTime + 30_000u, c.AbilityCooldowns[900]);   // 1000 ms x 30 (item stat seconds)
        Assert.Equal(shard.CurrentTime + 30_000u, c.CategoryCooldowns[84]);
        Assert.Equal(shard.CurrentTime + 300u, c.GlobalCooldownEnd);
    }

    [Fact]
    public void TimeCooldown_FailsWhileCategoryCooldownRuns()
    {
        var (shard, c) = NewCharacter();
        c.CategoryCooldowns[84] = shard.CurrentTime + 5000;
        var ctx = new Context(shard, c) { AbilityId = 901, InitTime = shard.CurrentTime };
        var cmd = new TimeCooldownCommand(new TimeCooldownCommandDef { Category = 84, CheckCategory = 1, CheckLocal = 1, CheckGlobal = 1 });
        var r = new CommandResult();
        cmd.Execute(ctx, ref r);
        Assert.False(r.Success);

        c.CategoryCooldowns[84] = shard.CurrentTime - 1;
        r = new CommandResult();
        cmd.Execute(ctx, ref r);
        Assert.True(r.Success);
    }

    [Fact]
    public void ReplenishableDuration_ExpiresUnlessReplenished()
    {
        var (shard, c) = NewCharacter();
        var state = new EffectState { LastReplenishTime = shard.CurrentTime };
        var ctx = new Context(shard, c) { EffectState = state, Register = float.NaN };
        var cmd = new ReplenishableDurationCommand(new ReplenishableDurationCommandDef { Id = 1 });

        var r = new CommandResult();
        cmd.Execute(ctx, ref r);
        Assert.True(r.Success);

        // pass 9: an effect never replenished lives 10 s (retail capture: 5487 9347–9559 ms over 10 runs, 12231 10680 ms)
        shard.CurrentTimeLong += 9000;
        r = new CommandResult();
        cmd.Execute(ctx, ref r);
        Assert.True(r.Success);

        shard.CurrentTimeLong += 2000;
        r = new CommandResult();
        cmd.Execute(ctx, ref r);
        Assert.False(r.Success);

        state.LastReplenishTime = shard.CurrentTime; // replenished by an aura tick
        r = new CommandResult();
        cmd.Execute(ctx, ref r);
        Assert.True(r.Success);

        ctx.Register = 2f; // item-stat duration in seconds
        shard.CurrentTimeLong += 2500;
        r = new CommandResult();
        cmd.Execute(ctx, ref r);
        Assert.False(r.Success);
    }

    [Fact]
    public void RegisterTimedTrigger_GivesDurationlessEffectsALifetime()
    {
        var (shard, c) = NewCharacter();
        var effect = new Effect { Data = new StatusEffectData { Id = 8248, MaxStackCount = 1 } };
        var ctx = new Context(shard, c) { ExecutionHint = ExecutionHint.ApplyEffect };
        var state = c.AddEffect(effect, ctx);
        ctx.EffectState = state;

        var cmd = new RegisterTimedTriggerCommand(new RegisterTimedTriggerCommandDef { Id = 1 });
        var r = new CommandResult();
        cmd.Execute(ctx, ref r);
        Assert.True(r.Success);
        Assert.Equal(shard.CurrentTimeLong + RegisterTimedTriggerCommand.CrowdControlImmunityMs, state.ExpireAt); // 8248 = snare immunity

        shard.Abilities.ProcessTarget(c, shard.CurrentTimeLong + 1000);
        Assert.Contains(c.GetActiveEffects(), e => e?.Effect.Id == 8248);

        shard.Abilities.ProcessTarget(c, state.ExpireAt);
        Assert.DoesNotContain(c.GetActiveEffects(), e => e?.Effect.Id == 8248);

        // Effects that have their own DURATION chain are left alone.
        var timed = new EffectState { Effect = new Effect { Data = new StatusEffectData { Id = 1 }, DurationChain = new Chain { Commands = [] } } };
        var ctx2 = new Context(shard, c) { ExecutionHint = ExecutionHint.ApplyEffect, EffectState = timed };
        cmd.Execute(ctx2, ref r);
        Assert.Equal(0ul, timed.ExpireAt);
    }

    [Fact]
    public void HostilityHack_FlagsNpcWhileEffectIsActive()
    {
        var (shard, npc) = NewCharacter();
        Assert.False(npc.IsPlayerControlled);
        var ctx = new Context(shard, npc) { ExecutionHint = ExecutionHint.ApplyEffect };
        var cmd = new HostilityHackCommand(new HostilityHackCommandDef { Id = 1 });
        var r = new CommandResult();
        cmd.Execute(ctx, ref r);
        Assert.True(r.Success);
        Assert.True(npc.IsHostilityHacked);

        foreach (var pair in ctx.Actives)
        {
            pair.Key.OnRemove(ctx, pair.Value);
        }

        Assert.False(npc.IsHostilityHacked);
    }

    [Fact]
    public void UnlockCerts_GrantsReconstructedCertificate_AndGuardThenFails()
    {
        var shard = new FakeShard { CurrentTimeLong = 100_000 };
        var player = new TestPlayer(shard);
        var c = new CharacterEntity(shard, 5101);
        c.Player = player;
        player.CharacterEntity = c;
        shard.Entities[c.EntityId] = c;
        GameServer.StaticDB.ReconstructedUnlocks.Set([new GameServer.StaticDB.ReconstructedUnlocks.Entry { Id = 913667, Group = "certificate", Ids = [4457] }]);

        var guard = new RequireHasCertificateCommand(new RequireHasCertificateCommandDef { Id = 1, CertificateId = 4457, Negate = 1 });
        var unlock = new GameServer.Systems.Aptitude.Commands.Unlock.UnlockCertsCommand(new UnlockCertsCommandDef { Id = 913667 });
        var ctx = new Context(shard, c);

        var r = new CommandResult();
        guard.Execute(ctx, ref r);
        Assert.True(r.Success);
        r = new CommandResult();
        unlock.Execute(ctx, ref r);
        Assert.True(r.Success);
        Assert.True(c.HasUnlock("certificate", 4457));

        r = new CommandResult();
        guard.Execute(ctx, ref r);
        Assert.False(r.Success); // retail: a recipe powerup cannot be used twice
    }

    [Fact]
    public void DamageTaken_StatModifier_ReducesIncomingDamage()
    {
        var (shard, c) = NewCharacter();
        shard.Damage = new DamageSystem(shard.EventBus, shard, new StandardNpcDeathRules());
        c.SetMaxHealth(1000, true);
        c.AddStatModifier(1, new ActiveStatModifier { Stat = AptitudeStat.DamageTaken, Multi = 0.5f });

        shard.Damage.ApplyDamage(c, 200);
        Assert.Equal(900, c.CurrentHealth);

        c.AddStatModifier(1, new ActiveStatModifier { Stat = AptitudeStat.DamageTaken, Multi = 0f }); // invulnerable
        shard.Damage.ApplyDamage(c, 200);
        Assert.Equal(900, c.CurrentHealth);
    }

    [Fact]
    public void InflictDamage_DoesNotSplashOntoAlliesOrCaster()
    {
        var (shard, caster) = NewCharacter();
        shard.Damage = new DamageSystem(shard.EventBus, shard, new StandardNpcDeathRules());
        caster.SetMaxHealth(1000, true);
        var target = new CharacterEntity(shard, 5002) { Position = new Vector3(1, 0, 0) };
        target.SetMaxHealth(1000, true);
        var ally = new CharacterEntity(shard, 5003) { Position = new Vector3(1.5f, 0, 0) };
        ally.SetMaxHealth(1000, true);
        shard.Entities[target.EntityId] = target;
        shard.Entities[ally.EntityId] = ally;

        var ctx = new Context(shard, caster);
        ctx.Targets.Push(target);
        var r = new CommandResult();
        new InflictDamageCommand(new InflictDamageCommandDef { Damagepoints = 100, Splashrange = 5 }).Execute(ctx, ref r);

        Assert.Equal(900, target.CurrentHealth);
        Assert.Equal(1000, ally.CurrentHealth);
        Assert.Equal(1000, caster.CurrentHealth);
    }

    [Fact]
    public void StatRequirement_HealthBelowPercent()
    {
        var (shard, c) = NewCharacter();
        c.SetMaxHealth(1000, true);
        var cmd = new StatRequirementCommand(new StatRequirementCommandDef { Stat1 = (ushort)AptitudeStat.Health, Stat2 = (ushort)AptitudeStat.MaxHealth, Value = 50, Lessthan = 1 });
        var r = new CommandResult();
        cmd.Execute(new Context(shard, c), ref r);
        Assert.False(r.Success);

        c.SetCurrentHealth(400);
        r = new CommandResult();
        cmd.Execute(new Context(shard, c), ref r);
        Assert.True(r.Success);
    }

    [Fact]
    public void ConsumeItem_ConsumesTheActivatingItem_NotTheCommandId()
    {
        var (shard, c) = NewCharacter();
        var ctx = new Context(shard, c) { ItemSdbId = 0 };
        var r = new CommandResult();
        new ConsumeItemCommand(new ConsumeItemCommandDef { Id = 123456 }).Execute(ctx, ref r);
        Assert.True(r.Success);           // nothing activated it: nothing to consume
        Assert.False(ctx.ItemConsumed);
    }

    [Fact]
    public void AptitudeTargets_CanBeModifiedWhileEnumerated()
    {
        var (shard, c) = NewCharacter();
        var targets = new AptitudeTargets(c);
        foreach (var t in targets)
        {
            targets.Push(t);
        }

        Assert.Equal(2, targets.Count);
    }
}
