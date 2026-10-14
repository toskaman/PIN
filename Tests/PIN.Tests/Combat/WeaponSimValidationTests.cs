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

[Collection("StaticDB")]
public class WeaponSimValidationTests
{
    [Fact]
    public void MissingWeaponAmmo_DoesNotCrashOrCreateProjectile()
    {
        var dbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";
        Assert.True(File.Exists(dbPath), $"Retail static DB missing: {dbPath}");
        var db = new FauFau.Formats.StaticDB();
        db.Read(dbPath);
        SDBInterface.Init(db);

        using var shard = new Shard(60.0, 1, new GameServerSettings { ZoneId = 448, LoadMapsCollision = false }, new NullPacketSender(), new LoggerConfiguration().CreateLogger());
        var character = new CharacterEntity(shard, 0x1000);
        var weapon = new WeaponTemplateResult { AmmoId = ushort.MaxValue, Range = 50, DamagePerRound = 10 };
        Assert.Null(SDBInterface.GetAmmo(weapon.AmmoId));

        var cache = new CharacterEntity.ActiveWeaponDetails[3, 2];
        cache[1, 0] = new CharacterEntity.ActiveWeaponDetails
        {
            Weapon = weapon,
            WeaponId = 1,
            Attributes = new Dictionary<ushort, float>()
        };
        typeof(CharacterEntity).GetField("_weaponDetailsCache", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(character, cache);
        character.WeaponIndex = new WeaponIndexData { Index = 1 };

        Assert.Null(Record.Exception(() => shard.WeaponSim.OnFireWeaponProjectile(character, 1000, Vector3.UnitX)));
        Assert.Equal(0, shard.ProjectileSim.DetonateProjectiles(character, 0));
    }

    [Fact]
    public void ExistingWeaponAmmo_StillCreatesProjectile()
    {
        var dbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";
        Assert.True(File.Exists(dbPath), $"Retail static DB missing: {dbPath}");
        var db = new FauFau.Formats.StaticDB();
        db.Read(dbPath);
        SDBInterface.Init(db);

        var ammoId = Enumerable.Range(1, ushort.MaxValue)
            .First(id => SDBInterface.GetAmmo((uint)id) != null);
        using var shard = new Shard(60.0, 1, new GameServerSettings { ZoneId = 448, LoadMapsCollision = false }, new NullPacketSender(), new LoggerConfiguration().CreateLogger());
        var character = new CharacterEntity(shard, 0x1001);
        var cache = new CharacterEntity.ActiveWeaponDetails[3, 2];
        cache[1, 0] = new CharacterEntity.ActiveWeaponDetails
        {
            Weapon = new WeaponTemplateResult { AmmoId = (ushort)ammoId, Range = 50, DamagePerRound = 10 },
            WeaponId = 2,
            Attributes = new Dictionary<ushort, float>()
        };
        typeof(CharacterEntity).GetField("_weaponDetailsCache", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(character, cache);
        character.WeaponIndex = new WeaponIndexData { Index = 1 };

        shard.WeaponSim.OnFireWeaponProjectile(character, 1001, Vector3.UnitX);
        Assert.Equal(1, shard.ProjectileSim.DetonateProjectiles(character, (uint)ammoId));
    }

    private sealed class NullPacketSender : IPacketSender
    {
        public Task<bool> SendAsync(Memory<byte> packet, IPEndPoint endPoint) => Task.FromResult(true);
    }
}
