using System.Collections.Concurrent;
using System.Numerics;
using AeroMessages.GSS;
using AeroMessages.GSS.Character.Event;

namespace GameServer.Systems.Missions;

/// <summary>
/// BUG-0127 (Round 24): on entering an instance zone the client places the character before its collision chunks are
/// streamed, so it falls through the floor and lands far below the map (zone 1100: spawn Z 12.2, player ended at Z 0).
/// A server teleport to the same point once the zone is loaded leaves the player standing on the floor. After the
/// client reports ready in a non open-world zone, the spawn point is re-checked twice and the player is put back on
/// the ground at the spawn if it fell.
/// </summary>
public partial class MissionService
{
    private static readonly ulong[] SpawnSettleChecksMs = [3000, 8000, 15000];
    private readonly ConcurrentDictionary<ulong, (INetworkPlayer Player, Vector3 Target, ulong ReadyAt, int Next, float LastZ)> _spawnSettles = new();

    internal void ArmSpawnSettle(INetworkPlayer player)
    {
        if (player?.CharacterEntity == null || player.CurrentZone == null || player.CurrentZone.IsOpenWorld ||
            player is not NetworkPlayer np || np.CurrentSpawnPoint == null)
        {
            return;
        }

        var target = np.CurrentSpawnPoint.Position;
        var ground = _shard.Physics?.GetGroundHeight(target, 0, 4f, 60f);
        if (ground.HasValue)
        {
            target.Z = ground.Value + 0.5f;
        }

        _spawnSettles[player.PlayerId] = (player, target, _shard.CurrentTimeLong, 0, float.MaxValue);
    }

    private void TickSpawnSettles()
    {
        foreach (var (id, s) in _spawnSettles)
        {
            var c = s.Player.CharacterEntity;
            if (c == null || s.Player.CurrentZone?.ID != _shard.ZoneId)
            {
                _spawnSettles.TryRemove(id, out _);
                continue;
            }

            if (_shard.CurrentTimeLong < s.ReadyAt + SpawnSettleChecksMs[s.Next])
            {
                continue;
            }

            var horizontal = Vector2.Distance(new Vector2(c.Position.X, c.Position.Y), new Vector2(s.Target.X, s.Target.Y));
            // Only a player still falling is restored: one resting on a lower floor the server collision lacks
            // (zone 1154: the client floor is at Z 37.9, the server only has a roof at 186.6) is left there.
            bool falling = c.Position.Z < s.LastZ - 1f;
            if (c.Position.Z < s.Target.Z - 4f && horizontal < 8f && falling)
            {
                Logger.Warning("Spawn settle: player {Player} fell through zone {Zone} on load (Z {Z:F1}, floor {Floor:F1}); restoring spawn", id, _shard.ZoneId, c.Position.Z, s.Target.Z);
                TeleportToPoint(s.Player, s.Target);
            }

            if (s.Next + 1 >= SpawnSettleChecksMs.Length || horizontal >= 8f)
            {
                _spawnSettles.TryRemove(id, out _);
            }
            else
            {
                _spawnSettles[id] = s with { Next = s.Next + 1, LastZ = c.Position.Z };
            }
        }
    }

    internal static void TeleportToPoint(INetworkPlayer player, Vector3 destination)
    {
        var character = player.CharacterEntity;
        character.BeginServerTeleport(destination);
        character.SetPosition(destination);
        player.NetChannels[ChannelType.ReliableGss].SendMessage(new ForcedMovement
        {
            Data = new ForcedMovementData
            {
                Type = 1,
                Params1 = new ForcedMovementType1Params { Position = destination, Direction = character.AimDirection, Velocity = Vector3.Zero, Time = character.Shard.CurrentTime + 1 }
            },
            ShortTime = character.Shard.CurrentShortTime
        }, character.EntityId);
    }
}
