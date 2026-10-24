using System;
using System.Collections.Generic;
using System.Threading;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Command;
using GameServer.Entities.Character;
using GameServer.Enums;
using GameServer.StaticDB;
using Serilog;

namespace GameServer.Systems.Aptitude;

public partial class AbilitySystem
{
    private static readonly ILogger _logger = Log.ForContext<AbilitySystem>();
    // prod-1962 Arsenal Compensation Package 143125: authored payout is not reconstructed.
    private const uint UnresolvedCompensationAbilityId = 41856;
    private readonly IShard _shard;
    private readonly ulong _updateIntervalMs = 20;
    private readonly Dictionary<ulong, VehicleCalldownRequest> _playerVehicleCalldownRequests;
    private readonly Dictionary<ulong, DeployableCalldownRequest> _playerDeployableCalldownRequests;
    private readonly Dictionary<ulong, ResourceNodeBeaconCalldownRequest> _playerThumperCalldownRequests;
    private ulong _lastUpdate;

    public AbilitySystem(IShard shard)
    {
        _shard = shard;
        Factory = new Factory(shard);
        _playerVehicleCalldownRequests = [];
        _playerDeployableCalldownRequests = [];
        _playerThumperCalldownRequests = [];
    }

    public Factory Factory { get; }

    public static float RegistryOp(float first, float second, Operand op)
    {
        if (float.IsNaN(first))
        {
            return second;
        }

        switch (op)
        {
            case Operand.ASSIGN:
                return second;
            case Operand.ADD:
            case Operand.ADD_ALT:
                return second + first;
            case Operand.MULTIPLY:
            case Operand.MULTIPLY_ALT:
                return second * first;
            case Operand.EXPONENTIATE:
                _logger.Debug("Uncertain RegistryOp {op}. {second} ^ {first} = {result}", op, second, first, (float)Math.Pow(second, first));
                return (float)Math.Pow(second, first);
            case Operand.SUBTRACT:
                return second - first;
            case Operand.DIVIDE:
                return second / first;
            case Operand.MINIMUM:
                return (first <= second) ? first : second;
            case Operand.MAXIMUM:
                return (first >= second) ? first : second;
            default:
                _logger.Warning("Unknown RegistryOp {op}", op);
                return second;
        }
    }

    public void Tick(double deltaTime, ulong currentTime, CancellationToken ct)
    {
        RunScheduled(currentTime);
        if (currentTime > _lastUpdate + _updateIntervalMs)
        {
            _lastUpdate = currentTime;
            foreach (var entity in _shard.Entities.Values)
            {
                if (entity is IAptitudeTarget target)
                {
                    ProcessTarget(target, currentTime);
                }

                // AUDIT: (re)apply passives once the character is in the world and alive after a loadout change/respawn.
                if (entity is CharacterEntity { IsPlayerControlled: true, PassivesDirty: true, IsDeadOrIncapacitated: false } character)
                {
                    character.PassivesDirty = false;
                    RefreshPassiveAbilities(character);
                }
            }

            ProcessPassiveRetries((uint)currentTime);
        }
    }

    public void ProcessTarget(IAptitudeTarget entity, ulong currentTime)
    {
        var activeEffects = entity.GetActiveEffects();
        foreach (var activeEffect in activeEffects)
        {
            // AUDIT: timed lifetime registered by RegisterTimedTrigger (effects without a DURATION chain).
            if (activeEffect != null && activeEffect.ExpireAt != 0 && currentTime >= activeEffect.ExpireAt)
            {
                DoRemoveEffect(activeEffect);
                continue;
            }

            if (activeEffect?.Effect.DurationChain != null
                && currentTime > activeEffect.LastUpdateTime + activeEffect.Effect.UpdateFrequency)
            {
                activeEffect.Context.ExecutionHint = ExecutionHint.DurationEffect;
                var durationResult = new CommandResult { Success = true };
                activeEffect.Effect.DurationChain.Execute(activeEffect.Context, ref durationResult);
                activeEffect.LastUpdateTime = currentTime;

                if (durationResult.Success)
                {
                    if (activeEffect.Effect.UpdateChain != null)
                    {
                        activeEffect.Context.ExecutionHint = ExecutionHint.UpdateEffect;
                        var updateResult = new CommandResult { Success = true };
                        activeEffect.Effect.UpdateChain.Execute(activeEffect.Context, ref updateResult);
                    }
                }
                else
                {
                    DoRemoveEffect(activeEffect);
                }
            }
        }
    }

