using System;
using System.Linq;
using System.Numerics;
using Aero.Protocol;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Command;
using AeroMessages.GSS.Character.Event;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Extensions;
using GameServer.Packets;
using GameServer.StaticDB;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.Interaction;
using Serilog;

namespace GameServer.Controllers.Character;

[Typecode(GssCharacterView.CombatController)]
public class CombatController : Base
{
    private ILogger _logger;

    public override void Init(INetworkClient client, IPlayer player, IShard shard, ILogger logger)
    {
        _logger = logger.ForContext<CharacterEntity>();
    }

    [MessageID(GssCharacterCommand.FireInputIgnored)]
    public void FireInputIgnored(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<FireInputIgnored>();
        _logger?.Debug("FireInputIgnored: Character 0x{CharId:X16}, Time {Time}, Ignored {Ignored}", player.CharacterEntity?.EntityId ?? 0, msg.Time, msg.Ignored);
    }

    [MessageID(GssCharacterCommand.FireBurst)]
    public void FireBurst(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var query = packet.Unpack<FireBurst>();
        player.CharacterEntity.SetFireBurst(query.Time);
        player.CharacterEntity.Shard?.EntityMan?.FlushChanges(player.CharacterEntity);
    }

    [MessageID(GssCharacterCommand.FireWeaponProjectile)]
    public void FireWeaponProjectile(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var fireWeaponProjectile = packet.Unpack<FireWeaponProjectile>();
        var character = player.CharacterEntity;

        Vector3? shooterVelocity = fireWeaponProjectile.HaveShooterVelocity == 1 ? fireWeaponProjectile.ShooterVelocity : null;

        var pendingAbility = character.TryConsumeAbilityProjectile(fireWeaponProjectile.Time);
        if (pendingAbility.HasValue)
        {
            var pending = pendingAbility.Value;
            character.Shard.WeaponSim.OnFireAbilityProjectile(character, pending, fireWeaponProjectile.Time, fireWeaponProjectile.AimDirection, shooterVelocity);

            var abilityProjectileFired = new AbilityProjectileFired
            {
                ShortTime = (ushort)fireWeaponProjectile.Time,
                MaybeHalfs = default,
                Aim = fireWeaponProjectile.AimDirection,
                AmmoType = (ushort)pending.AmmoType,
                Range = pending.Range,
                Unk1 = 0,
                Unk2 = pending.BurstCount,
                Unk3 = 0,
                Unk4 = 0,
                Unk5 = 0,
                Hardpoint = pending.Hardpoint,
                UnkFlag = 0,
                UnkFlaggedEntity = 0,
            };

            client.NetChannels[ChannelType.ReliableGss].SendMessage(abilityProjectileFired, character.EntityId);
        }
        else
        {
            // Rejected (rate of fire / exhausted clip): no projectile was created, so none is echoed.
            if (!player.HandleFireWeaponProjectile(fireWeaponProjectile.Time, fireWeaponProjectile.AimDirection, shooterVelocity))
            {
                return;
            }

            var weaponProjectileFired = new WeaponProjectileFired
            {
                ShortTime = (ushort)fireWeaponProjectile.Time,
                Aim = fireWeaponProjectile.AimDirection,
                HaveShooterVelocity = fireWeaponProjectile.HaveShooterVelocity,
                ShooterVelocity = fireWeaponProjectile.ShooterVelocity
            };

            client.NetChannels[ChannelType.ReliableGss].SendMessage(weaponProjectileFired, character.EntityId);
        }
    }

    /// <summary>
    /// AUDIT: client ragdoll-hit report for one of its traces (debugweapon trace types Ragdoll_Hit / Validated).
    /// The retail server does not answer it directly: in the 2016-11-15 capture only 168 of 759 reports are followed by
    /// a ProjectileHitReported, and 844 of 847 ProjectileHitReported events follow the server's own hit simulation
    /// (see ProjectileSim.SendProjectileHitReported). Damage is authoritative server-side, so the report is only
    /// logged; this also silences the "Unhandled message" warning (682x in the live log).
    /// </summary>
    [MessageID(GssCharacterCommand.ReportProjectileHit)]
    public void ReportProjectileHit(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var hit = packet.Unpack<ReportProjectileHit>();
        _logger?.Verbose("Client reported projectile hit trace={TraceRef} time={Time} material={Material}", hit.TraceRef, hit.ShortTime, hit.PhysicsMaterialId);
    }

