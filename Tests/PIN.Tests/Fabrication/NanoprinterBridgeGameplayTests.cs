using System.Collections.Concurrent;
using System.Linq;
using System.Reflection;
using System.Threading;
using GameServer;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.Systems.Fabrication;
using PIN.Tests.TestHelpers;
using Shared.Common.ClassicCrafting;
using Xunit;

namespace PIN.Tests.Fabrication;

/// <summary>
/// PIN RECONSTRUCTION (nanoprinter bridge): end-to-end gameplay test of the loop the nanoprinter
/// panel (MPU addon) actually drives through <see cref="FabricationBridge"/> - build a real print,
/// see it sit in the queue with a real, un-claimable timer, watch it become claimable once the
/// real wall-clock duration has elapsed, claim it, and confirm the resulting item is genuinely in
/// the player's inventory (the same <see cref="CharacterInventory.HasItem"/> proof the native
/// fabrication tests use, since that inventory is the one the client is really connected to - see
/// <see cref="ClassicCraftingInGameTests.CompleteCraft_ProducesAQualityDerivedItemInTheInventory"/>).
///
/// "Flare (Green)" (blueprint 85215) is used because it is a real entry from the client's own
/// generated catalogue with a 10s build time and no item/resource ingredients beyond crystite -
/// short enough to really sleep through instead of faking the clock, so the timer assertions below
/// are proving the real <see cref="System.DateTimeOffset.UtcNow"/>-driven gate in
/// <see cref="FabricationService.ClaimNanoprintJob"/>, not a mock of it.
/// </summary>
public class NanoprinterBridgeGameplayTests
{
    private const uint FlareGreenNanoprintId = 85215; // 10s build, 15 crystite, no other ingredients, maxParallel 20
    private const uint SinBridgeNanoprintId = 67428; // 20s build, 50 crystite, no ingredients, maxParallel 1

    [Fact]
    public void FullLifecycle_QueuesTicksAndClaimsIntoARealEquippableItem()
    {
        var (shard, player, service) = BuildRig();
        player.Inventory.AddResource(ClassicFabrication.CrystiteResourceId, 1000);

        // 1) Build: the print goes into the "in progress" queue exactly like a native FabricationStart.
        var (started, startMessage, job) = service.StartNanoprintJob(player, FlareGreenNanoprintId);
        Assert.True(started, startMessage);
        Assert.NotNull(job);

        var afterStart = service.GetBridgeJobs(player.PlayerId);
        Assert.Single(afterStart);
        Assert.Equal(job!.InstanceId, afterStart[0].InstanceId);
        Assert.False(afterStart[0].Ready, "a 10s job must not read as ready the instant it starts");

        // Crystite was really deducted, not just planned.
        Assert.Equal(985u, player.Inventory.GetResourceQuantity(ClassicFabrication.CrystiteResourceId));

        // 2) Timer: claiming before the real duration has elapsed must be refused.
        var (tooEarly, tooEarlyMessage, tooEarlyItem) = service.ClaimNanoprintJob(player, job.InstanceId);
        Assert.False(tooEarly);
        Assert.Contains("Not finished", tooEarlyMessage);
        Assert.Null(tooEarlyItem);
        Assert.Single(service.GetBridgeJobs(player.PlayerId)); // still queued, not consumed by the failed claim

        // Wait out the print's real build time (this is what the client's 0.2s TickQueue poll
        // would be counting down during) rather than faking the clock.
        Thread.Sleep(11_000);

        var afterWait = service.GetBridgeJobs(player.PlayerId);
        Assert.Single(afterWait);
        Assert.True(afterWait[0].Ready, "job should read as ready once its real FinishesAt has passed");

        // 3) Claim: retrieving a finished craft hands back a real item and empties that queue slot.
        var (claimed, claimMessage, item) = service.ClaimNanoprintJob(player, job.InstanceId);
        Assert.True(claimed, claimMessage);
        Assert.NotNull(item);
        Assert.Equal(job.OutputItemSdbId, item!.TemplateSdbId);
        Assert.True(item.MaxDurability > 0);
        Assert.Equal(item.MaxDurability, item.CurrentDurability);

        Assert.Empty(service.GetBridgeJobs(player.PlayerId)); // slot freed after collection

        // 4) Equip: the item is really in the live inventory the connected client reads from -
        // the same proof the native crafting test suite uses for "this item can be equipped".
        Assert.True(player.Inventory.HasItem(job.OutputItemSdbId));

        // Claiming the same job again must fail cleanly instead of granting a second item.
        var (reclaimed, reclaimMessage, reclaimItem) = service.ClaimNanoprintJob(player, job.InstanceId);
        Assert.False(reclaimed);
        Assert.Contains("Unknown job", reclaimMessage);
        Assert.Null(reclaimItem);
    }