    public EffectState DoApplyEffect(uint effectId, IAptitudeTarget target, Context context, bool replenish = false)
    {
        if (effectId == 0)
        {
            return null;
        }

        if (SDBInterface.GetStatusEffectData(effectId) == null)
        {
            // AUDIT FIX: Factory.LoadEffect dereferenced a null record for unknown effect ids.
            _logger.Warning("DoApplyEffect: effect {EffectId} has no apt::StatusEffectData row", effectId);
            return null;
        }

        // AUDIT: ReplenishEffectDuration -> refresh an existing instance instead of stacking / re-running its apply chain.
        if (replenish && target is Entities.BaseAptitudeEntity aptEntity && aptEntity.FindEffect(effectId) is { } existing)
        {
            aptEntity.MarkReplenished(existing);
            return existing;
        }

        var applyContext = Context.CopyContext(context);
        applyContext.Self = target;
        applyContext.ExecutionHint = ExecutionHint.ApplyEffect;

        var effect = Factory.LoadEffect(effectId);

        // Internal status effects have been decoupled from network fields elsewhere.
        var effectState = target.AddEffect(effect, applyContext);

        if (effectState.MaxStacksExceeded)
        {
            return null;
        }

        // AUDIT pass 9: the first DURATION/UPDATE tick of a new instance comes half a period after it is applied. In the
        // retail capture (TIME_DURATION.md) an effect whose DURATION chain ticks every F ms outlives its TimeDuration D by
        // a fraction of F (12597 D 1000/F 500: 1386–1559 ms; 1062 D=F=1000: 1419–1651 ms; 12639 D=F=500: 756–834 ms),
        // and effects with F = 0 end at D; ticking from the apply time ended every D = F effect at D.
        if (effectState.Stacks == 1 && effectState.LastUpdateTime == 0 && effect.UpdateFrequency > 0)
        {
            effectState.LastUpdateTime = _shard.CurrentTimeLong - Math.Min(_shard.CurrentTimeLong, effect.UpdateFrequency / 2);
        }

        var applyResult = new CommandResult { Success = true };
        effect.ApplyChain?.Execute(applyContext, ref applyResult);

        using var logContext = Serilog.Context.LogContext.PushProperty("ExecutionId", applyContext.ExecutionId);
        foreach (var pair in applyContext.Actives)
        {
            ICommand activeCommand = pair.Key;
            activeCommand.OnApply(applyContext, pair.Value);
        }

        return effectState;
    }

    public void DoRemoveEffect(EffectState activeEffect)
    {
        activeEffect.Context.ExecutionHint = ExecutionHint.RemoveEffect;
        activeEffect.Context.Self.ClearEffect(activeEffect);

        var removeResult = new CommandResult { Success = true };
        activeEffect.Effect.RemoveChain?.Execute(activeEffect.Context, ref removeResult);

        using (Serilog.Context.LogContext.PushProperty("ExecutionId", activeEffect.Context.ExecutionId))
        {
            foreach (var pair in activeEffect.Context.Actives)
            {
                ICommand activeCommand = pair.Key;
                activeCommand.OnRemove(activeEffect.Context, pair.Value);
            }
        }
    }

