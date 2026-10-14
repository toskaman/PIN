using System;
using System.IO;
using System.Linq;
using System.Numerics;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.StaticDB.Records.aptfs;
using GameServer.StaticDB.Records.customdata;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.Target;
using GameServer.Systems.Aptitude.Commands.Unlock;
using GameServer.Systems.Spawners;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using PIN.Tests.TestHelpers;
using WebHost.ClientApi.Accounts;
using WebHost.ClientApi.Characters;
using WebHost.ClientApi.Characters.Models;
using WebHost.ClientApi.Controllers;
using WebHost.InGameApi.Controllers;
using Xunit;

namespace PIN.Tests.Audit;

public class AuditAdvancedImplementationsTests
{
    private static (FakeShard Shard, CharacterEntity Character) NewCharacter()
    {
        var shard = new FakeShard { CurrentTimeLong = 100_000 };
        var c = new CharacterEntity(shard, 7001);
        shard.Entities[c.EntityId] = c;
        return (shard, c);
    }

    [Fact]
    public void UnlockTitlesCommand_Updates_Character_StaticInfo_TitleId()
    {
        var (shard, c) = NewCharacter();
        var ctx = new Context(shard, c) { AbilityId = 1234, InitTime = shard.CurrentTime };
        var cmd = new UnlockTitlesCommand(new UnlockTitlesCommandDef { TitleId = 42 });
        var result = new CommandResult();

        cmd.Execute(ctx, ref result);

        Assert.True(result.Success);
        Assert.Equal((ushort)42, c.StaticInfo.TitleId);
    }

    [Fact]
    public void TargetByObjectTypeCommand_Filters_Projectile_BaseAptitudeEntity()
    {
        var (shard, c) = NewCharacter();
        var ctx = new Context(shard, c) { AbilityId = 1235, InitTime = shard.CurrentTime };
        
        var characterTarget = new CharacterEntity(shard, 7002);
        var deployableTarget = new DeployableEntity(shard, 7003, 372, 0);
        
        ctx.Targets = new AptitudeTargets([characterTarget, deployableTarget]);

        var cmd = new TargetByObjectTypeCommand(new TargetByObjectTypeCommandDef
        {
            Character = 1,
            Deployable = 0,
            Vehicle = 0,
            Tinyobject = 0,
            Projectile = 0
        });

        var result = new CommandResult();
        cmd.Execute(ctx, ref result);

        Assert.True(result.Success);
        Assert.Single(ctx.Targets);
        Assert.Contains(characterTarget, ctx.Targets);
    }

    [Fact]
    public void AmbientSpawnerService_Tick_ShortCircuits_When_Clients_Count_Is_Zero()
    {
        var shard = new FakeShard { CurrentTimeLong = 100_000 };
        var spawner = new AmbientSpawnerService(shard, shard.EventBus);
        spawner.RegisterSpawnPoint(new AmbientSpawnPoint
        {
            MonsterTypeId = 101,
            Position = new Vector3(10, 20, 30),
            PendingRespawn = true,
            RespawnAtTimeLong = 90_000
        });

        // 0 clients connected
        Assert.Empty(shard.Clients);

        // Tick should immediately return without spawning
        spawner.Tick(0.1, shard.CurrentTimeLong, default);

        Assert.Empty(shard.Entities);
    }

    [Fact]
    public void TradePurchase_WithoutAuthoritativePrice_DoesNotGrantVisualsOrBagItem()
    {
        var repo = new CharactersRepository();
        var created = repo.CreateCharacter(new CharacterCreate
        {
            Name = "TradeTester_" + Random.Shared.Next(1000, 9999),
            Gender = "male",
            StartClassId = 76164
        });

        var controller = new AccountsController(repo);

        var originalHead = repo.GetCharacter(created.CharacterGuid)!.Visuals.Head.Id;
        var originalBagCount = repo.GetBag(created.CharacterGuid)!.Items.Length;

        // Catalog prices are placeholders; no currency debit or entitlement transaction exists.
        var headId = TradeController.AllHeads[1];
        var res1 = controller.TradePurchase(created.CharacterGuid.ToString(), new TradePurchaseReq { ProductId = headId });
        Assert.Equal(503, Assert.IsType<ObjectResult>(res1).StatusCode); // round 6: game-server priced; no game server here

        var updated = repo.GetCharacter(created.CharacterGuid);
        Assert.NotNull(updated);
        Assert.Equal(originalHead, updated.Visuals.Head.Id);

        // 2. Purchase Head Accessory
        var accId = TradeController.AllHeadAccessories.First(id => !TradeController.AllHeads.Contains(id));
        var res2 = controller.TradePurchase(created.CharacterGuid.ToString(), new TradePurchaseReq { ProductId = accId });
        Assert.Equal(503, Assert.IsType<ObjectResult>(res2).StatusCode);

        updated = repo.GetCharacter(created.CharacterGuid);
        Assert.NotNull(updated);
        Assert.False(updated.Visuals.HeadAccessories.Any(a => a.Id == (int)accId));

        // 3. Purchase Generic Item (bag)
        uint generalItemId = 85001;
        var res3 = controller.TradePurchase(created.CharacterGuid.ToString(), new TradePurchaseReq { ProductId = generalItemId });
        Assert.Equal(503, Assert.IsType<ObjectResult>(res3).StatusCode);

        var bag = repo.GetBag(created.CharacterGuid);
        Assert.NotNull(bag);
        Assert.Equal(originalBagCount, bag.Items.Length);
        Assert.False(bag.Items.OfType<WebHost.ClientApi.Characters.Models.Items>().Any(i => i.ItemSdbId == generalItemId));
    }

    [Fact]
    public void AbuseReportController_Persists_Report_Line()
    {
        var controller = new AbuseReportController
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            }
        };

        var uniqueReason = "TestAbuseReason_" + Guid.NewGuid();
        var res = controller.SubmitAbuseReport(new AbuseReportReq
        {
            ReportedCharacterName = "BadPlayer",
            Reason = uniqueReason
        });

        Assert.NotNull(res);

        var serverDataDir = Path.Combine(AppContext.BaseDirectory, "ServerData");
        if (!Directory.Exists(serverDataDir))
        {
            serverDataDir = Path.Combine(Directory.GetCurrentDirectory(), "ServerData");
        }
        var filePath = Path.Combine(serverDataDir, "abuse_reports.jsonl");

        Assert.True(File.Exists(filePath));
        var content = File.ReadAllText(filePath);
        Assert.Contains(uniqueReason, content);
    }
}
