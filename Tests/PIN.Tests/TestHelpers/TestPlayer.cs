using System.Numerics;
using System.Threading;
using AeroMessages.GSS.Character;
using GameServer;
using GameServer.Data;
using GameServer.StaticDB.Records.customdata;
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
    public uint CurrentOutpostId { get; set; } = 0;
    public uint ReturnZoneId { get; set; } = 0;
    public SpawnPoint? CurrentSpawnPoint { get; set; }
    public uint ConnectedAt { get; set; }
    public uint LastRequestedUpdate { get; set; }
    public uint RequestedClientTime { get; set; }
    public bool FirstUpdateRequested { get; set; }
    public bool CanReceiveGSS => true;
    public ulong SteamUserId { get; set; }
    public int ConsecutiveLoginDays { get; set; } = 1;
    public int ClaimedStreakDay { get; set; } = 0;
    public bool DailyItemClaimed { get; set; } = false;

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
        if (CurrentZone != null && CurrentZone.IsOpenWorld)
        {
            ReturnZoneId = CurrentZone.ID;
        }

        CurrentZone = zone;
        Status = IPlayer.PlayerStatus.Loading;
        AssignedShard?.Missions?.OnPlayerEnteredZone(this, zone.ID);
    }

    public void EnterZoneAck()
    {
    }

    public void ExitZoneAck()
    {
    }

    public void Ready()
    {
        Status = IPlayer.PlayerStatus.Playing;
        if (CharacterEntity != null)
        {
            CharacterEntity.MovementState = unchecked((short)((ushort)CharacterEntity.MovementState | 0x0400));
            CharacterEntity.MovementStateContainer.MovementStateValue |= 0x0400;
            CharacterEntity.Alive = true;
            CharacterEntity.SetCharacterState(CharacterStateData.CharacterStatus.Living, (uint)(AssignedShard?.CurrentTime ?? 1000));
        }
    }

    public void Respawn()
    {
        Status = IPlayer.PlayerStatus.Playing;
        if (CharacterEntity != null)
        {
            CharacterEntity.MovementState = unchecked((short)((ushort)CharacterEntity.MovementState | 0x0400));
            CharacterEntity.MovementStateContainer.MovementStateValue |= 0x0400;
            CharacterEntity.Alive = true;
            CharacterEntity.SetCharacterState(CharacterStateData.CharacterStatus.Living, (uint)(AssignedShard?.CurrentTime ?? 1000));
        }
    }

    public void Jump()
    {
    }

    public void Tick(double deltaTime, ulong currentTime, CancellationToken ct)
    {
    }

    public uint FindClosestAvailableOutpost(Zone zone, uint targetOutpostId) => targetOutpostId;

    public bool HandleFireWeaponProjectile(uint time, Vector3 aim, Vector3? shooterVelocity = null)
    {
        return true;
    }

    public void RequestRevive(INetworkPlayer reviver)
    {
    }

    public void SendDailyLoginRewards(int claimedDay)
    {
    }

    public void ReloadVisualsFromPersistence()
    {
    }
}