    public void DoRemoveEffect(IAptitudeTarget entity, uint effectId)
    {
        var activeEffects = entity.GetActiveEffects();
        foreach (var activeEffect in activeEffects)
        {
            if (activeEffect != null)
            {
                if (activeEffect.Effect.Id == effectId || activeEffect.Context.AbilityId == effectId)
                {
                    DoRemoveEffect(activeEffect);
                    break;
                }
            }
        }
    }

    public VehicleCalldownRequest TryConsumeVehicleCalldownRequest(ulong entityId)
    {
        return _playerVehicleCalldownRequests.Remove(entityId, out var result) ? result : null;
    }

    public DeployableCalldownRequest TryConsumeDeployableCalldownRequest(ulong entityId)
    {
        return _playerDeployableCalldownRequests.Remove(entityId, out var result) ? result : null;
    }

    public ResourceNodeBeaconCalldownRequest TryConsumeResourceNodeBeaconCalldownRequest(ulong entityId)
    {
        return _playerThumperCalldownRequests.Remove(entityId, out var result) ? result : null;
    }

    public void HandleVehicleCalldownRequest(ulong entityId, VehicleCalldownRequest request)
    {
        if (_playerVehicleCalldownRequests.ContainsKey(entityId))
        {
            _logger.Information("Discarded an unconsumed vehicle calldown request for {entityId}", entityId);
            _playerVehicleCalldownRequests.Remove(entityId);
        }

        _playerVehicleCalldownRequests.Add(entityId, request);
    }

    public void HandleDeployableCalldownRequest(ulong entityId, DeployableCalldownRequest request)
    {
        if (_playerDeployableCalldownRequests.ContainsKey(entityId))
        {
            _logger.Information("Discarded an unconsumed deployable calldown request for {entityId}", entityId);
            _playerDeployableCalldownRequests.Remove(entityId);
        }

        _playerDeployableCalldownRequests.Add(entityId, request);
    }

    public void HandleResourceNodeBeaconCalldownRequest(ulong entityId, ResourceNodeBeaconCalldownRequest request)
    {
        if (_playerThumperCalldownRequests.ContainsKey(entityId))
        {
            _logger.Information("Discarded an unconsumed thumper calldown request for {entityId}", entityId);
            _playerThumperCalldownRequests.Remove(entityId);
        }

        _playerThumperCalldownRequests.Add(entityId, request);
    }

    public void HandleLocalProximityAbilitySuccess(IShard shard, IAptitudeTarget source, uint commandId, uint time, AptitudeTargets targets, Guid? executionId = null)
    {
        var execId = executionId ?? Guid.NewGuid();
        using var logContext = Serilog.Context.LogContext.PushProperty("ExecutionId", execId);
        _logger.Information("HandleLocalProximityAbilitySuccess Source {source}, Command {commandId}, Time {time}, TargetsCount {targetsCount}", source, commandId, time, targets.Count);

        var commandDef = SDBInterface.GetRegisterClientProximityCommandDef(commandId);
        if (commandDef == null)
        {
            return;
        }

        if (commandDef.AbilityId != 0)
        {
            HandleActivateAbility(shard, source, commandDef.AbilityId, time, targets, execId);
        }

        // Glider pad launch (deployable with the launch proximity): progress "use the glider pad" objectives and
        // start the pad's ring course (mission 471) for the player that was launched.
        if (source is global::GameServer.Entities.Deployable.DeployableEntity pad
            && pad.Type is 372 or 1369 or 2122 or 3646 or 3033)
        {
            foreach (var t in targets)
            {
                if (t is global::GameServer.Entities.Character.CharacterEntity { IsPlayerControlled: true } ch
                    && ch.Player is INetworkPlayer np)
                {
                    shard.Missions?.HandleClientUIEvent(np, "glider");
                    shard.Missions?.HandleClientUIEvent(np, "glider_pad");
                    Commands.Interaction.EndInteractionCommand.StartGliderRingCourse(shard, np, pad.Position);
                }
            }
        }

        if (commandDef.Chain != 0)
        {
            var chain = Factory.LoadChain(commandDef.Chain);
            var localProxResult = new CommandResult { Success = true };
            chain.Execute(new Context(shard, source)
            {
                ExecutionId = execId,
                ChainId = commandDef.Chain,
                Targets = targets,
                InitTime = time,
                ExecutionHint = ExecutionHint.Proximity
            },
            ref localProxResult);
        }
    }

