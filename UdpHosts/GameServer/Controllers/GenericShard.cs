using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Aero.Protocol;
using AeroMessages.Control;
using AeroMessages.GSS.Generic;
using AeroMessages.Matrix;
using GameServer.Data;
using GameServer.Entities;
using GameServer.Extensions;
using GameServer.GRPC;
using GameServer.Packets;
using GameServer.StaticDB;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Encounters;
using GameServer.Test;
using Serilog;

namespace GameServer.Controllers;

[Typecode(GssTables.Ns.Root)]
public class GenericShard : Base
{
    private ILogger _logger;

    public override void Init(INetworkClient client, IPlayer player, IShard shard, ILogger logger)
    {
        _logger = logger.ForContext<GenericShard>();
    }

    [MessageID(GssMessage.ScheduleUpdateRequest)]
    public void ScheduleUpdateRequest(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var updateRequest = packet.Unpack<ScheduleUpdateRequest>();

        player.LastRequestedUpdate = client.AssignedShard.CurrentTime;
        player.RequestedClientTime = Math.Max(updateRequest.Time, player.RequestedClientTime);

        if (!player.FirstUpdateRequested)
        {
            player.FirstUpdateRequested = true;
            if (player is NetworkPlayer networkPlayer)
            {
                networkPlayer.InitializeSpawn();
            }
            else
            {
                player.Respawn();
            }
        }
    }

    [MessageID(GssMessage.UIToEncounterMessage)]
    public void UiToEncounter(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        // Round 9: ARES job board ("StartArc" {arc: N, board: M}, see Systems/Missions/ArcJobService).
        var msg = packet.Unpack<UIToEncounterMessage>();
        if (player is INetworkPlayer netPlayer && client.AssignedShard != null)
        {
            // Round 31: mission 635 loadout tutorial receipts ("OpenedLoadout", "ItemEquipped", "timeout").
            if (client.AssignedShard.Missions is Systems.Missions.MissionService missions &&
                missions.HandleLoadoutTutorialMessage(netPlayer, msg.Key1 ?? string.Empty, msg.Key2 ?? string.Empty, msg.JSON ?? string.Empty))
            {
                return;
            }

            // prod-1962 WorldMap.lua: Game.SendUIMessageToEncounter(0, "MAP_CLOSED", ...) each time the world map closes.
            if (string.Equals(msg.Key1, "MAP_CLOSED", StringComparison.Ordinal) || string.Equals(msg.Key2, "MAP_CLOSED", StringComparison.Ordinal))
            {
                client.AssignedShard.Missions?.HandleClientUIEvent(netPlayer, "world_map");
                return;
            }

            Systems.Missions.ArcJobService.HandleUiMessage(netPlayer, client.AssignedShard, msg.Key1 ?? string.Empty, msg.Key2 ?? string.Empty, msg.JSON ?? string.Empty);
        }
    }

    [MessageID(GssMessage.ServerProfiler_RequestNames)]
    public void ServerProfiler_RequestNames(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
    }

    [MessageID(GssMessage.LocalProximityAbilitySuccess)]
    public void LocalProximityAbilitySuccess(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var shard = client.AssignedShard;
        var abilities = client.AssignedShard.Abilities;

        var message = packet.Unpack<LocalProximityAbilitySuccess>();
        shard.Entities.TryGetValue(message.Source.Backing & 0xffffffffffffff00, out IEntity sourceEntity);
        var source = (IAptitudeTarget)sourceEntity;
        var targets = message.Targets
        .Where(entityId =>
        {
            try
            {
                return shard.Entities[entityId.Backing & 0xffffffffffffff00] != null;
            }
            catch
            {
                return false;
            }
        })
        .Select(entityId => (IAptitudeTarget)shard.Entities[entityId.Backing & 0xffffffffffffff00])
        .ToArray();

        abilities.HandleLocalProximityAbilitySuccess(shard, source, message.ClientProximityCommandId, message.Time, new AptitudeTargets(targets));
    }

