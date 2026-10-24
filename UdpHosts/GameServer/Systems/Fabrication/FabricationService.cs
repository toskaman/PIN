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
using Shared.Common.ClassicCrafting;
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

        var inv = player.CharacterEntity?.Player?.Inventory;

        // Check if any tool was provided in req.Unk4 or req.Unk3 to add bonus
        if (req.Unk4 != null)
        {
            foreach (var toolData in req.Unk4)
            {
                var tool = SDBInterface.GetTinkerTool(toolData.Unk2);
                if (tool != null)
                {
                    critChance += tool.BonusModifier;
                    inv?.ConsumeItemOrResource(toolData.Unk2, 1);
                }
            }
        }

        // Deduct consumable input materials (crystite, parts)
        var inputs = SDBInterface.GetTinkerPlansInputItems(planId);
        if (inputs != null && inv != null)
        {
            foreach (var input in inputs)
            {
                if (input.IsGear == 0 && input.ItemId != 0 && input.Quantity > 0)
                {
                    inv.ConsumeItemOrResource(input.ItemId, (uint)input.Quantity);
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

        // PIN RECONSTRUCTION FIX (BUG-0078): the craft now runs the classic 0.7/0.8 rules - the
        // quality of the resources the player actually holds decides the output's quality level,
        // which in turn decides how long the job takes and what the finished item is worth. The
        // ingredients and crystite are really consumed; previously this path charged nothing.
        var inventory = player.Inventory;
        var plan = ClassicFabrication.PlanCraft(inventory, recipe, recipeId);

        uint duration;
        uint craftQuality;

        if (plan.Valid && ClassicFabrication.ConsumePlan(inventory, plan))
        {
            duration = plan.DurationSeconds;
            craftQuality = plan.QualityLevel;
            _logger.Information(
                "Classic craft started for player {PlayerId}: recipe {RecipeId}, QL {Quality}, {Duration}s, {Crystite} crystite",
                player.PlayerId,
                recipeId,
                craftQuality,
                duration,
                plan.CrystiteCost);
        }
        else
        {
            // Nothing is consumed when the player cannot pay; the job still starts so the client's
            // fabrication panel stays responsive, but it produces a base-quality item.
            duration = recipe != null && recipe.BaseBuildTime > 0 ? (uint)recipe.BaseBuildTime : 5u;
            craftQuality = 0;
            _logger.Information(
                "Craft for player {PlayerId} recipe {RecipeId} did not meet classic ingredient requirements ({Reason}); starting without consuming",
                player.PlayerId,
                recipeId,
                plan.Message);
        }

        var jobs = _activeJobs.GetOrAdd(player.PlayerId, _ => []);
        var job = new FabricationJob
        {
            InstanceId = (uint)Random.Shared.Next(1000, 999999),
            RecipeId = recipeId,
            OutputItemSdbId = recipe?.ItemType ?? 0,
            StartedAt = now,
            FinishesAt = now + duration,
            QualityLevel = craftQuality,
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

        // PIN RECONSTRUCTION FIX (BUG-0078): claiming now actually hands over an item. It carries
        // the classic quality level, the durability that quality buys, and a finite repair pool -
        // before this, claiming a craft produced nothing at all.
        if (claimedJob != null && claimedJob.OutputItemSdbId != 0)
        {
            var quality = claimedJob.QualityLevel > 0 ? claimedJob.QualityLevel : 500u;
            var crafted = ClassicFabrication.CompleteCraft(
                player.Inventory,
                player.CharacterId,
                claimedJob.OutputItemSdbId,
                quality,
                claimedJob.RecipeId);

            if (crafted != null)
            {
                _logger.Information(
                    "Player {PlayerId} claimed crafted item {ItemSdbId} at QL {Quality} (durability {Durability}, repair pool {Pool})",
                    player.PlayerId,
                    crafted.TemplateSdbId,
                    crafted.QualityLevel,
                    crafted.MaxDurability,
                    crafted.RepairPoolRemaining);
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

    // ------------------------------------------------------------------------------------------
    // PIN RECONSTRUCTION (nanoprinter bridge): the nanoprinter panel (MPU addon) talks HTTP to a
    // separate web host process, not the game's own network protocol - see FabricationBridge for
    // why and how. These three methods are its only entry points into this service: they run the
    // exact same classic ingredient-consumption / quality / timer / grant logic as the
    // HandleFabricationStart/HandleFabricationClaim/HandleFabricationFetchAllInstances handlers
    // above, just against the nanoprinter's own NanoprintDefinition catalogue instead of the 1.7
    // Recipe table, and returning a plain value instead of sending a GSS packet.
    // ------------------------------------------------------------------------------------------

    /// <summary>Read-only snapshot of a player's fabrication jobs, for the bridge's state poll.</summary>
    public BridgeJobInfo[] GetBridgeJobs(ulong playerId)
    {
        var jobs = _activeJobs.GetOrAdd(playerId, _ => []);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        lock (jobs)
        {
            return jobs.Select(j => new BridgeJobInfo
            {
                InstanceId = j.InstanceId,
                NanoprintId = j.RecipeId,
                OutputItemSdbId = j.OutputItemSdbId,
                StartedAt = j.StartedAt,
                FinishesAt = j.FinishesAt,
                QualityLevel = j.QualityLevel,
                Ready = j.FinishesAt <= now,
            }).ToArray();
        }
    }

    /// <summary>
    /// Starts a nanoprint build for the given player: validates and consumes ingredients from
    /// their real, connected inventory, then opens a timed job exactly like a native
    /// <c>FabricationStart</c> would.
    /// </summary>
    public (bool Success, string Message, BridgeJobInfo? Job) StartNanoprintJob(INetworkPlayer player, uint nanoprintId)
    {
        if (!ClassicCraftingEngine.GetAllNanoprints().TryGetValue(nanoprintId, out var print))
        {
            return (false, "Unknown nanoprint.", null);
        }

        var jobs = _activeJobs.GetOrAdd(player.PlayerId, _ => []);
        lock (jobs)
        {
            var activeForThisPrint = jobs.Count(j => j.FromNanoprinterBridge && j.RecipeId == nanoprintId);
            if (activeForThisPrint >= Math.Max(1, (int)print.MaxParallel))
            {
                return (false, $"Manufacturing queue full for {print.Name}.", null);
            }
        }

        var plan = ClassicFabrication.PlanNanoprintCraft(player.Inventory, print);
        if (!plan.Valid)
        {
            return (false, plan.Message, null);
        }

        if (!ClassicFabrication.ConsumeNanoprintPlan(player.Inventory, plan))
        {
            return (false, "Ingredients changed before the craft could start.", null);
        }

        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var job = new FabricationJob
        {
            InstanceId = (uint)Random.Shared.Next(1000, 999999),
            RecipeId = nanoprintId,
            OutputItemSdbId = plan.OutputItemSdbId,
            StartedAt = now,
            FinishesAt = now + plan.DurationSeconds,
            QualityLevel = plan.QualityLevel,
            FromNanoprinterBridge = true,
            DisplayName = print.Name,
        };

        lock (jobs)
        {
            jobs.Add(job);
        }

        _logger.Information(
            "Nanoprinter bridge: started {Name} (nanoprint {NanoprintId}) for player {PlayerId}, QL {Quality}, {Duration}s, {Crystite} crystite",
            print.Name,
            nanoprintId,
            player.PlayerId,
            plan.QualityLevel,
            plan.DurationSeconds,
            plan.CrystiteCost);

        return (true, $"{print.Name} queued.", new BridgeJobInfo
        {
            InstanceId = job.InstanceId,
            NanoprintId = nanoprintId,
            OutputItemSdbId = job.OutputItemSdbId,
            StartedAt = job.StartedAt,
            FinishesAt = job.FinishesAt,
            QualityLevel = job.QualityLevel,
            Ready = false,
        });
    }

    /// <summary>
    /// Claims a finished nanoprint job: hands the player a real, persisted, equippable item via
    /// the same <see cref="ClassicFabrication.CompleteCraft"/> path the native claim uses.
    /// </summary>
    public (bool Success, string Message, CraftedItemInstance? Item) ClaimNanoprintJob(INetworkPlayer player, uint instanceId)
    {
        var jobs = _activeJobs.GetOrAdd(player.PlayerId, _ => []);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        FabricationJob? claimedJob;

        lock (jobs)
        {
            claimedJob = jobs.FirstOrDefault(j => j.FromNanoprinterBridge && j.InstanceId == instanceId);
            if (claimedJob == null)
            {
                return (false, "Unknown job.", null);
            }

            if (claimedJob.FinishesAt > now)
            {
                return (false, "Not finished yet.", null);
            }

            // PIN RECONSTRUCTION (nanoprinter fix, 21/09): claimedJob is no longer removed here
            // (see below) so that a failed CompleteCraft can leave the job claimable again instead
            // of silently losing it. Removing it later, outside this lock, reopened a window for a
            // second Claim request for the same instance (a client retry after a bridge timeout,
            // for example) to also pass this same check and double-complete the craft. Claiming
            // closes that window: only one caller can flip it from false to true.
            if (claimedJob.Claiming)
            {
                return (false, "Already being claimed.", null);
            }

            claimedJob.Claiming = true;
        }

        var quality = claimedJob.QualityLevel > 0 ? claimedJob.QualityLevel : 500u;
        var crafted = ClassicFabrication.CompleteCraft(
            player.Inventory,
            player.CharacterId,
            claimedJob.OutputItemSdbId,
            quality,
            claimedJob.RecipeId,
            claimedJob.DisplayName);

        if (crafted == null)
        {
            // PIN RECONSTRUCTION (nanoprinter fix, 21/09): this job used to be removed from the
            // queue *before* CompleteCraft ran, so a failed completion silently cleared the slot
            // without ever granting the item the player already paid crystite/ingredients for at
            // StartNanoprintJob. Leave the job queued - not removed - so a failed claim can be
            // retried instead of losing the craft (and the resources already spent on it) outright.
            lock (jobs)
            {
                claimedJob.Claiming = false;
            }

            return (false, "Craft failed to complete.", null);
        }

        // Only remove the job once the item has actually been created and persisted to the
        // player's inventory, so the slot is never cleared without the player having received it.
        lock (jobs)
        {
            jobs.Remove(claimedJob);
        }

        _logger.Information(
            "Nanoprinter bridge: player {PlayerId} claimed nanoprint {NanoprintId} at QL {Quality} (durability {Durability}, repair pool {Pool})",
            player.PlayerId,
            claimedJob.RecipeId,
            crafted.QualityLevel,
            crafted.MaxDurability,
            crafted.RepairPoolRemaining);

        return (true, "Claimed.", crafted);
    }

    private static ulong GetTargetEntityId(INetworkPlayer player) => player.CharacterEntity?.EntityId ?? player.EntityId;

    public void Tick(double deltaTime, ulong currentTime, System.Threading.CancellationToken ct)
    {
    }
}

/// <summary>Plain snapshot of a <see cref="FabricationJob"/> for the nanoprinter bridge - no GSS types.</summary>
public sealed class BridgeJobInfo
{
    public uint InstanceId { get; set; }

    public uint NanoprintId { get; set; }

    public uint OutputItemSdbId { get; set; }

    public long StartedAt { get; set; }

    public long FinishesAt { get; set; }

    public uint QualityLevel { get; set; }

    public bool Ready { get; set; }
}

public class FabricationJob
{
    /// <summary>Name shown when the job is claimed (nanoprint name); null for native fabrication jobs.</summary>
    public string? DisplayName { get; set; }

    public uint InstanceId { get; set; }
    public uint RecipeId { get; set; }
    public uint OutputItemSdbId { get; set; }
    public long StartedAt { get; set; }
    public long FinishesAt { get; set; }

    /// <summary>
    /// PIN RECONSTRUCTION (BUG-0078): classic 0.7/0.8 quality level (1-1000) computed from the
    /// resources consumed when the job started. 0 means the job started without paying for it.
    /// </summary>
    public uint QualityLevel { get; set; }

    /// <summary>
    /// PIN RECONSTRUCTION (nanoprinter bridge): true when this job was started through the
    /// nanoprinter panel's file bridge (<see cref="FabricationBridge"/>), in which case
    /// <see cref="RecipeId"/> holds a <c>NanoprintDefinition.NanoprintId</c> rather than a 1.7
    /// <c>Recipe.Id</c> - the two catalogues use unrelated id spaces. False for a job started by
    /// a real <c>FabricationStart</c> network packet.
    /// </summary>
    public bool FromNanoprinterBridge { get; set; }

    /// <summary>
    /// PIN RECONSTRUCTION (nanoprinter fix, 21/09): set for the duration of a ClaimNanoprintJob
    /// call so a second, overlapping claim for the same instance (e.g. a client retry after a
    /// bridge timeout) is rejected instead of completing the craft twice.
    /// </summary>
    public bool Claiming { get; set; }

    public void Tick(double deltaTime, ulong currentTime, System.Threading.CancellationToken ct)
    {
        // Process time-gated components for this service
    }
}