    public void HandleActivateAbility(IShard shard, IAptitudeTarget initiator, uint abilityId, uint activationTime, AptitudeTargets targets, Guid? executionId = null)
    {
        ExecuteAbility(shard, initiator, abilityId, activationTime, targets, 0, executionId);
    }

    /// <summary>
    /// AUDIT: executes an ability and returns its context and chain result so callers (CombatController) can tell
    /// whether the activation committed and answer the client with AbilityActivated or AbilityFailed.
    /// Returns null when the ability has no data/chain.
    /// </summary>
    public (Context Context, CommandResult Result)? ExecuteAbility(IShard shard, IAptitudeTarget initiator, uint abilityId, uint activationTime, AptitudeTargets targets, uint itemSdbId = 0, Guid? executionId = null)
    {
        var execId = executionId ?? Guid.NewGuid();
        using var logContext = Serilog.Context.LogContext.PushProperty("ExecutionId", execId);
        var abilityData = SDBInterface.GetAbilityData(abilityId);
        if (abilityId != UnresolvedCompensationAbilityId && (abilityData == null || abilityData.Chain == 0))
        {
            if (abilityData == null && abilityId != 0)
            {
                _logger.Warning("HandleActivateAbility: Ability {AbilityId} has no apt::AbilityData row", abilityId);
            }

            return null;
        }

        var chainId = abilityData?.Chain ?? 0;

        _logger.Information("HandleActivateAbility: Ability {AbilityId} starting Chain {ChainId}", abilityId, chainId);

        var abilityResult = new CommandResult { Success = true };
        var context = new Context(shard, initiator)
        {
            ExecutionId = execId,
            ChainId = chainId,
            AbilityId = abilityId,
            Targets = targets ?? new AptitudeTargets(),
            InitTime = activationTime,
            ExecutionHint = ExecutionHint.Ability,
            ItemSdbId = itemSdbId,
        };
        if (activationTime != 0 && initiator is Entities.Character.CharacterEntity { IsPlayerControlled: true })
        {
            var offset = unchecked((int)(activationTime - shard.CurrentTime));
            context.ClientClockOffset = Math.Abs(offset) < 5000 ? offset : 0;
            ((Entities.Character.CharacterEntity)initiator).ClientClockOffset = context.ClientClockOffset;
            _logger.Information("Ability {AbilityId} client clock offset {Offset} ms", abilityId, offset);
        }
        if (abilityId == UnresolvedCompensationAbilityId && !Loot.RewardPackages.HasPayout(abilityId, itemSdbId))
        {
            _logger.Warning("Reward package activation refused: Ability {AbilityId}, Chain {ChainId}, Item {ItemSdbId} has no verified payout; inventory is preserved", abilityId, chainId, itemSdbId);
            abilityResult.SetFail(StatusCode.PINUnresolvedReward);
            return (context, abilityResult);
        }

        var chain = Factory.LoadChain(chainId);
        chain.Execute(context, ref abilityResult);
        return (context, abilityResult);
    }