    [Fact]
    public void Build_WithoutEnoughCrystite_IsRefusedAndNothingIsQueued()
    {
        var (_, player, service) = BuildRig();
        // No crystite granted at all.

        var (started, message, job) = service.StartNanoprintJob(player, FlareGreenNanoprintId);

        Assert.False(started);
        Assert.Contains("crystite", message);
        Assert.Null(job);
        Assert.Empty(service.GetBridgeJobs(player.PlayerId));
    }

    [Fact]
    public void Build_UnknownNanoprintId_FailsCleanly()
    {
        var (_, player, service) = BuildRig();
        player.Inventory.AddResource(ClassicFabrication.CrystiteResourceId, 1000);

        var (started, message, job) = service.StartNanoprintJob(player, 999_999_999);

        Assert.False(started);
        Assert.Equal("Unknown nanoprint.", message);
        Assert.Null(job);
    }

    [Fact]
    public void MaxParallel_CapsHowManyOfThePrintCanQueueAtOnce()
    {
        var (_, player, service) = BuildRig();
        player.Inventory.AddResource(ClassicFabrication.CrystiteResourceId, 1000);

        var (firstOk, _, firstJob) = service.StartNanoprintJob(player, SinBridgeNanoprintId);
        Assert.True(firstOk);
        Assert.NotNull(firstJob);

        // SIN Bridge has maxParallel 1: a second concurrent build of the same print must be refused,
        // and refusing it must not silently consume more crystite.
        var crystiteAfterFirst = player.Inventory.GetResourceQuantity(ClassicFabrication.CrystiteResourceId);
        var (secondOk, secondMessage, secondJob) = service.StartNanoprintJob(player, SinBridgeNanoprintId);

        Assert.False(secondOk);
        Assert.Contains("queue full", secondMessage);
        Assert.Null(secondJob);
        Assert.Single(service.GetBridgeJobs(player.PlayerId));
        Assert.Equal(crystiteAfterFirst, player.Inventory.GetResourceQuantity(ClassicFabrication.CrystiteResourceId));
    }

    [Fact]
    public void GetBridgeJobs_IsPerPlayer_OnePlayerNeverSeesAnothersQueue()
    {
        var shard = new FakeShard();
        shard.Fabrication = new FabricationService(shard);
        var service = (FabricationService)shard.Fabrication;

        var playerA = MakePlayer(shard, playerId: 5001, characterId: 6001);
        var playerB = MakePlayer(shard, playerId: 5002, characterId: 6002);
        playerA.Inventory.AddResource(ClassicFabrication.CrystiteResourceId, 1000);
        playerB.Inventory.AddResource(ClassicFabrication.CrystiteResourceId, 1000);

        var (aOk, _, _) = service.StartNanoprintJob(playerA, FlareGreenNanoprintId);
        Assert.True(aOk);

        Assert.Single(service.GetBridgeJobs(playerA.PlayerId));
        Assert.Empty(service.GetBridgeJobs(playerB.PlayerId));
    }

