using System.Numerics;
using System.Threading;
using GameServer;
using GameServer.Data;
using CharacterEntity = GameServer.Entities.Character.CharacterEntity;

namespace PIN.Tests.TestHelpers;

public class TestPlayer : TestNetworkClient, INetworkPlayer
{
    public TestPlayer(IShard shard)
        : base(shard)
    {
    }

    public TestPlayer()
        : base(new FakeShard())
    {
    }

    public ulong PlayerId { get; set; } = 1001;
    public ulong CharacterId { get; set; } = 2002;
    public ulong EntityId => CharacterId & 0xffffffffffffff00;
    public CharacterEntity? CharacterEntity { get; set; }
    public CharacterInventory Inventory { get; set; } = null!;
    public IPlayer.PlayerStatus Status { get; set; } = IPlayer.PlayerStatus.Connected;
    public PlayerPreferences Preferences { get; } = new();
    public Zone CurrentZone { get; set; } = null!;
    public uint ConnectedAt { get; set; }
    public uint LastRequestedUpdate { get; set; }
    public uint RequestedClientTime { get; set; }
    public bool FirstUpdateRequested { get; set; }
    public bool CanReceiveGSS => true;
    public ulong SteamUserId { get; set; }

    public void Init(IShard shard)
    {
        AssignedShard = shard;
    }

    public void Login(ulong characterId)
    {
        CharacterId = characterId;
    }

    public void EnterZone(Zone zone, uint outpostId = 0)
    {
        CurrentZone = zone;
        Status = IPlayer.PlayerStatus.Loading;
    }

    public void EnterZoneAck()
    {
    }

    public void ExitZoneAck()
    {
    }

    public void Ready()
    {
    }

    public void Respawn()
    {
    }

    public void Jump()
    {
    }

    public void Tick(double deltaTime, ulong currentTime, CancellationToken ct)
    {
    }

    public uint FindClosestAvailableOutpost(Zone zone, uint targetOutpostId) => targetOutpostId;

    public void HandleFireWeaponProjectile(uint time, Vector3 aim, Vector3? shooterVelocity = null)
    {
    }

    public void RequestRevive(INetworkPlayer reviver)
    {
    }
}