    /// <summary>
    /// AUDIT: tells the owning client its ability activation committed, with the cooldowns the server actually applied.
    /// Sent once per execution (by the activation command, or by CombatController as a fallback).
    /// </summary>
    public static void SendAbilityActivated(Context context, CharacterEntity character)
    {
        if (context.ActivationMessageSent || context.AbilityId == 0 || context.ExecutionHint != ExecutionHint.Ability || !character.IsPlayerControlled || character.Player?.NetChannels == null)
        {
            return;
        }

        if (character.LastActivatedAbilityId == context.AbilityId && character.LastActivatedTime == context.InitTime)
        {
            context.ActivationMessageSent = true;
            return;
        }

        context.ActivationMessageSent = true;
        character.LastActivatedAbilityId = context.AbilityId;
        character.LastActivatedTime = context.InitTime;
        var message = new AeroMessages.GSS.Character.Event.AbilityActivated
        {
            ActivatedAbilityId = context.AbilityId,
            ActivatedTime = context.InitTime,
            AbilityCooldownsData = CreateAbilityCooldownsData(context.AbilityId, context.InitTime, character)
        };
        if (character.Player.NetChannels.TryGetValue(ChannelType.ReliableGss, out var channel))
        {
            channel.SendMessage(message, character.EntityId);
        }
    }

    /// <summary>AUDIT: tells the owning client its (predicted) activation was rejected so it can roll it back.</summary>
    public static void SendAbilityFailed(Context context, CharacterEntity character, uint abilityId, uint time)
    {
        if (!character.IsPlayerControlled || character.Player?.NetChannels == null)
        {
            return;
        }

        var message = new AeroMessages.GSS.Character.Event.AbilityFailed
        {
            FailedAbilityId = abilityId,
            Unk2 = 0,
            AbilityCooldownsData = CreateAbilityCooldownsData(0, time, character)
        };
        if (character.Player.NetChannels.TryGetValue(ChannelType.ReliableGss, out var channel))
        {
            channel.SendMessage(message, character.EntityId);
        }
    }

    /// <summary>
    /// AUDIT: runs an ammo ability (impact / touch / airburst / periodic) at a projectile position. The initiator is
    /// the shooter, the initiation position is the projectile position (so TargetPBAE with UseInitPos centres on the
    /// impact), and the directly hit entity (if any) is the initial target.
    /// </summary>
    public void HandleProjectileAbility(CharacterEntity source, StaticDB.Records.dbitems.Ammo ammo, uint abilityId, System.Numerics.Vector3 position, ulong hitEntityId)
    {
        if (source == null || abilityId == 0)
        {
            return;
        }

        var targets = new AptitudeTargets();
        if (hitEntityId != 0 && _shard.Entities.TryGetValue(hitEntityId, out var hitEntity) && hitEntity is IAptitudeTarget hitTarget)
        {
            targets.Push(hitTarget);
        }

        var abilityData = SDBInterface.GetAbilityData(abilityId);
        if (abilityData == null || abilityData.Chain == 0)
        {
            return;
        }

        try
        {
            var chain = Factory.LoadChain(abilityData.Chain);
            var result = new CommandResult { Success = true };
            var context = new Context(_shard, source)
            {
                ChainId = abilityData.Chain,
                AbilityId = abilityId,
                Targets = targets,
                InitTime = _shard.CurrentTime,
                InitPosition = position,
                ExecutionHint = ExecutionHint.Projectile,
            };
            chain.Execute(context, ref result);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Projectile ability {AbilityId} (ammo {AmmoId}) failed", abilityId, ammo?.Id);
        }
    }