    [MessageID(GssMessage.RemoteProximityAbilitySuccess)]
    public void RemoteProximityAbilitySuccess(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var shard = client.AssignedShard;
        var abilities = client.AssignedShard.Abilities;

        var message = packet.Unpack<RemoteProximityAbilitySuccess>();
        shard.Entities.TryGetValue(message.Source.Backing & 0xffffffffffffff00, out IEntity sourceEntity);
        var source = (IAptitudeTarget)sourceEntity;
        var targets = message.Targets
            .Where(targetId =>
            {
                try
                {
                    return shard.Entities[targetId.Backing & 0xffffffffffffff00] != null;
                }
                catch
                {
                    return false;
                }
            })
            .Select(targetId => (IAptitudeTarget)shard.Entities[targetId.Backing & 0xffffffffffffff00])
            .ToArray();

        abilities.HandleLocalProximityAbilitySuccess(shard, source, message.ClientProximityCommandId, message.Time, new AptitudeTargets(targets));
    }

    [MessageID(GssMessage.TrailRequest)]
    public void TrailRequest(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<TrailRequest>();
        _logger?.Information("TrailRequest: Id={Id}, Unk2={Unk2}, Origin={Origin}, Destination={Destination}", req.Id, req.Unk2, req.Origin, req.Destination);

        if (req.Unk2 == 2)
        {
            var clearResponse = new Trail
            {
                Unk1 = req.Id,
                Unk2 = req.Unk2,
                Points = []
            };
            client.NetChannels[ChannelType.ReliableGss].SendMessage(clearResponse, entityId);
            return;
        }

        var shard = client.AssignedShard ?? player?.CharacterEntity?.Shard;
        var zoneId = shard?.ZoneId ?? player?.CurrentZone?.ID ?? 448;

        var origin = req.Origin != Vector3.Zero ? req.Origin : (player?.CharacterEntity?.Position ?? req.Origin);
        var destination = req.Destination;

        if (destination == Vector3.Zero && player != null)
        {
            var activeMissionId = player.CharacterEntity?.ActiveMissionId ?? 0;
            if (activeMissionId > 0 && shard?.Missions != null)
            {
                var missionState = shard.Missions.GetPlayerMission(player.PlayerId, activeMissionId);
                var activeObj = missionState?.Objectives.Values
                    .FirstOrDefault(o => o.Status == 1 && o.WaypointId > 0);
                if (activeObj != null && activeObj.WaypointId > 0)
                {
                    destination = SDBInterface.GetMissionWaypointPosition(activeObj.WaypointId, zoneId);
                }
            }
        }

        if (destination == Vector3.Zero)
        {
            var emptyResponse = new Trail
            {
                Unk1 = req.Id,
                Unk2 = req.Unk2,
                Points = []
            };
            client.NetChannels[ChannelType.ReliableGss].SendMessage(emptyResponse, entityId);
            return;
        }

        var path = shard?.NavMesh?.FindPath(zoneId, origin, destination);
        var waypoints = new List<Vector3> { origin };
        if (path != null && path.Count > 0)
        {
            waypoints.AddRange(path);
        }
        if (waypoints[^1] != destination)
        {
            waypoints.Add(destination);
        }

        var generatedPoints = new List<Vector3>();
        const float maxStepDistance = 4.0f;

        for (int i = 0; i < waypoints.Count - 1; i++)
        {
            var p1 = waypoints[i];
            var p2 = waypoints[i + 1];
            float segDist = Vector3.Distance(p1, p2);
            int subSteps = Math.Max(1, (int)MathF.Ceiling(segDist / maxStepDistance));

            for (int s = 1; s <= subSteps; s++)
            {
                float t = s / (float)subSteps;
                var pt = Vector3.Lerp(p1, p2, t);

                var groundZ = shard?.Physics?.GetGroundHeight(pt, probeUp: 20f, probeDown: 50f);
                if (groundZ.HasValue)
                {
                    pt.Z = groundZ.Value + 0.35f;
                }

                generatedPoints.Add(pt);
            }
        }

        Vector3[] points;
        const int maxPoints = 80;
        if (generatedPoints.Count > maxPoints)
        {
            float ratio = (float)(generatedPoints.Count - 1) / (maxPoints - 1);
            var downsampled = new List<Vector3>(maxPoints);
            for (int i = 0; i < maxPoints - 1; i++)
            {
                int idx = (int)MathF.Round(i * ratio);
                downsampled.Add(generatedPoints[idx]);
            }
            downsampled.Add(generatedPoints[^1]);
            points = downsampled.ToArray();
        }
        else if (generatedPoints.Count > 0)
        {
            points = generatedPoints.ToArray();
        }
        else
        {
            points = [destination];
        }

        var response = new Trail
        {
            Unk1 = req.Id,
            Unk2 = req.Unk2,
            Points = points
        };

        client.NetChannels[ChannelType.ReliableGss].SendMessage(response, entityId);
        _logger?.Information("Trail response sent: Id={Id}, PointsCount={Count}", response.Unk1, response.Points.Length);
    }

