using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using AeroMessages.GSS.Character;
using GameServer;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.Systems.WeaponSim;
using Serilog;
using Shared.Udp;
using Xunit;

namespace PIN.Tests.Combat;

/// <summary>
/// Release gate 2026-09-28: server-side cadence and magazine bound for FireWeaponProjectile.
/// </summary>
public class WeaponFireGateTests
{
    [Fact]
    public void SustainedFireAtSdbRate_IsAccepted()
    {
        var gate = new WeaponFireGate();
        gate.Reset(1, 0);
        for (uint i = 0; i < 200; i++)
        {
            uint t = 10_000 + (i * 100);
            Assert.Equal(WeaponFireVerdict.Accepted, gate.TryFire(t, t, msPerBurst: 100, callsPerBurst: 1, callsPerClip: 0));
        }
    }

    [Fact]
    public void FireFasterThanSdbRate_IsRejectedAfterBurstAllowance()
    {
        var gate = new WeaponFireGate();
        gate.Reset(1, 0);
        int accepted = 0;
        for (uint i = 0; i < 50; i++)
        {
            uint t = 10_000 + (i * 20); // 5x the allowed rate
            if (gate.TryFire(t, t, 100, 1, 0) == WeaponFireVerdict.Accepted)
            {
                accepted++;
            }
        }

        // 1000 ms of client time at 100 ms/burst with 25 % tolerance plus the 3-shot allowance.
        Assert.InRange(accepted, 10, 17);
    }

    [Fact]
    public void ForgedClientTimestamps_CannotOutrunServerClock()
    {
        var gate = new WeaponFireGate();
        gate.Reset(1, 0);
        int accepted = 0;
        for (uint i = 0; i < 200; i++)
        {
            // Client claims 100 ms per shot but all packets arrive within the same server second.
            if (gate.TryFire(10_000 + (i * 100), 50_000, 100, 1, 0) == WeaponFireVerdict.Accepted)
            {
                accepted++;
            }
        }

        Assert.InRange(accepted, 10, 20);
    }

    [Fact]
    public void IdleTime_DoesNotBankShots()
    {
        var gate = new WeaponFireGate();
        gate.Reset(1, 0);
        Assert.Equal(WeaponFireVerdict.Accepted, gate.TryFire(1_000, 1_000, 100, 1, 0));
        int accepted = 0;
        for (uint i = 0; i < 500; i++)
        {
            // Ten minutes idle, then forged timestamps in one server instant.
            if (gate.TryFire(2_000 + (i * 100), 601_000, 100, 1, 0) == WeaponFireVerdict.Accepted)
            {
                accepted++;
            }
        }

        Assert.InRange(accepted, 3, 40);
    }

    [Fact]
    public void LagBunchedPackets_WithinOneSecond_AreAccepted()
    {
        var gate = new WeaponFireGate();
        gate.Reset(1, 0);
        for (uint i = 0; i < 10; i++)
        {
            Assert.Equal(WeaponFireVerdict.Accepted, gate.TryFire(1_000 + (i * 100), 1_000 + (i * 100), 100, 1, 0));
        }

        // 900 ms spike: the next nine shots arrive in one server tick.
        for (uint i = 10; i < 19; i++)
        {
            Assert.Equal(WeaponFireVerdict.Accepted, gate.TryFire(1_000 + (i * 100), 2_800, 100, 1, 0));
        }
    }

    [Fact]
    public void ClipExhaustion_RequiresReload()
    {
        int perClip = WeaponFireGate.CallsPerClip(baseClipSize: 30, ammoPerBurst: 1, clipRegenMs: 0, msBurstDuration: 0, roundsPerBurst: 1);
        Assert.Equal(30, perClip);
        var gate = new WeaponFireGate();
        gate.Reset(1, 0);
        int limit = (int)(perClip * WeaponFireGate.ClipToleranceFactor) + WeaponFireGate.ClipToleranceShots;
        for (int i = 0; i < limit; i++)
        {
            Assert.Equal(WeaponFireVerdict.Accepted, gate.TryFire((uint)(1_000 + i), 1_000, 0, 1, perClip));
        }

        Assert.Equal(WeaponFireVerdict.RejectedClipExhausted, gate.TryFire(5_000, 5_000, 0, 1, perClip));
        gate.OnReload();
        Assert.Equal(WeaponFireVerdict.Accepted, gate.TryFire(5_001, 5_001, 0, 1, perClip));
    }