    /// <summary>
    /// AUDIT pass 6: runs one of a deployable's own abilities (spawn, constructed, powered on/off, death). Retail evidence
    /// (2016-11-15 capture, research/captures/2016-11-15/DEPLOYABLE_EFFECTS.md): effects these abilities apply without an
    /// initiator override carry the deployable's owner as initiator (on every owned deployable seen), OverrideInitiator
    /// gives the deployable itself, and OverrideInitiatorWithTarget with no targeting command before it gives the owner
    /// (Heavy Turret effect 884). So the ability runs with Self = the deployable, Initiator = its owner and the owner as
    /// the initial target; a deployable without an owner (world pick-ups) is its own initiator.
    /// </summary>
    public (Context Context, CommandResult Result)? ExecuteDeployableAbility(IShard shard, IAptitudeTarget deployable, uint abilityId, Guid? executionId = null)
    {
        var abilityData = SDBInterface.GetAbilityData(abilityId);
        if (abilityData == null || abilityData.Chain == 0)
        {
            if (abilityData == null && abilityId != 0)
            {
                _logger.Warning("ExecuteDeployableAbility: Ability {AbilityId} has no apt::AbilityData row", abilityId);
            }

            return null;
        }

        var owner = deployable.Owner;
        var chain = Factory.LoadChain(abilityData.Chain);
        var result = new CommandResult { Success = true };
        var context = new Context(shard, deployable)
        {
            ExecutionId = executionId ?? Guid.NewGuid(),
            ChainId = abilityData.Chain,
            AbilityId = abilityId,
            Initiator = (IAptitudeTarget)owner ?? deployable,
            Targets = owner != null ? new AptitudeTargets(owner) : new AptitudeTargets(),
            InitTime = shard.CurrentTime,
            InitPosition = deployable.Position,
            ExecutionHint = ExecutionHint.Ability,
        };
        using var logContext = Serilog.Context.LogContext.PushProperty("ExecutionId", context.ExecutionId);
        chain.Execute(context, ref result);
        return (context, result);
    }

    public void HandleActivateAbility(IShard shard, IAptitudeTarget initiator, uint abilityId)
    {
        HandleActivateAbility(shard, initiator, abilityId, _shard.CurrentTime, new AptitudeTargets());
    }

    public void HandleTargetAbility(IShard shard, IAptitudeTarget initiator, uint abilityId, uint activationTime, AptitudeTargets targets)
    {
        HandleActivateAbility(shard, initiator, abilityId, activationTime, targets);
    }

    public void HandleDeactivateAbility(IShard shard, IAptitudeTarget initiator, uint abilityId)
    {
        _logger.Information("HandleDeactivateAbility: Entity {EntityId} deactivating Ability {AbilityId}", initiator.EntityId, abilityId);
        DoRemoveEffect(initiator, abilityId);
    }

    public void HandleActivateConsumable(IShard shard, IAptitudeTarget initiator, uint itemSdbId, uint activationTime)
    {
        var abilityModule = SDBInterface.GetAbilityModule(itemSdbId);
        if (abilityModule != null && abilityModule.AbilityChainId != 0)
        {
            _logger.Information("HandleActivateConsumable: Item {ItemSdbId} triggered Ability {AbilityId}", itemSdbId, abilityModule.AbilityChainId);
            HandleActivateAbility(shard, initiator, abilityModule.AbilityChainId, activationTime, new AptitudeTargets());
        }
        else
        {
            _logger.Warning("HandleActivateConsumable: Item {ItemSdbId} has no associated AbilityChain", itemSdbId);
        }
    }

    public static (uint localCooldown, uint globalCooldown) GetAbilityCooldowns(uint abilityId)
    {
        var abilityData = SDBInterface.GetAbilityData(abilityId);
        if (abilityData == null || abilityData.Chain == 0)
        {
            return (0, 300);
        }

        uint localCooldown = 0;
        uint globalCooldown = 0;
        uint next = abilityData.Chain;
        int depth = 0;
        while (next != 0 && depth < 50)
        {
            depth++;
            var baseCommandDef = SDBInterface.GetBaseCommandDef(next);
            if (baseCommandDef == null)
            {
                break;
            }

            if (baseCommandDef.Subtype == (uint)CommandType.InstantActivation)
            {
                var def = SDBInterface.GetInstantActivationCommandDef(baseCommandDef.Id);
                if (def != null)
                {
                    if (def.LocalCooldown > 0 && localCooldown == 0)
                    {
                        localCooldown = def.LocalCooldown;
                    }

                    if (def.GlobalCooldown > 0 && globalCooldown == 0)
                    {
                        globalCooldown = def.GlobalCooldown;
                    }
                }
            }
            else if (baseCommandDef.Subtype == (uint)CommandType.TimeCooldown)
            {
                var def = SDBInterface.GetTimeCooldownCommandDef(baseCommandDef.Id);
                if (def != null && def.Duration > 0 && localCooldown == 0)
                {
                    localCooldown = def.Duration;
                }
            }

            next = baseCommandDef.Next;
        }

        if (globalCooldown == 0)
        {
            globalCooldown = 300;
        }

        return (localCooldown, globalCooldown);
    }