    [MessageID(GssCharacterCommand.FireEnd)]
    public void FireEnd(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var query = packet.Unpack<FireEnd>();
        player.CharacterEntity.SetFireEnd(query.Time);
        player.CharacterEntity.Shard?.EntityMan?.FlushChanges(player.CharacterEntity);
    }

    [MessageID(GssCharacterCommand.FireCancel)]
    public void FireCancel(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var query = packet.Unpack<FireCancel>();
        player.CharacterEntity.SetFireCancel(query.Time);
        player.CharacterEntity.Shard?.EntityMan?.FlushChanges(player.CharacterEntity);
    }

    [MessageID(GssCharacterCommand.UseScope)]
    public void UseScope(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var query = packet.Unpack<UseScope>();
        player.CharacterEntity.SetFireMode(1, new FireModeData
        {
           Mode = (byte)query.InScope,
           Time = query.Time,
        });
        player.CharacterEntity.Shard?.EntityMan?.FlushChanges(player.CharacterEntity);
    }

    [MessageID(GssCharacterCommand.SelectWeapon)]
    public void SelectWeapon(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var query = packet.Unpack<SelectWeapon>();
        player.CharacterEntity.SetWeaponIndex(new WeaponIndexData
        {
            Index = query.SelectedWeaponIndex,
            Unk1 = query.Unk3,
            Unk2 = 0,
            Time = query.Time,
        });
        player.CharacterEntity.Shard?.EntityMan?.FlushChanges(player.CharacterEntity);
    }

    [MessageID(GssCharacterCommand.SelectFireMode)]
    public void SelectFireMode(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var query = packet.Unpack<SelectFireMode>();
        player.CharacterEntity.SetFireMode(0, new FireModeData
        {
           Mode = query.FireMode,
           Time = query.Time,
        });
        player.CharacterEntity.Shard?.EntityMan?.FlushChanges(player.CharacterEntity);
    }

    [MessageID(GssCharacterCommand.ReloadWeapon)]
    public void ReloadWeapon(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var query = packet.Unpack<ReloadWeapon>();
        player.CharacterEntity.SetWeaponReloaded(query.Time);
        player.CharacterEntity.Shard?.WeaponSim?.OnWeaponReloaded(player.CharacterEntity.EntityId);
        player.CharacterEntity.Shard?.EntityMan?.FlushChanges(player.CharacterEntity);
    }

    [MessageID(GssCharacterCommand.CancelReload)]
    public void CancelReload(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var query = packet.Unpack<CancelReload>();
        player.CharacterEntity.SetWeaponReloadCancelled(query.Time);
        player.CharacterEntity.Shard?.EntityMan?.FlushChanges(player.CharacterEntity);
    }

