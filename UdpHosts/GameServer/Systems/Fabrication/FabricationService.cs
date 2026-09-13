#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Command;
using AeroMessages.GSS.Character.Event;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.dbfabrication;
using GameServer.StaticDB.Records.dbitems;
using Serilog;
using Shared.Udp;

namespace GameServer.Systems.Fabrication;

public class FabricationService : IFabricationService
{
    private readonly IShard _shard;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<ulong, List<FabricationJob>> _activeJobs = new();

    public FabricationService(IShard shard)
    {
        _shard = shard;
        _logger = shard.Logger.ForContext<FabricationService>();
    }

    public TinkeringPlanResponse HandleExecuteTinkeringPlan(INetworkPlayer player, ExecuteTinkeringPlan req)
    {
        uint planId = req.Unk1;
        _logger.Information("Player {PlayerId} executing tinker plan {PlanId}", player.PlayerId, planId);

        var plan = SDBInterface.GetTinkerPlan(planId);
        if (plan == null)
        {
            _logger.Warning("Player {PlayerId} attempted unknown tinker plan {PlanId}", player.PlayerId, planId);
            var failResp = new TinkeringPlanResponse
            {
                Unk1 = "INVALID_PLAN",
                Unk2 = planId,
                Unk3 = 0,
                Unk4 = 0,
                Unk5 = 0,
                Unk6 = 0,
            };
            player.NetChannels[ChannelType.ReliableGss].SendMessage(failResp, GetTargetEntityId(player));
            return failResp;
        }

        // Calculate critical success chance
        float critChance = plan.BaseCriticalChance;

        // Check if any tool was provided in req.Unk4 or req.Unk3 to add bonus
        if (req.Unk4 != null)
        {
            foreach (var toolData in req.Unk4)
            {
                var tool = SDBInterface.GetTinkerTool(toolData.Unk2);
                if (tool != null)
                {
                    critChance += tool.BonusModifier;
                }
            }
        }

        bool isCritical = Random.Shared.NextDouble() * 100.0 < critChance;

        // Resolve output item
        ulong outputGuid = 0;
        var outputs = SDBInterface.GetTinkerPlansOutputItems(planId);
        if (outputs.Count > 0)
        {
            var match = isCritical
                ? outputs.FirstOrDefault(o => o.CriticalType > 0) ?? outputs[0]
                : outputs.FirstOrDefault(o => o.CriticalType == 0) ?? outputs[0];
            outputGuid = match.ItemId;
        }

        if (outputGuid == 0 && req.Unk2 != null && req.Unk2.Length > 0)
        {
            // If output item is the upgraded source gear, preserve the input item GUID
            outputGuid = req.Unk2[0].Unk1 != 0 ? req.Unk2[0].Unk1 : req.Unk2[0].Unk2;
        }

        var response = new TinkeringPlanResponse
        {
            Unk1 = string.Empty,
            Unk2 = planId,
            Unk3 = 1, // success
            Unk4 = outputGuid,
            Unk5 = 0,
            Unk6 = (sbyte)(isCritical ? 1 : 0),
        };

        _logger.Information("Tinker plan {PlanId} executed for player {PlayerId}: success=1, crit={IsCrit}, output={Output}", planId, player.PlayerId, isCritical, outputGuid);
        player.NetChannels[ChannelType.ReliableGss].SendMessage(response, GetTargetEntityId(player));
        return response;
    }

    public void HandleFabricationFetchAllRecipes(INetworkPlayer player)
    {
        _logger.Debug("Fetching all recipes for player {PlayerId}", player.PlayerId);

        var recipes = SDBInterface.GetRecipes().Select(r => r.Id).Distinct().ToArray();
        const int chunkSize = 200; // byte length limit is 255 for AeroArray(typeof(byte))

        for (int i = 0; i < recipes.Length; i += chunkSize)
        {
            var chunk = recipes.Skip(i).Take(chunkSize).ToArray();
            var response = new FabricationFetchAllRecipesResponse
            {
                Recipes = chunk,
            };
            player.NetChannels[ChannelType.ReliableGss].SendMessage(response, GetTargetEntityId(player));
        }
    }

    public void HandleFabricationFetchAllInstances(INetworkPlayer player)
    {
        _logger.Debug("Fetching all fabrication instances for player {PlayerId}", player.PlayerId);

        var jobs = _activeJobs.GetOrAdd(player.PlayerId, _ => []);
        var instances = new List<FabricationCommonData1>();

        lock (jobs)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            foreach (var job in jobs)
            {
                instances.Add(new FabricationCommonData1
                {
                    Unk1 = job.InstanceId,
                    Unk2 = job.RecipeId,
                    Unk6 = job.FinishesAt <= now ? 2u : 1u, // 1 = in progress, 2 = ready to claim
                    Unk9 = job.OutputItemSdbId,
                    Unk10 = job.StartedAt,
                    Unk11 = job.FinishesAt,
                    Unk13 = [],
                    Unk16 = [],
                    Unk17 = [],
                    Unk18 = [],
                    Unk19 = [],
                });
            }
        }