    public static AbilityCooldownsData CreateAbilityCooldownsData(uint abilityId, uint activationTime, IAptitudeTarget target = null)
    {
        // AUDIT FIX: report the cooldowns the server actually applied (regop/category/global aware) when the character
        // has state for them; the static SDB walk below is only a fallback for activations that never reached an
        // activation command.
        if (target is CharacterEntity ch && (ch.AbilityCooldowns.Count > 0 || ch.CategoryCooldowns.Count > 0 || ch.GlobalCooldownEnd > activationTime))
        {
            // Retail layout (2016-11-15 capture): Group1 = per-ability cooldowns (Unk[0]=0), Group2 = category cooldowns
            // keyed by category id (Unk[0]=2), e.g. Charge 35366 -> Group2 {AbilityId=67, +13824 ms}, Group1 empty.
            var categories = new List<ActiveCooldown>();
            foreach (var kvp in ch.CategoryCooldowns)
            {
                if (kvp.Value > activationTime)
                {
                    categories.Add(new ActiveCooldown
                    {
                        AbilityId = kvp.Key,
                        Activated_Time = ch.CategoryCooldownStarts.TryGetValue(kvp.Key, out var cstart) ? cstart : activationTime,
                        ReadyAgain_Time = kvp.Value,
                        Unk = [2, 0, 0, 0, 0]
                    });
                }
            }

            var list = new List<ActiveCooldown>();
            foreach (var kvp in ch.AbilityCooldowns)
            {
                if (kvp.Value > activationTime)
                {
                    list.Add(new ActiveCooldown
                    {
                        AbilityId = kvp.Key,
                        Activated_Time = ch.AbilityCooldownStarts.TryGetValue(kvp.Key, out var start) ? start : activationTime,
                        ReadyAgain_Time = kvp.Value,
                        Unk = new byte[5]
                    });
                }
            }

            bool gcdActive = ch.GlobalCooldownEnd > activationTime;
            return new AbilityCooldownsData
            {
                ActiveCooldowns_Group1 = list.ToArray(),
                ActiveCooldowns_Group2 = categories.ToArray(),
                Unk = 0,
                GlobalCooldown_Activated_Time = gcdActive ? ch.GlobalCooldownStart : activationTime,
                GlobalCooldown_ReadyAgain_Time = gcdActive ? ch.GlobalCooldownEnd : activationTime
            };
        }

        var (localCooldown, globalCooldown) = GetAbilityCooldowns(abilityId);
        var activeCooldowns = new List<ActiveCooldown>();

        if (localCooldown > 0)
        {
            activeCooldowns.Add(new ActiveCooldown
            {
                AbilityId = abilityId,
                Activated_Time = activationTime,
                ReadyAgain_Time = activationTime + localCooldown,
                Unk = new byte[5]
            });
        }

        if (target is CharacterEntity character)
        {
            foreach (var kvp in character.AbilityCooldowns)
            {
                if (kvp.Key != abilityId && kvp.Value > activationTime)
                {
                    activeCooldowns.Add(new ActiveCooldown
                    {
                        AbilityId = kvp.Key,
                        Activated_Time = activationTime,
                        ReadyAgain_Time = kvp.Value,
                        Unk = new byte[5]
                    });
                }
            }
        }

        return new AbilityCooldownsData
        {
            ActiveCooldowns_Group1 = activeCooldowns.ToArray(),
            ActiveCooldowns_Group2 = Array.Empty<ActiveCooldown>(),
            Unk = 0,
            GlobalCooldown_Activated_Time = activationTime,
            GlobalCooldown_ReadyAgain_Time = activationTime + globalCooldown
        };
    }
}