    [Fact]
    public void BridgeResolution_NeverFallsBackToAnotherPlayerInMultiplayer()
    {
        var shard = new FakeShard();
        var playerA = MakePlayer(shard, playerId: 5001, characterId: 6001);
        var playerB = MakePlayer(shard, playerId: 5002, characterId: 6002);
        playerA.CharacterId = 6001;
        playerB.CharacterId = 6002;
        var clients = new ConcurrentDictionary<uint, INetworkPlayer>();
        clients.TryAdd(1, playerA);
        clients.TryAdd(2, playerB);
        var method = typeof(FabricationBridge).GetMethod("ResolvePlayer", BindingFlags.NonPublic | BindingFlags.Static)!;

        Assert.Null(method.Invoke(null, [clients, 0ul]));
        Assert.Null(method.Invoke(null, [clients, 9999ul]));
        Assert.Same(playerB, method.Invoke(null, [clients, playerB.CharacterId]));

        clients.TryRemove(2, out _);
        Assert.Same(playerA, method.Invoke(null, [clients, 0ul]));
    }

    /// <summary>
    /// Reflection helper kept separate from the timed lifecycle test above: it is not used to
    /// fake the 10s wait (that test really sleeps), only to prove the ready/claim gate also holds
    /// for a longer, realistic derived print (600s+) without making the suite take ten minutes.
    /// </summary>
    [Fact]
    public void LongDerivedPrint_OnlyBecomesClaimableOnceItsRealFinishTimeHasPassed()
    {
        var (_, player, service) = BuildRig();
        var derived = ClassicCraftingEngine.GetAllNanoprints().Values.First(p => p.IsDerived && p.Stage == 1);
        player.Inventory.AddResource(ClassicFabrication.CrystiteResourceId, 100_000);
        foreach (var ingredient in derived.Ingredients)
        {
            player.Inventory.AddResource(ingredient.SdbId, ingredient.Quantity, 500);
        }

        var (started, startMessage, job) = service.StartNanoprintJob(player, derived.NanoprintId);
        Assert.True(started, startMessage);
        Assert.False(service.GetBridgeJobs(player.PlayerId)[0].Ready);

        var (tooEarly, _, _) = service.ClaimNanoprintJob(player, job!.InstanceId);
        Assert.False(tooEarly);

        // Fast-forward only this job's own FinishesAt via the private queue - the same field
        // ClaimNanoprintJob itself reads - rather than sleeping out a real 600s+ print.
        var jobsField = typeof(FabricationService).GetField("_activeJobs", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var activeJobs = (System.Collections.Concurrent.ConcurrentDictionary<ulong, System.Collections.Generic.List<FabricationJob>>)jobsField.GetValue(service)!;
        var realJob = activeJobs[player.PlayerId].Single(j => j.InstanceId == job.InstanceId);
        realJob.FinishesAt = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 1;

        Assert.True(service.GetBridgeJobs(player.PlayerId)[0].Ready);

        var (claimed, claimMessage, item) = service.ClaimNanoprintJob(player, job.InstanceId);
        Assert.True(claimed, claimMessage);
        Assert.True(player.Inventory.HasItem(job.OutputItemSdbId));
    }

    private static (FakeShard Shard, TestPlayer Player, FabricationService Service) BuildRig()
    {
        var shard = new FakeShard();
        shard.Fabrication = new FabricationService(shard);
        var player = MakePlayer(shard, playerId: 1003, characterId: 20003);
        return (shard, player, (FabricationService)shard.Fabrication);
    }

    private static TestPlayer MakePlayer(FakeShard shard, ulong playerId, ulong characterId)
    {
        var player = new TestPlayer(shard) { PlayerId = playerId };
        var character = new CharacterEntity(shard, characterId, null);
        character.Player = player;
        player.CharacterEntity = character;
        shard.Entities[character.EntityId] = character;

        var inventory = new CharacterInventory(shard, player, character);
        player.Inventory = inventory;
        return player;
    }
}