        var response = new FabricationFetchAllInstancesResponse
        {
            Data = instances.ToArray(),
        };
        player.NetChannels[ChannelType.ReliableGss].SendMessage(response, GetTargetEntityId(player));
    }

    public void HandleFabricationFetchInstance(INetworkPlayer player, uint instanceId)
    {
        _logger.Debug("Fetching fabrication instance {InstanceId} for player {PlayerId}", instanceId, player.PlayerId);

        var jobs = _activeJobs.GetOrAdd(player.PlayerId, _ => []);
        FabricationJob? job = null;
        lock (jobs)
        {
            job = jobs.FirstOrDefault(j => j.InstanceId == instanceId);
        }

        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var data = new FabricationCommonData1
        {
            Unk1 = instanceId,
            Unk2 = job?.RecipeId ?? 0,
            Unk6 = (job != null && job.FinishesAt <= now) ? 2u : 1u,
            Unk9 = job?.OutputItemSdbId ?? 0,
            Unk10 = job?.StartedAt ?? now,
            Unk11 = job?.FinishesAt ?? now,
            Unk13 = [],
            Unk16 = [],
            Unk17 = [],
            Unk18 = [],
            Unk19 = [],
        };

        var response = new FabricationFetchInstanceResponse
        {
            Response = data,
            Unk2 = instanceId,
        };
        player.NetChannels[ChannelType.ReliableGss].SendMessage(response, GetTargetEntityId(player));
    }

    public void HandleFabricationStart(INetworkPlayer player, FabricationStart req)
    {
        uint recipeId = req.Unk1;
        _logger.Information("Starting fabrication of recipe {RecipeId} for player {PlayerId}", recipeId, player.PlayerId);

        var recipe = SDBInterface.GetRecipe(recipeId);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        uint duration = recipe != null && recipe.BaseBuildTime > 0 ? (uint)recipe.BaseBuildTime : 5u;

        var jobs = _activeJobs.GetOrAdd(player.PlayerId, _ => []);
        var job = new FabricationJob
        {
            InstanceId = (uint)Random.Shared.Next(1000, 999999),
            RecipeId = recipeId,
            OutputItemSdbId = recipe?.ItemType ?? 0,
            StartedAt = now,
            FinishesAt = now + duration,
        };

        lock (jobs)
        {
            jobs.Add(job);
        }

        var response = new FabricationStartResponse
        {
            Response = new FabricationCommonData1
            {
                Unk1 = job.InstanceId,
                Unk2 = job.RecipeId,
                Unk6 = 1,
                Unk9 = job.OutputItemSdbId,
                Unk10 = job.StartedAt,
                Unk11 = job.FinishesAt,
                Unk13 = [],
                Unk16 = [],
                Unk17 = [],
                Unk18 = [],
                Unk19 = [],
            },
            Unk2 = job.InstanceId,
        };
        player.NetChannels[ChannelType.ReliableGss].SendMessage(response, GetTargetEntityId(player));
    }

    public void HandleFabricationClaim(INetworkPlayer player, FabricationClaim req)
    {
        uint instanceId = req.Unk1;
        _logger.Information("Claiming fabrication instance {InstanceId} for player {PlayerId}", instanceId, player.PlayerId);

        var jobs = _activeJobs.GetOrAdd(player.PlayerId, _ => []);
        FabricationJob? claimedJob = null;
        lock (jobs)
        {
            claimedJob = jobs.FirstOrDefault(j => j.InstanceId == instanceId);
            if (claimedJob != null)
            {
                jobs.Remove(claimedJob);
            }
        }

        var response = new FabricationClaimResponse
        {
            Response = new FabricationCommonData1
            {
                Unk1 = instanceId,
                Unk2 = claimedJob?.RecipeId ?? 0,
                Unk6 = 3, // 3 = claimed
                Unk9 = claimedJob?.OutputItemSdbId ?? 0,
                Unk10 = claimedJob?.StartedAt ?? 0,
                Unk11 = claimedJob?.FinishesAt ?? 0,
                Unk13 = [],
                Unk16 = [],
                Unk17 = [],
                Unk18 = [],
                Unk19 = [],
            },
            Unk2 = instanceId,
        };
        player.NetChannels[ChannelType.ReliableGss].SendMessage(response, GetTargetEntityId(player));
    }

    public void HandleFabricationApplyAction(INetworkPlayer player, FabricationApplyAction req)
    {
        _logger.Debug("Player {PlayerId} applying fabrication action {ActionId} to instance {InstanceId}", player.PlayerId, req.Unk2, req.Unk1);
        var response = new FabricationApplyActionResponse
        {
            Response = new FabricationCommonData1
            {
                Unk1 = req.Unk1,
                Unk2 = req.Unk2,
                Unk13 = [],
                Unk16 = [],
                Unk17 = [],
                Unk18 = [],
                Unk19 = [],
            },
            Unk2 = req.Unk1,
        };
        player.NetChannels[ChannelType.ReliableGss].SendMessage(response, GetTargetEntityId(player));
    }

    public void HandleFabricationFinalize(INetworkPlayer player, FabricationFinalize req)
    {
        _logger.Debug("Player {PlayerId} finalizing fabrication instance {InstanceId}", player.PlayerId, req.Unk1);
        var response = new FabricationFinalizeResponse
        {
            Unk1 = req.Unk1,
        };
        player.NetChannels[ChannelType.ReliableGss].SendMessage(response, GetTargetEntityId(player));
    }

    public void HandleFabricationGenerateResult(INetworkPlayer player, FabricationGenerateResult req)
    {
        _logger.Debug("Player {PlayerId} generating result for fabrication instance {InstanceId}", player.PlayerId, req.Unk1);
        var response = new FabricationGenerateResultResponse
        {
            Unk1 = req.Unk1,
        };
        player.NetChannels[ChannelType.ReliableGss].SendMessage(response, GetTargetEntityId(player));
    }

    private static ulong GetTargetEntityId(INetworkPlayer player) => player.CharacterEntity?.EntityId ?? player.EntityId;
}

public class FabricationJob
{
    public uint InstanceId { get; set; }
    public uint RecipeId { get; set; }
    public uint OutputItemSdbId { get; set; }
    public long StartedAt { get; set; }
    public long FinishesAt { get; set; }
}