    [MessageID(GssCharacterCommand.ActivateConsumable)]
    public void ActivateConsumable(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var query = packet.Unpack<ActivateConsumable>();
        _logger.Information("ActivateConsumable {ItemSdbId}", query?.ItemSdbId);
        if (query == null)
        {
            return;
        }

        var character = player.CharacterEntity;
        var abilityModule = SDBInterface.GetAbilityModule(query.ItemSdbId);
        uint abilityId = abilityModule?.AbilityChainId ?? 0;

        // AUDIT: rental activation items whose ability is missing from the retail SDB (Jump Pad / Hoverpad / Ranger MGV
        // rentals) behave like their siblings: time-limited cache_item_unlocks of the reusable item, item consumed.
        if (character != null && abilityId != 0 && SDBInterface.GetAbilityData(abilityId) == null
            && StaticDB.RentalItems.Get(query.ItemSdbId) is { } rental
            && character.Player?.Inventory?.HasItemOrResource(query.ItemSdbId) == true)
        {
            uint expires = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds() + (uint)rental.DurationSeconds;
            character.GrantUnlocks("cache_item_unlocks", [rental.Unlock], expires);
            character.Player.Inventory.ConsumeItemOrResource(query.ItemSdbId, 1);
            return;
        }

        if (abilityId == 0 || character == null)
        {
            if (character != null)
            {
                AbilitySystem.SendAbilityFailed(null, character, abilityId, query.Time);
            }

            return;
        }

        var activationTime = query.Time;

        // AUDIT FIX: the player must actually own a single-use consumable (it could be activated from a stale hotbar).
        // Subtype 81 = reusable, flag 0x2080 = infinite/permanent, plus the three always-available default items.
        var rootItem = SDBInterface.GetRootItem(query.ItemSdbId);
        bool singleUse = rootItem != null && rootItem.ItemSubtype != 81 && (rootItem.Flags & 0x2080) == 0 && query.ItemSdbId != 56811 && query.ItemSdbId != 56826 && query.ItemSdbId != 75117;

        // AUDIT: reusable items owned as "cache_item_unlocks" (retail: LGVs, glider pads, pets; rentals until expiry)
        // are not inventory stacks and are never consumed.
        if (character.HasUnlock("cache_item_unlocks", query.ItemSdbId))
        {
            singleUse = false;
        }
        var inventory = character.Player?.Inventory;
        if (singleUse && inventory != null && !inventory.HasItemOrResource(query.ItemSdbId))
        {
            _logger.Information("ActivateConsumable: {ItemSdbId} not in inventory", query.ItemSdbId);
            AbilitySystem.SendAbilityFailed(null, character, abilityId, activationTime);
            return;
        }

        if (character.AbilityCooldowns.TryGetValue(abilityId, out uint cdEnd) && cdEnd > activationTime)
        {
            _logger.ForContext<AbilitySystem>()
                   .Information("ActivateConsumable: Item {ItemSdbId} (Ability {AbilityId}) on cooldown until {CdEnd} (now {Now})",
                       query.ItemSdbId, abilityId, cdEnd, activationTime);
            AbilitySystem.SendAbilityFailed(null, character, abilityId, activationTime);
            return;
        }

        var shard = character.Shard;
        var exec = shard.Abilities.ExecuteAbility(shard, character, abilityId, activationTime, new AptitudeTargets(), query.ItemSdbId);
        ReportActivationOutcome(client, player, character, abilityId, activationTime, exec);

        // AUDIT FIX: consume exactly once and only when the activation went through. Chains that contain a
        // ConsumeItem command consume the activating item themselves (Context.ItemConsumed); for the others we keep
        // the previous single-use heuristic (subtype 81 = reusable, flag 0x2080 = infinite/permanent).
        bool succeeded = exec is { } e && (e.Result.Success || e.Context.ActivationCommitted);
        if (succeeded && singleUse && !(exec?.Context.ItemConsumed ?? false))
        {
            inventory?.ConsumeItemOrResource(query.ItemSdbId, 1);
        }
    }