    [Theory]
    [InlineData(0, 1, 0)]
    [InlineData(30, 0, 0)]
    [InlineData(30, 1, 250)]
    public void UnboundedClips_AreNotLimited(int clip, int ammoPerBurst, int regenMs)
        => Assert.Equal(0, WeaponFireGate.CallsPerClip((ushort)clip, (sbyte)ammoPerBurst, (uint)regenMs, 0, 1));

    [Fact]
    public void BurstDurationWeapon_CountsEachRoundCall()
    {
        Assert.Equal(3, WeaponFireGate.CallsPerBurst(msBurstDuration: 150, roundsPerBurst: 3));
        Assert.Equal(1, WeaponFireGate.CallsPerBurst(0, 8)); // shotgun: one call, eight pellets
        Assert.Equal(30, WeaponFireGate.CallsPerClip(30, 3, 0, 150, 3));

        var gate = new WeaponFireGate();
        gate.Reset(1, 0);
        for (uint burst = 0; burst < 20; burst++)
        {
            for (uint round = 0; round < 3; round++)
            {
                uint t = 1_000 + (burst * 500) + (round * 50);
                Assert.Equal(WeaponFireVerdict.Accepted, gate.TryFire(t, t, 500, 3, 0));
            }
        }
    }
}

[Collection("StaticDB")]
public class WeaponFireGateIntegrationTests
{
    [Fact]
    public void WeaponSim_RejectsRapidFire_WithoutCreatingProjectiles()
    {
        var dbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";
        Assert.True(File.Exists(dbPath), $"Retail static DB missing: {dbPath}");
        var db = new FauFau.Formats.StaticDB();
        db.Read(dbPath);
        SDBInterface.Init(db);

        var ammoId = Enumerable.Range(1, ushort.MaxValue).First(id => SDBInterface.GetAmmo((uint)id) != null);
        using var shard = new Shard(60.0, 1, new GameServerSettings { ZoneId = 448, LoadMapsCollision = false }, new NullPacketSender(), new LoggerConfiguration().CreateLogger());
        var character = new CharacterEntity(shard, 0x2001);
        var cache = new CharacterEntity.ActiveWeaponDetails[3, 2];
        cache[1, 0] = new CharacterEntity.ActiveWeaponDetails
        {
            Weapon = new WeaponTemplateResult { AmmoId = (ushort)ammoId, Range = 50, DamagePerRound = 10, MsPerBurst = 500, RoundsPerBurst = 1, BaseClipSize = 4, AmmoPerBurst = 1 },
            WeaponId = 3,
            Attributes = new Dictionary<ushort, float>()
        };
        typeof(CharacterEntity).GetField("_weaponDetailsCache", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(character, cache);
        character.WeaponIndex = new WeaponIndexData { Index = 1 };

        var results = Enumerable.Range(0, 6).Select(i => shard.WeaponSim.OnFireWeaponProjectile(character, (uint)(1000 + (i * 10)), Vector3.UnitX)).ToArray();

        Assert.Equal(new[] { true, true, true, false, false, false }, results);
        Assert.Equal(WeaponFireVerdict.RejectedRateOfFire, shard.WeaponSim.GetLastFireVerdict(character.EntityId));
        Assert.Equal(3, shard.ProjectileSim.DetonateProjectiles(character, (uint)ammoId));
    }

    private sealed class NullPacketSender : IPacketSender
    {
        public Task<bool> SendAsync(Memory<byte> packet, IPEndPoint endPoint) => Task.FromResult(true);
    }
}