    [MessageID(GssMessage.RequestLeaveZone)]
    public void RequestLeaveZone(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        _logger?.Information("Player {PlayerId} requested leave zone", player.PlayerId);
        NetworkPlayer.BeginExitZone(client);

        if (player is INetworkPlayer netPlayer && netPlayer.CurrentZone != null && !netPlayer.CurrentZone.IsOpenWorld)
        {
            var targetZoneId = netPlayer.ReturnZoneId != 0
                ? netPlayer.ReturnZoneId
                : ResolveDefaultReturnZoneId(netPlayer.CurrentZone.ID);
            var returnZone = DataUtils.GetZone(targetZoneId);
            netPlayer.EnterZone(returnZone);
        }
    }

    public static uint ResolveDefaultReturnZoneId(uint instanceZoneId)
    {
        // Sertao instances (M08-M14, OP03, Holdout Jericho, Defense of Dredge)
        if (instanceZoneId is 1134 or 1099 or 1106 or 1114 or 1155 or 1154 or 1008 or 1089 or 1163 or 1173)
        {
            return 1030; // Sertao
        }

        // Devil's Tusk instances (M15-M20, M22, Baneclaw, Kanaloa, Miru, High Tide)
        if (instanceZoneId is 803 or 864 or 1151 or 1007 or 1171 or 833 or 1181 or 1051 or 1022 or 1069 or 1093)
        {
            return 162; // Devil's Tusk / Diamond Head
        }

        // New Eden instances (M01-M07, default)
        return 448; // New Eden / Coral Forest
    }

    [MessageID(GssMessage.RequestLogout)]
    public void RequestLogout(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var resp = new CloseConnection { Unk = [0, 0, 0, 0] };
        client.NetChannels[ChannelType.Control].SendMessage(resp);

        var zone = player.CurrentZone;

        if (zone == null || !zone.IsOpenWorld || player.CharacterEntity == null)
        {
            return;
        }

        var playerPosition = player.CharacterEntity.Position;

        var defaultSpawn = zone.POIs != null && zone.POIs.TryGetValue("spawn", out var sp) ? sp : new Vector3(-380.0f, -428.0f, 428.5f);
        var minDistance = Vector3.DistanceSquared(playerPosition, defaultSpawn);
        var closestOutpostId = zone.DefaultOutpostId;

        if (client.AssignedShard.Outposts.TryGetValue(zone.ID, out var outposts))
        {
            foreach (var outpost in outposts)
            {
                var distance = Vector3.DistanceSquared(playerPosition, outpost.Value.Outpost_ObserverView.PositionProp);

                if (distance < minDistance)
                {
                    minDistance = distance;
                    closestOutpostId = outpost.Key;
                }
            }
        }

        uint elapsed = (uint)Math.Max(0, (long)DateTimeOffset.UtcNow.ToUnixTimeSeconds() - (long)player.ConnectedAt);
        LocalCharacterPersistence.SaveCharacterSession(
            player.CharacterId,
            zone.ID,
            closestOutpostId,
            elapsed,
            playerPosition.X,
            playerPosition.Y,
            playerPosition.Z,
            (uint)Math.Max(0, player.CharacterEntity?.CurrentHealth ?? 0));

        _ = GRPCService.SaveCharacterSessionDataAsync(
              player.CharacterId + 0xFE,
              zone.ID,
              closestOutpostId,
              elapsed);
    }