    [MessageID(GssCharacterCommand.ActivateAbility)]
    public void ActivateAbility(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var activateAbility = packet.Unpack<ActivateAbility>();
        _logger.Information("ActivateAbility Slot {AbilitySlotIndex}", activateAbility?.AbilitySlotIndex);
        if (activateAbility == null)
        {
            return;
        }

        // Get the ability id based on the slotted ability
        var abilitySlot = activateAbility.AbilitySlotIndex;
        var character = player.CharacterEntity;
        uint abilityId = 0;
        uint slottedModuleId = 0;

        // Using the local data until we can get the loadout remotely
        if (character.CurrentLoadout != null)
        {
            var moduleId = character.CurrentLoadout.GetAbilityModuleIdBySlotIndex(abilitySlot);
            slottedModuleId = moduleId;
            if (moduleId != 0)
            {
                var abilityModule = SDBInterface.GetAbilityModule(moduleId);
                if (abilityModule != null)
                {
                    abilityId = abilityModule.AbilityChainId;
                }
            }
        }

        // Defaults if we failed
        if (abilityId == 0)
        {
            // Ability1 - Default button 1
            if (abilitySlot == 0)
            {
            }

            // Ability2 - Default button 2
            if (abilitySlot == 1)
            {
            }

            // Ability3 - Default button 3
            if (abilitySlot == 2)
            {
            }

            // AbilityHKM - Default button 4
            if (abilitySlot == 3)
            {
            }

            // AbilityInteract - Default button E
            if (abilitySlot == 4)
            {
                abilityId = 187; // Interact
            }

            // Auxiliary - Default button G
            if (abilitySlot == 5)
            {
            }

            // AbilityMedical - Default button Q
            if (abilitySlot == 6)
            {
            }

            // AbilitySIN - Default button F
            if (abilitySlot == 13)
            {
                abilityId = 43; // 40? SIN Targetting
            }

            // Vehicle - Default button V
            if (abilitySlot == 16)
            {
            }

            // Auxiliary - Default button T
            if (abilitySlot == 17)
            {
            }
        }

        if (abilityId != 0)
        {
            var activationTime = activateAbility.Time;

            if (!AccordSkillSlotGate.CanActivate(character, abilitySlot))
            {
                AbilitySystem.SendAbilityFailed(null, character, abilityId, activationTime);
                return;
            }

            if (character.AbilityCooldowns.TryGetValue(abilityId, out uint cdEnd) && cdEnd > activationTime)
            {
                _logger.ForContext<AbilitySystem>()
                       .Information("ActivateAbility: Ability {AbilityId} on cooldown until {CdEnd} (now {Now})",
                           abilityId, cdEnd, activationTime);
                AbilitySystem.SendAbilityFailed(null, character, abilityId, activationTime);
                return;
            }

            // AUDIT FIX: AbilityActivated is no longer sent before the chain runs; see ReportActivationOutcome.
            _logger.ForContext<AbilitySystem>().Information("ActivateAbility {AbilityId} at {ActivatedTime}", abilityId, activationTime);

            var initiator = character as IAptitudeTarget;
            var shard = player.CharacterEntity.Shard;

            var targets = activateAbility.Targets
                .Select(eid => FindTargetEntity(shard, eid))
                .Where(e => e != null)
                .Cast<IAptitudeTarget>()
                .ToArray();

            // AbilityInteract (Default button E, slot 4, ability 187)
            if (abilitySlot == 4 || abilityId == 187)
            {
                BaseEntity interactableTarget = null;
                foreach (var t in targets)
                {
                    if (t is BaseEntity baseEntity && baseEntity.IsInteractable())
                    {
                        interactableTarget = baseEntity;
                        break;
                    }
                }

                if (interactableTarget == null && activateAbility.Targets.Length > 0)
                {
                    foreach (var eid in activateAbility.Targets)
                    {
                        var e = FindTargetEntity(shard, eid);
                        if (e is BaseEntity baseEntity && baseEntity.IsInteractable())
                        {
                            interactableTarget = baseEntity;
                            break;
                        }
                    }
                }

                // Fallback: If no target in packet, find nearest interactable entity within range
                if (interactableTarget == null)
                {
                    interactableTarget = shard.Entities.Values
                        .OfType<BaseEntity>()
                        .Where(e => e.IsInteractable() && Vector3.Distance(e.Position, character.Position) <= MathF.Max(e.Interaction?.Radius > 0 ? e.Interaction.Radius + 2.0f : 6.0f, 6.0f))
                        .OrderBy(e => Vector3.Distance(e.Position, character.Position))
                        .FirstOrDefault();
                }

                if (interactableTarget is IAptitudeTarget aptitudeTarget)
                {
                    if (targets.Length == 0)
                    {
                        targets = [aptitudeTarget];
                    }

                    _logger?.Information("Executing BeginInteractionCommand for Character 0x{CharId:X16} on Target 0x{TargetId:X16} (Type {TargetType})",
                        character.EntityId, interactableTarget.EntityId, interactableTarget.GetType().Name);
                    var beginCmd = new BeginInteractionCommand(1);
                    var cmdResult = new CommandResult { Success = true };
                    var context = new Context(shard, character)
                    {
                        ExecutionId = Guid.NewGuid(),
                        InitTime = activationTime,
                        Targets = new AptitudeTargets(aptitudeTarget)
                    };
                    beginCmd.Execute(context, ref cmdResult);
                }
                else
                {
                    _logger?.Warning("ActivateAbility Interact (Slot 4) for Character 0x{CharId:X16} but no interactable target found", character.EntityId);
                }
            }

            var exec = shard.Abilities.ExecuteAbility(shard, initiator, abilityId, activationTime, new AptitudeTargets(targets), slottedModuleId);
            ReportActivationOutcome(client, player, character, abilityId, activationTime, exec);

            // AUDIT pass 9: the activated item instance's module actions (Medical System prefixes, ability-module bonuses)
            if (exec is { } done && (done.Result.Success || done.Context.ActivationCommitted))
            {
                shard.Abilities.OnAbilityActivationCommitted(character, slottedModuleId, abilitySlot, activationTime);
            }
        }
        else
        {
            _logger.Information("ActivateAbility: nothing slotted in slot {Slot}", abilitySlot);
        }
    }

