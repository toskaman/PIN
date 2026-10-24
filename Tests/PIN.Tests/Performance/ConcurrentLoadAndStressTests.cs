using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using GameServer;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.Systems.Combat;
using GameServer.Systems.SystemEvents;
using GameServer.Test;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Performance;

public record TestStressEvent(int Value);

public class ConcurrentLoadAndStressTests
{
    [Fact]
    public async Task EventBus_ConcurrentPublishAndFlush_ZeroLoss()
    {
        var bus = new EventBus();
        int receivedCount = 0;
        using var sub = bus.Subscribe<TestStressEvent>(e =>
        {
            Interlocked.Increment(ref receivedCount);
        });

        int threadCount = 8;
        int eventsPerThread = 500;
        int totalEvents = threadCount * eventsPerThread;

        var tasks = new List<Task>();
        for (int i = 0; i < threadCount; i++)
        {
            tasks.Add(Task.Run(() =>
            {
                for (int j = 0; j < eventsPerThread; j++)
                {
                    bus.Enqueue(new TestStressEvent(j));
                }
            }));
        }

        // Concurrently flush while events are being enqueued
        var flushTask = Task.Run(async () =>
        {
            while (Volatile.Read(ref receivedCount) < totalEvents)
            {
                bus.Flush();
                await Task.Yield();
            }

            bus.Flush();
        });

        await Task.WhenAll(tasks);
        await flushTask;

        Assert.Equal(totalEvents, receivedCount);
    }

    [Fact]
    public async Task EventBus_ConcurrentSubscribeAndUnsubscribe_ThreadSafe()
    {
        var bus = new EventBus();
        var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));

        var pubTask = Task.Run(() =>
        {
            int counter = 0;
            while (!cts.Token.IsCancellationRequested)
            {
                bus.Publish(new TestStressEvent(counter++));
            }
        });

        var subTasks = new List<Task>();
        for (int i = 0; i < 4; i++)
        {
            subTasks.Add(Task.Run(() =>
            {
                while (!cts.Token.IsCancellationRequested)
                {
                    var sub = bus.Subscribe<TestStressEvent>(_ => { });
                    Thread.SpinWait(100);
                    sub.Dispose();
                }
            }));
        }

        await Task.WhenAll(subTasks);
        await pubTask;
    }

    [Fact]
    public void Shard_ConcurrentMultiPlayerSimulation_50Players_ZeroDeadlocks()
    {
        var shard = new FakeShard();
        int playerCount = 50;
        var players = new List<TestPlayer>();

        for (uint i = 1; i <= playerCount; i++)
        {
            var p = new TestPlayer(shard)
            {
                PlayerId = 1000 + i,
                CharacterId = 2000 + i,
                Status = IPlayer.PlayerStatus.Playing,
                CurrentZone = DataUtils.GetZone(448)
            };
            var entity = new CharacterEntity(shard, p.CharacterId);
            entity.SetPosition(new Vector3(i * 10f, 0f, 50f));
            p.CharacterEntity = entity;

            shard.Clients[i] = p;
            shard.Entities[p.CharacterId] = entity;
            players.Add(p);
        }

        Assert.Equal(playerCount, shard.Clients.Count);

        // Run concurrent ticks and movements across threads
        Parallel.For(0, 20, _ =>
        {
            foreach (var p in players)
            {
                var newPos = p.CharacterEntity!.Position + new Vector3(0.5f, 0f, 0f);
                p.CharacterEntity.SetPosition(newPos);
                shard.Movement.BroadcastCharacterPose(p.CharacterEntity);
            }
        });

        Assert.Equal(playerCount, shard.Clients.Count);
        Assert.All(players, p => Assert.True(p.CharacterEntity!.Position.X > 0));
    }

    [Fact]
    public void ZoneTransitionService_ConcurrentPlayerMovements_ThreadSafe()
    {
        var shard = new FakeShard();
        var service = shard.ZoneTransitions;
        int playerCount = 30;
        var players = new List<TestPlayer>();

        for (uint i = 1; i <= playerCount; i++)
        {
            var p = new TestPlayer(shard)
            {
                PlayerId = 5000 + i,
                CharacterId = 6000 + i,
                Status = IPlayer.PlayerStatus.Playing,
                CurrentZone = DataUtils.GetZone(448)
            };
            var entity = new CharacterEntity(shard, p.CharacterId);
            entity.SetPosition(new Vector3(500f, 1500f, 200f)); // Inside trigger radius
            p.CharacterEntity = entity;

            players.Add(p);
        }

        int transitionCount = 0;
        service.PlayerTransitioned += (_, _) => Interlocked.Increment(ref transitionCount);

        Parallel.ForEach(players, p =>
        {
            service.ProcessPlayerMovement(p, p.CharacterEntity!.Position);
        });

        Assert.Equal(playerCount, transitionCount);
        Assert.All(players, p => Assert.Equal(1030u, p.CurrentZone.ID));
    }

    [Fact]
    public void CharacterInventory_ConcurrentOperations_ThreadSafe()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 0x1234567800ul);
        var inventory = new CharacterInventory(shard, player, character)
        {
            EnablePartialUpdates = false
        };

        // Concurrently invoke operations that modify or read internal collections
        var exceptions = new ConcurrentBag<Exception>();
        Parallel.For(0, 50, i =>
        {
            try
            {
                inventory.AddItemOrResource(10, 100);
                ulong guid = inventory.CreateItem(12345);
                inventory.AddResource(56, 50);
                _ = inventory.GetResourceQuantity(10);
                _ = inventory.HasItem(12345);
                inventory.ConsumeResource(10, 10);
                inventory.ConsumeItem(12345, 1);
            }
            catch (Exception ex)
            {
                exceptions.Add(ex);
            }
        });

        Assert.Empty(exceptions);
        Assert.True(inventory.GetResourceQuantity(10) > 0);
    }
}