    [MessageID(GssMessage.RequestEncounterInfo)]
    public void RequestEncounterInfo(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<RequestEncounterInfo>();
        IEncounter encounter = null;
        client.AssignedShard?.Encounters?.TryGetValue(req.EncounterId.Backing, out encounter);
        var encJson = encounter != null
            ? System.Text.Json.JsonSerializer.Serialize(new { id = encounter.EntityId, type = encounter.GetType().Name, participants = encounter.Participants?.Count ?? 0 })
            : "{}";
        client.NetChannels[ChannelType.ReliableGss].SendMessage(new EncounterPublicInfo { EncounterId = req.EncounterId, EncounterJSON = encJson }, entityId);
    }

    [MessageID(GssMessage.RequestActiveEncounters)]
    public void RequestActiveEncounters(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var encounters = client.AssignedShard?.Encounters?.Values ?? [];
        var encList = encounters.Select(e => new { id = e.EntityId, type = e.GetType().Name, participants = e.Participants?.Count ?? 0 }).ToArray();
        var json = System.Text.Json.JsonSerializer.Serialize(encList);
        client.NetChannels[ChannelType.ReliableGss].SendMessage(new RequestActiveEncountersResponse { JSON = json }, entityId);
    }

    [MessageID(GssMessage.VotekickRequest)]
    public void VotekickRequest(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<VotekickRequest>();
        _logger?.Information("VotekickRequest target={Target} initiated by player={PlayerId}", req.Name, player.PlayerId);
    }

    [MessageID(GssMessage.VotekickResponse)]
    public void VotekickResponse(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var resp = packet.Unpack<VotekickResponse>();
        _logger?.Information("VotekickResponse voteId={VoteId} decision={Decision} by player={PlayerId}", resp.Unk1, resp.Unk2, player.PlayerId);
    }

    [MessageID(GssMessage.GlobalCounterRequest)]
    public void GlobalCounterRequest(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<GlobalCounterRequest>();
        client.NetChannels[ChannelType.ReliableGss].SendMessage(new GlobalCounterUpdate { Unk1 = req.Unk ?? string.Empty, Unk2 = 0 }, entityId);
    }

    [MessageID(GssMessage.CurrentLoadoutRequest)]
    public void CurrentLoadoutRequest(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var character = player.CharacterEntity;
        var response = new CurrentLoadoutResponse
        {
            PlayerId = new AeroMessages.Common.EntityId { Backing = character?.EntityId ?? entityId },
            Unk2 = 0,
            Unk3 = 0,
            Unk4 = string.Empty,
            Unk5 = string.Empty,
            Unk6 = 0,
            LoadoutConfigs = []
        };
        client.NetChannels[ChannelType.ReliableGss].SendMessage(response, entityId);
    }

    [MessageID(GssMessage.VendorProductRequest)]
    public void VendorProductRequest(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<VendorProductRequest>();
        var shard = client.AssignedShard ?? player.CharacterEntity?.Shard;
        if (shard?.Vendors == null)
        {
            return;
        }

        var response = shard.Vendors.BuildVendorProductsResponse(req.TerminalId);
        if (response != null)
        {
            client.NetChannels[ChannelType.ReliableGss].SendMessage(response, entityId);
        }
    }
}