    /// <summary>
    /// AUDIT: answers the client after the ability chain ran: AbilityActivated (with the cooldowns really applied)
    /// when the activation committed, AbilityFailed when a requirement (cooldown, energy, state, ...) rejected it.
    /// </summary>
    private void ReportActivationOutcome(INetworkClient client, IPlayer player, CharacterEntity character, uint abilityId, uint activationTime, (Context Context, CommandResult Result)? exec)
    {
        if (exec is not { } e)
        {
            AbilitySystem.SendAbilityFailed(null, character, abilityId, activationTime);
            return;
        }

        if (e.Context.ActivationMessageSent)
        {
            return;
        }

        if (e.Result.Success || e.Context.ActivationCommitted)
        {
            AbilitySystem.SendAbilityActivated(e.Context, character);
        }
        else
        {
            _logger.Information("Ability {AbilityId} rejected by its chain ({Result})", abilityId, e.Result);
            AbilitySystem.SendAbilityFailed(e.Context, character, abilityId, activationTime);

            // This refusal has no verified payout. Explain the preserved item only to the current owning requester.
            if (e.Result.StatusCode == StatusCode.PINUnresolvedReward && abilityId == 41856
                && e.Context.AbilityId == abilityId && e.Context.ItemSdbId == 143125
                && character.Player is INetworkPlayer owner && ReferenceEquals(owner, client) && ReferenceEquals(owner, player)
                && ReferenceEquals(owner.CharacterEntity, character) && ReferenceEquals(owner.AssignedShard, character.Shard)
                && ReferenceEquals(e.Context.Shard, character.Shard) && ReferenceEquals(e.Context.Initiator, character)
                && ReferenceEquals(e.Context.Self, character)
                && character.Shard.Clients.TryGetValue(owner.SocketId, out var current) && ReferenceEquals(current, owner)
                && owner.Inventory?.HasItemOrResource(143125) == true)
            {
                owner.SendChat("This package cannot be opened right now. Your item has been kept.", Enums.ChatChannel.Encounter);
            }
        }
    }

    [MessageID(GssCharacterCommand.DeactivateAbility)]
    public void DeactivateAbility(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var deactivateAbility = packet.Unpack<DeactivateAbility>();
        var character = player.CharacterEntity;
        if (character == null)
        {
            return;
        }

        uint abilityId = 0;
        var abilitySlot = deactivateAbility.AbilitySlotIndex;

        if (character.CurrentLoadout != null)
        {
            var moduleId = character.CurrentLoadout.GetAbilityModuleIdBySlotIndex(abilitySlot);
            if (moduleId != 0)
            {
                var abilityModule = SDBInterface.GetAbilityModule(moduleId);
                if (abilityModule != null)
                {
                    abilityId = abilityModule.AbilityChainId;
                }
            }
        }

        if (abilityId == 0)
        {
            if (abilitySlot == 4)
            {
                abilityId = 187; // Interact
            }
            else if (abilitySlot == 13)
            {
                abilityId = 43; // SIN Targetting
            }
        }

        var isChanneledInteraction = false;
        if (abilitySlot == 4 || abilityId == 187)
        {
            if (character.InteractionTarget is BaseEntity baseEnt && baseEnt.Interaction?.DurationMs > 0 && character.InteractionTimer != null)
            {
                // Channeled interaction (e.g. SIN Uplink 2000ms): do NOT abort on key release.
                // In Firefall, 'E' starts the channeled interaction and it completes automatically unless cancelled by distance.
                _logger?.Debug("DeactivateAbility (Interact) ignored for active channeled interaction on Character 0x{CharId:X16}", character.EntityId);
                isChanneledInteraction = true;
            }
            else if (character.InteractionTarget is IAptitudeTarget aptitudeTarget)
            {
                _logger?.Information("Executing EndInteractionCommand for Character 0x{CharId:X16} on release (Target 0x{TargetId:X16})",
                    character.EntityId, character.InteractionTarget.EntityId);
                var endCmd = new EndInteractionCommand(1);
                var cmdResult = new CommandResult { Success = true };
                var context = new Context(character.Shard, character)
                {
                    ExecutionId = Guid.NewGuid(),
                    InitTime = character.Shard.CurrentTime,
                    Targets = new AptitudeTargets(aptitudeTarget)
                };
                endCmd.Execute(context, ref cmdResult);
            }
        }

        if (abilityId != 0 && !isChanneledInteraction)
        {
            character.Shard.Abilities.HandleDeactivateAbility(character.Shard, character, abilityId);
        }
    }

    private static IEntity FindTargetEntity(IShard shard, AeroMessages.Common.EntityId entityId)
    {
        if (shard.Entities.TryGetValue(entityId.Backing, out var entity))
        {
            return entity;
        }

        var stripped = entityId.Backing & 0xffffffffffffff00;
        if (shard.Entities.TryGetValue(stripped, out entity))
        {
            return entity;
        }

        if (entityId.Id != 0 && shard.Entities.TryGetValue(entityId.Id, out entity))
        {
            return entity;
        }

        return null;
    }
}
