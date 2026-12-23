using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Numerics;
using System.Threading;
using AeroMessages.Common;
using AeroMessages.GSS;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Controller;
using AeroMessages.GSS.Character.Event;
using AeroMessages.Matrix;
using GameServer.Data;
using GameServer.GRPC;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.customdata;
using GameServer.Test;
using GrpcGameServerAPIClient;
using Serilog;
using CharacterEntity = GameServer.Entities.Character.CharacterEntity;
using TurretEntity = GameServer.Entities.Turret.TurretEntity;
using VehicleEntity = GameServer.Entities.Vehicle.VehicleEntity;
using VisualPaletteResolver = Shared.Common.Visuals.VisualPaletteResolver;

namespace GameServer;

public class NetworkPlayer : NetworkClient, INetworkPlayer
{
    public NetworkPlayer(IPEndPoint endPoint, uint socketId, ILogger logger)
        : base(endPoint, socketId, logger)
    {
        CharacterEntity = null;
        Status = IPlayer.PlayerStatus.Connecting;
        ConnectedAt = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }

    public ulong PlayerId { get; private set; }
    public ulong CharacterId { get; private set; }
    public CharacterEntity CharacterEntity { get; private set; }
    public IPlayer.PlayerStatus Status { get; private set; }
    public PlayerPreferences Preferences { get; private set; } = new();
    public Zone CurrentZone { get; private set; }
    public uint CurrentOutpostId { get; private set; }
    public uint ReturnZoneId { get; set; }
    public uint LastRequestedUpdate { get; set; }
    public uint RequestedClientTime { get; set; }
    public bool FirstUpdateRequested { get; set; }
    public ulong SteamUserId { get; set; }
    public int ConsecutiveLoginDays { get; set; } = 1;
    public int ClaimedStreakDay { get; set; } = 0;
    public bool DailyItemClaimed { get; set; } = false;
    public CharacterInventory Inventory { get; set; }
    public SpawnPoint? CurrentSpawnPoint { get; set; }
    public uint ConnectedAt { get; }
    public bool CanReceiveGSS => (Status.Equals(IPlayer.PlayerStatus.Playing) || Status.Equals(IPlayer.PlayerStatus.Loading)) && NetClientStatus.Equals(ClientStatus.Connected);

    public void Init(IShard shard)
    {
        Init(this, shard, shard);
    }

    private int _isLoggingIn;

    /// <summary>The client sends PlayerReady twice per zone entry (right after EnterZoneAck, then when its loading
    /// screen ends). The full inventory is sent once per entry; later changes go out as partial updates.</summary>
    private bool _readyInventorySent;

    public async void Login(ulong characterId)
    {
        if (Interlocked.CompareExchange(ref _isLoggingIn, 1, 0) != 0)
        {
            Logger.Warning("Ignoring duplicate concurrent Login packet for character {CharacterId}", characterId);
            return;
        }

        try
        {
            PlayerId = characterId != 0 ? characterId : 0x4658281c142e9f00ul;
            var guid = characterId & 0xffffffffffffff00;
            CharacterId = guid;
            Logger.Information("[PlayerInit][Character={CharacterId}] Starting login lifecycle for character", CharacterId);

            // Seamless reconnect: evict any previous session or orphaned entity for this character
            // BUG-0145: in every shard, not only the login shard (the old session can be inside an instance)
            foreach (var staleClient in (AssignedShard.Host?.AllClients ?? AssignedShard.Clients.Values)
                         .Where(c => c.CharacterId == CharacterId && c.SocketId != SocketId).ToList())
            {
                Logger.Information("Character {CharacterId} has a stale client session (SocketId: {SocketId}, zone {ZoneId}), evicting for reconnect",
                    CharacterId, staleClient.SocketId, staleClient.AssignedShard?.ZoneId ?? 0);
                (staleClient.AssignedShard ?? AssignedShard).MigrateOut(staleClient);
            }

            if (AssignedShard.Entities.TryGetValue(CharacterId, out var existing))
            {
                Logger.Information("Character {CharacterId} has an active/orphaned entity in shard, evicting previous entity for reconnect", CharacterId);
                AssignedShard.EntityMan.Remove(CharacterId);
            }

            // Begin setting up player character
            CharacterEntity = new CharacterEntity(AssignedShard, guid);
            CharacterEntity.Alive = false; // Player movement inputs accepted only after PlayerReady / Ready()
            Logger.Information("[PlayerInit][Character={CharacterId}][EntityId={EntityId}] Character entity created", CharacterId, CharacterEntity.EntityId);

        // Try to get remote character data
        CharacterAndBattleframeVisuals remoteData = null;
        try
        {
            remoteData = await GRPCService.GetCharacterAndBattleframeVisualsAsync((long)characterId);
        }
        catch
        {
            Logger.ForContext(typeof(GRPCService)).Debug("Could not get character over GRPC, will use fallback");
        }

        var localChar = LocalCharacterPersistence.LoadCharacter(characterId);

        // Load inventory so we get loadouts
        Inventory = new CharacterInventory(AssignedShard, this, CharacterEntity);
        if (localChar != null)
        {
            Inventory.LoadCharacterInventory(localChar);
            Systems.Persistence.InventoryAutosave.SetBaseline(CharacterId, localChar);
        }
        else
        {
            Inventory.LoadHardcodedInventory();
        }

        // Use remote data or fallback to setup character
        bool useRemoteData = true;
        int loadoutId;
        if (remoteData != null && useRemoteData)
        {
            CharacterEntity.LoadRemote(remoteData);
            // The persisted remote selection is ownership evidence even when local storage is unavailable.
            Inventory.EnsureBattleframeLoadout(remoteData.CharacterInfo.CurrentBattleframeSDBId);
            loadoutId = Inventory.GetLoadoutIdForChassis(remoteData.CharacterInfo.CurrentBattleframeSDBId);
        }
        else
        {
            if (localChar != null)
            {
                var headAccessories = localChar.Visuals?.HeadAccessories != null
                    ? localChar.Visuals.HeadAccessories.Select(item => (uint)item.Id).ToList()
                    : new List<uint>();

                var ornaments = localChar.Visuals?.Ornaments != null
                    ? localChar.Visuals.Ornaments.Select(item => (uint)item.Id).ToList()
                    : new List<uint>();

                var basicData = new BasicCharacterData
                {
                    CharacterInfo = new Data.BasicCharacterInfo
                    {
                        Name = localChar.Name,
                        Gender = (byte)localChar.Gender,
                        Race = 0,
                        TitleId = (ushort)localChar.TitleId,
                        CurrentBattleframeSDBId = (uint)localChar.FrameSdbId,
                        TimePlayed = localChar.TimePlayedSecs,
                        CurrentLevel = (uint)(localChar.CurrentLevel > 0 ? localChar.CurrentLevel : 1),
                        Experience = localChar.Experience
                    },
                    CharacterVisuals = new Data.BasicCharacterVisuals
                    {
                        Head = (uint)(localChar.Visuals?.Head?.Id is > 0 ? localChar.Visuals.Head.Id : (localChar.Gender == 1 ? 10026 : 10002)), // QA 2026-10-06: head 0 = no face
                        Eyes = (uint)(localChar.Visuals?.Eyes?.Id ?? 10001),
                        VoiceSet = (uint)(localChar.Visuals?.VoiceSet?.Id ?? 1001),
                        HeadAccessories = [.. headAccessories],
                        Ornaments = [.. ornaments],
                        SkinColor = ResolvePaletteColor((uint)(localChar.Visuals?.SkinColor?.Id ?? 0), localChar.Visuals?.SkinColor?.Value?.Color ?? 4273365544),
                        LipColor = localChar.Visuals?.LipColor?.Value?.Color ?? 4294903873,
                        EyeColor = ResolvePaletteColor((uint)(localChar.Visuals?.EyeColor?.Id ?? 0), localChar.Visuals?.EyeColor?.Value?.Color ?? 1633685600),
                        HairColor = ResolvePaletteColor((uint)(localChar.Visuals?.HairColor?.Id ?? 0), localChar.Visuals?.HairColor?.Value?.Color ?? 1917780001),
                        FacialHairColor = ResolvePaletteColor((uint)(localChar.Visuals?.FacialHairColor?.Id ?? 0), localChar.Visuals?.FacialHairColor?.Value?.Color ?? 1917780001)
                    }
                };
                CharacterEntity.Load(basicData);
                loadoutId = Inventory.GetLoadoutIdForChassis((uint)localChar.FrameSdbId);
                Logger.Information("Loaded character {Name} Level {Level} XP {Experience} with frame {FrameSdbId} (loadout {LoadoutId}) from persistent storage", localChar.Name, localChar.CurrentLevel, localChar.Experience, localChar.FrameSdbId, loadoutId);
            }
            else
            {
                CharacterEntity.Load(HardcodedCharacterData.FallbackData);
                loadoutId = Inventory.GetLoadoutIdForChassis(CharacterEntity.CurrentBattleframeSDBId);
            }
        }

        // Ensure progression level, XP, and achievements are synchronized from local storage if available
        var persistentChar = LocalCharacterPersistence.LoadCharacter(characterId);
        if (persistentChar == null && CharacterEntity.ProgressionChassisId == 0)
        {
            CharacterEntity.FrameProgression.LoadFromFile(null, 0, CharacterEntity.CurrentBattleframeSDBId, (int)CharacterEntity.CurrentLevel, CharacterEntity.ProgressionXp);
            CharacterEntity.BindFrameProgression(CharacterEntity.CurrentBattleframeSDBId);
        }

        if (persistentChar != null)
        {
            CharacterEntity.SetLevel((uint)(persistentChar.CurrentLevel > 0 ? persistentChar.CurrentLevel : 1));
            CharacterEntity.SetProgressionXp(persistentChar.Experience);

            // Release gate 2026-09-28: restore the active frame's own level/XP (legacy saves migrate their global level).
            uint progressionChassis = persistentChar.FrameSdbId > 0 ? (uint)persistentChar.FrameSdbId : CharacterEntity.CurrentBattleframeSDBId;
            CharacterEntity.FrameProgression.LoadFromFile(persistentChar.FrameProgression, persistentChar.LegacyFrameLevel, progressionChassis, persistentChar.CurrentLevel, persistentChar.Experience);
            CharacterEntity.BindFrameProgression(progressionChassis);
            CharacterEntity.SetEliteLevel(persistentChar.EliteRank);
            CharacterEntity.SetRedBeans(persistentChar.RedBeans);
            CharacterEntity.EliteXp = persistentChar.EliteXp;
            CharacterEntity.ElitePoints = persistentChar.ElitePoints;
            if (persistentChar.EliteUpgrades != null)
            {
                CharacterEntity.EliteUpgrades.Clear();
                CharacterEntity.EliteUpgrades.AddRange(persistentChar.EliteUpgrades);
            }


            if (persistentChar.CompletedAchievements != null)
            {
                foreach (var achId in persistentChar.CompletedAchievements)
                {
                    CharacterEntity.CompletedAchievements.Add(achId);
                    var achMission = StaticDB.SDBInterface.GetMission(achId);
                    if (achMission != null)
                    {
                        CharacterEntity.TotalAchievementPoints += achMission.Points;
                    }
                }
            }

            CharacterEntity.ActiveMissionId = persistentChar.ActiveMissionId;
            if (persistentChar.CompletedMissions != null)
            {
                foreach (var mId in persistentChar.CompletedMissions)
                {
                    CharacterEntity.CompletedMissions.Add(mId);
                }
            }
            CharacterEntity.TutorialCompleted = persistentChar.TutorialCompleted;
            CharacterEntity.ZoneUnlocks = persistentChar.ZoneUnlocks;
            CharacterEntity.RegionUnlocks = persistentChar.RegionUnlocks;
            if (persistentChar.FactionReputation != null)
            {
                foreach (var (factionId, points) in persistentChar.FactionReputation)
                {
                    CharacterEntity.FactionReputation[factionId] = points;
                }
            }

            if (persistentChar.UnlockExpiry != null)
            {
                foreach (var (k, v) in persistentChar.UnlockExpiry)
                {
                    CharacterEntity.UnlockExpiry[k] = v;
                }
            }

            if (persistentChar.Unlocks != null)
            {
                foreach (var (group, ids) in persistentChar.Unlocks)
                {
                    // AUDIT: pass-2/3 builds stored hair/beard unlocks as "head_accessories"; the client type is "head_accessory"
                    CharacterEntity.AddUnlocksWithoutNotify(group == "head_accessories" ? "head_accessory" : group, ids);
                }
            }
            if (persistentChar.CurrentHealth > 0)
            {
                CharacterEntity.SetCurrentHealth((int)persistentChar.CurrentHealth);
            }

            var (newStreak, newClaimedDay, newDailyClaimed) = LocalCharacterPersistence.CalculateLoginStreak(
                persistentChar.LastLoginDate,
                persistentChar.ConsecutiveDays,
                persistentChar.ClaimedStreakDay,
                persistentChar.DailyItemClaimed,
                DateTime.UtcNow);

            ConsecutiveLoginDays = newStreak;
            ClaimedStreakDay = newClaimedDay;
            DailyItemClaimed = newDailyClaimed;

            var todayStr = DateTime.UtcNow.ToString("yyyy-MM-dd");
            LocalCharacterPersistence.SaveCharacterDailyStreak(
                characterId,
                todayStr,
                ConsecutiveLoginDays,
                ClaimedStreakDay,
                DailyItemClaimed);
        }

        // Apply saved perks to loadout config
        var perks = LocalCharacterPersistence.GetFramePerks(characterId, loadoutId.ToString());
        if (perks.Count > 0)
        {
            Inventory.SetLoadoutPerks(loadoutId, perks);
        }

        // Release gate 2026-09-28: each frame's perk pool follows its own level (PerkLoadoutRules).
        foreach (var chassis in Inventory.GetLoadoutChassisIds())
        {
            Inventory.SetPerkBandwidth(Inventory.GetLoadoutIdForChassis(chassis), Systems.Transactions.PerkLoadoutRules.BandwidthForLevel(CharacterEntity.GetFrameLevel(chassis)));
        }

        // Round 8: restore each loadout's 24 h perk lock-in timer from the economy ledger.
        var perkLedger = Shared.Common.Economy.EconomyLedger.Get(characterId);
        foreach (var ownedLoadoutId in Inventory.GetLoadoutIds())
        {
            Inventory.SetPerkRespecLock(ownedLoadoutId, Shared.Common.Economy.EconomyLedger.PerkLockRemainingSeconds(perkLedger, ownedLoadoutId, DateTime.UtcNow));
        }

        if (loadoutId == 0)
        {
            loadoutId = Inventory.GetLoadoutIdForChassis(76164);
        }

        var loadoutRefData = Inventory.GetLoadoutReferenceData(loadoutId)
            ?? Inventory.GetLoadoutReferenceData(Inventory.GetLoadoutIdForChassis(76164));
        if (loadoutRefData == null)
        {
            throw new InvalidOperationException("Starter assault loadout is unavailable");
        }
        var loadout = new CharacterLoadout(loadoutRefData);
        if (persistentChar?.Visuals != null)
        {
            ApplyWarpaintToLoadout(loadout, persistentChar.Visuals);
        }

        AssignedShard.Admin.ApplyEquipmentOverrides(this, loadout);
        CharacterEntity.ApplyLoadout(loadout);

        // Collision data should have been initialized now, create physics representation
        AssignedShard.Physics.CreateKineticEntity(CharacterEntity);

        CharacterEntity.SetControllingPlayer(this);
        CharacterEntity.CanBleedout = true;
        AssignedShard.CharacterLifecycle.OnCharacterCreated(CharacterEntity);
        CharacterEntity.SetCharacterState(CharacterStateData.CharacterStatus.Spawning, AssignedShard.CurrentTime);
        Status = IPlayer.PlayerStatus.LoggedIn;

        // Register entity with EntityManager so that KeyframeRequests and routing succeed
        AssignedShard.EntityMan.Add(CharacterEntity.EntityId, CharacterEntity);

        // WelcomeToTheMatrix
        var wel = new WelcomeToTheMatrix { PlayerID = PlayerId, Unk1 = [], Unk2 = [] };
        NetChannels[ChannelType.Matrix].SendMessage(wel);

        uint zoneId = AssignedShard.ZoneId;
        Zone zone = DataUtils.GetZone(zoneId);
        uint outpostId = remoteData != null && remoteData.CharacterInfo.LastZoneId == zoneId && remoteData.CharacterInfo.LastOutpostId != 0 && (zoneId != 448 || remoteData.CharacterInfo.LastOutpostId != 17)
            ? FindClosestAvailableOutpost(zone, remoteData.CharacterInfo.LastOutpostId)
            : zone.DefaultOutpostId;

        Logger.Information("Zone {zoneId} Outpost {outpostId}", zoneId, outpostId);

        EnterZone(zone, outpostId);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to complete login for character {CharacterId}", characterId);
            _isLoggingIn = 0;
        }
    }

    public void EnterZoneAck()
    {
        RegisterZoneCharacter();
        AssignedShard.EntityMan.OnPlayerJoin(this);
        Inventory.SendFullInventory();
        SendLoginPackets();
        Logger.Information("[PlayerInit][Character={CharacterId}] EnterZoneAck received; entity registered, initial inventory and login packets sent", CharacterId);
    }

    internal void RegisterZoneCharacter()
    {
        // Exit cleanup disposes the old body. Same-shard reentry does not pass
        // through ShardHost.Transfer's body creation; cross-shard entry may have
        // already created one. Register exactly one body in either path.
        var physics = AssignedShard.Physics;
        if (physics != null && !physics.HasEntity(CharacterEntity))
        {
            physics.CreateKineticEntity(CharacterEntity);
        }

        if (!AssignedShard.Entities.ContainsKey(CharacterEntity.EntityId))
        {
            AssignedShard.EntityMan.Add(CharacterEntity.EntityId, CharacterEntity);
        }
    }

    public void SendLoginPackets()
    {
        // 1. DailyLoginRewardsUpdateEvt: Populate Daily Login Calendar & Streaks
        SendDailyLoginRewards(ClaimedStreakDay);

        // 2. Missions: Initialize active / starter tutorial mission tracker
        AssignedShard.Missions?.InitializePlayerMissions(this);

        // 3. Daily Challenges
        var dailyChallenges = SDBInterface.GetMissions().Where(m => m.Frequency == 3).Select(m => (int)m.Id).ToArray();
        var nextMidnight = DateTime.UtcNow.Date.AddDays(1);
        var timeRemaining = (uint)Math.Max(0, (nextMidnight - DateTime.UtcNow).TotalSeconds);
        var dailyInfo = new AeroMessages.GSS.Generic.SetClientDailyInfo
        {
            Unk1 = timeRemaining,
            Unk2 = dailyChallenges
        };
        // SetClientDailyInfo is a generic message, typically routed to the player's character entity
        NetChannels[ChannelType.ReliableGss].SendMessage(dailyInfo, CharacterEntity.EntityId);
    }

    public void SendDailyLoginRewards(int claimedDay)
    {
        var nowUtc = DateTime.UtcNow;

        // Build 31 LoginData entries for the visible calendar window (c_CenterDayIndex=16 = today).
        // Client shows days 1..31, today is at index 16 (c_CenterDayIndex).
        // So we send entries for today-15 to today+15.
        const int visibleDays = 31;
        const int centerDayIndex = 16; // 1-based index of "today" in the visible window

        var loginDataEntries = new DailyRewardsLoginData[visibleDays];
        for (int i = 0; i < visibleDays; i++)
        {
            int dayOffset = i + 1 - centerDayIndex; // -15 to +15
            var date = nowUtc.Date.AddDays(dayOffset);
            var epoch = (uint)new DateTimeOffset(date, TimeSpan.Zero).ToUnixTimeSeconds();

            // Unk3=1 means this day's daily item is claimed.
            // Only the "today" slot (dayOffset==0) tracks live claimed state.
            // Past days before last login date are treated as unclaimed (missed) for simplicity.
            byte unk3 = (dayOffset == 0 && DailyItemClaimed) ? (byte)1 : (byte)0;

            loginDataEntries[i] = new DailyRewardsLoginData
            {
                Epoch = epoch,
                Date = date.ToString("yyyy-MM-dd"),
                Unk3 = unk3,
                Unk4 = 0
            };
        }

        var dailyLoginMsg = new DailyLoginRewardsUpdateEvt
        {
            // CalendarId 10001 is the production calendar in the SDB (Febâ€“May 2015, RepeatMode=1).
            // The client uses RepeatMode to cycle through its entries based on the date sent.
            // CalendarId=1 does NOT exist in the SDB â€” sending it caused empty item data (black screen).
            CalendarId = Systems.Economy.DailyLoginCalendar.CalendarId,
            // PIN (BUG-0153): the real streak, not a constant 7 (the panel showed "7 consecutive logins" and offered
            // Claim on days the server then refused).
            StreakLength = (uint)Math.Clamp(ConsecutiveLoginDays, 1, 7),
            StreakBuybackPrice = 10,
            LoginData = loginDataEntries,
            StreakData =
            [
                new DailyRewardStreakData
                {
                    DayId = 1,
                    Day = 1,
                    Display = 1,
                    LastClaimTime = claimedDay >= 1 ? (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds() : 0,
                    StreakItems =
                    [
                        new DailyRewardStreakItemData
                        {
                            StreakItem = 86704,
                            StreakItemCount = 250
                        }
                    ]
                },
                new DailyRewardStreakData
                {
                    DayId = 2,
                    Day = 2,
                    Display = 2,
                    LastClaimTime = claimedDay >= 2 ? (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds() : 0,
                    StreakItems =
                    [
                        new DailyRewardStreakItemData
                        {
                            StreakItem = 86704,
                            StreakItemCount = 500
                        }
                    ]
                },
                new DailyRewardStreakData
                {
                    DayId = 3,
                    Day = 3,
                    Display = 3,
                    LastClaimTime = claimedDay >= 3 ? (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds() : 0,
                    StreakItems =
                    [
                        new DailyRewardStreakItemData
                        {
                            StreakItem = 86708,
                            StreakItemCount = 5
                        }
                    ]
                },
                new DailyRewardStreakData
                {
                    DayId = 4,
                    Day = 4,
                    Display = 4,
                    LastClaimTime = claimedDay >= 4 ? (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds() : 0,
                    StreakItems =
                    [
                        new DailyRewardStreakItemData
                        {
                            StreakItem = 86704,
                            StreakItemCount = 1000
                        }
                    ]
                },
                new DailyRewardStreakData
                {
                    DayId = 5,
                    Day = 5,
                    Display = 5,
                    LastClaimTime = claimedDay >= 5 ? (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds() : 0,
                    StreakItems =
                    [
                        new DailyRewardStreakItemData
                        {
                            StreakItem = 86708,
                            StreakItemCount = 10
                        }
                    ]
                },
                new DailyRewardStreakData
                {
                    DayId = 6,
                    Day = 6,
                    Display = 6,
                    LastClaimTime = claimedDay >= 6 ? (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds() : 0,
                    StreakItems =
                    [
                        new DailyRewardStreakItemData
                        {
                            StreakItem = 86704,
                            StreakItemCount = 2000
                        }
                    ]
                },
                new DailyRewardStreakData
                {
                    DayId = 7,
                    Day = 7,
                    Display = 7,
                    LastClaimTime = claimedDay >= 7 ? (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds() : 0,
                    StreakItems =
                    [
                        new DailyRewardStreakItemData
                        {
                            StreakItem = 86373,
                            StreakItemCount = 1
                        }
                    ]
                }
            ]
        };
        NetChannels[ChannelType.ReliableGss].SendMessage(dailyLoginMsg, CharacterEntity.EntityId);
    }

    public static void BeginExitZone(INetworkClient client)
    {
        client.NetChannels[ChannelType.Matrix].SendMessage(new ExitZone());

        // Retire the source entity before EnterZone can reassign the player or register it
        // again in the same shard. ExitZoneAck has no transition identity and can arrive
        // after EnterZoneAck; it must never remove the destination entity.
        if (client is NetworkPlayer player && player.CharacterEntity is { } character
            && player.AssignedShard.Entities.TryGetValue(character.EntityId, out var sourceEntity)
            && ReferenceEquals(sourceEntity, character))
        {
            player.AssignedShard.EntityMan.Remove(character);
        }
    }

    public void ExitZoneAck()
    {
        Logger.Debug("[PlayerInit][Character={CharacterId}] ExitZoneAck received; source cleanup was performed before zone entry", CharacterId);
    }

    public void Respawn()
    {
        RespawnCore(null);
    }

    public void InitializeSpawn()
    {
        RespawnCore(CurrentSpawnPoint);
    }

    private void RespawnCore(SpawnPoint initialSpawn)
    {
        CharacterEntity.ClearAllActiveEffects();
        CharacterEntity.ClearAllCombatFlags();
        CharacterEntity.ClearAllStatModifiers();
        CharacterEntity.PassiveExecutionIds.Clear();
        CharacterEntity.PassivesDirty = true; // AUDIT: passives come back after respawn

        CharacterEntity?.DismountVehicle(notifyClient: true);

        CharacterEntity.SetInteractionTarget(null);

        var outpostId = FindClosestAvailableOutpost(CurrentZone, CurrentOutpostId);
        SpawnPoint spawnPoint;
        if (initialSpawn != null)
        {
            spawnPoint = initialSpawn;
        }
        else if (outpostId != 0 && CurrentZone != null && AssignedShard.Outposts.TryGetValue(CurrentZone.ID, out var zoneOutposts) && zoneOutposts.TryGetValue(outpostId, out var op))
        {
            spawnPoint = op.RandomSpawnPoint;
        }
        else if (CurrentZone?.POIs != null && CurrentZone.POIs.TryGetValue("spawn", out var spPos))
        {
            spawnPoint = new SpawnPoint { Position = spPos };
        }
        else
        {
            spawnPoint = new SpawnPoint { Position = new Vector3(-380.0f, -428.0f, 428.5f) };
        }

        CharacterEntity.PositionAtSpawnPoint(spawnPoint);
        CharacterEntity.SetSpawnTime(AssignedShard.CurrentTime);

        var aimDir = CharacterEntity.AimDirection != Vector3.Zero
            ? CharacterEntity.AimDirection
            : (spawnPoint.AimDirection != Vector3.Zero ? spawnPoint.AimDirection : Vector3.UnitY);

        var forcedMove = new ForcedMovement
        {
            Data = new ForcedMovementData
            {
                Type = 1,
                Unk1 = 0,
                HaveUnk2 = 0,
                Params1 = new ForcedMovementType1Params { Position = spawnPoint.Position, Direction = aimDir, Velocity = Vector3.Zero, Time = AssignedShard.CurrentTime + 1 }
            },
            ShortTime = AssignedShard.CurrentShortTime
        };
        NetChannels[ChannelType.ReliableGss].SendMessage(forcedMove, CharacterEntity.EntityId);

        var respawnMsg = new Respawned { ShortTime = AssignedShard.CurrentShortTime, Unk1 = 0, Unk2 = 0 };
        NetChannels[ChannelType.ReliableGss].SendMessage(respawnMsg, CharacterEntity.EntityId);

        var baseController = CharacterEntity.Character_BaseController;

        // Update 1
        CharacterEntity.SetSpawnTime(AssignedShard.CurrentTime);
        CharacterEntity.SetCharacterState(CharacterStateData.CharacterStatus.Respawning, AssignedShard.CurrentTime);
        CharacterEntity.SetSpawnPose();
        baseController.RespawnTimesProp = new RespawnTimesData(); 
        baseController.RespawnTimesProp = null; // Make the field dirty so we send clear because we probably should send clear. At some point investigaste if this is neccessary.
        baseController.TimedDailyRewardProp = Systems.Economy.PlaytimeReward.OnSpawn(baseController.TimedDailyRewardProp, AssignedShard.CurrentTime, CharacterId, DateTime.UtcNow);
        NetChannels[ChannelType.ReliableGss].SendChanges(baseController, CharacterEntity.EntityId);

        // Update 2
        CharacterEntity.SetCharacterState(CharacterStateData.CharacterStatus.Living, AssignedShard.CurrentTime + 1);
        baseController.GibVisualsIdProp = new GibVisuals { Id = 0, Time = AssignedShard.CurrentTime + 1 };
        baseController.RespawnTimesProp = new RespawnTimesData(); // Shake it up
        baseController.RespawnTimesProp = null; // It's dirt
        // TestDrive finding (2026-10-03): only the client-facing property was set, so after a respawn the server kept
        // CurrentHealth = 0 (from the death) while the client showed full health. Restore the authoritative value.
        CharacterEntity.SetCurrentHealth(CharacterEntity.MaxHealth.Value > 0 ? CharacterEntity.MaxHealth.Value : HardcodedCharacterData.MaxHealth);
        baseController.CurrentHealthProp = CharacterEntity.CurrentHealth > 0 ? CharacterEntity.CurrentHealth : HardcodedCharacterData.MaxHealth;
        baseController.MaxHealthProp = new MaxVital { Value = HardcodedCharacterData.MaxHealth, Time = AssignedShard.CurrentTime };
        baseController.CurrentShieldsProp = 0;
        bool copaUnlocked = CharacterEntity.CompletedMissions.Contains(636) || CharacterEntity.CompletedMissions.Contains(469) || CharacterEntity.TutorialCompleted;
        // PIN RECONSTRUCTION FIX (BUG-0076): grant the unlock bits for the zone being entered, and
        // set both candidate ZoneUnlocks bits (see Systems/World/MapUnlocks).
        var loginZoneUnlockBits = Systems.World.MapUnlocks.ZoneBitsForZone(AssignedShard?.ZoneId ?? 448);
        var loginRegionUnlockBits = Systems.World.MapUnlocks.RegionMaskForZone(AssignedShard?.ZoneId ?? 448);
        baseController.ZoneUnlocksProp = copaUnlocked ? (CharacterEntity.ZoneUnlocks | loginZoneUnlockBits) : CharacterEntity.ZoneUnlocks;
        baseController.RegionUnlocksProp = copaUnlocked ? (CharacterEntity.RegionUnlocks | loginRegionUnlockBits) : CharacterEntity.RegionUnlocks;
        baseController.PersonalFactionStanceProp = new PersonalFactionStanceData
        {
            Friendly = new PersonalFactionStanceBitfield { NumFactions = 50, Bitfield = [0x09, 0x0e, 0x5d, 0xff, 0x5f, 0x08, 0x00, 0x00] },
            Hostile = new PersonalFactionStanceBitfield { NumFactions = 50, Bitfield = [0xf2, 0x00, 0x20, 0x00, 0x00, 0xf2, 0x00, 0x00] }
        };
        NetChannels[ChannelType.ReliableGss].SendChanges(baseController, CharacterEntity.EntityId);

        // PIN RECONSTRUCTION AUDIT FIX (H-5): Apply jetpack thruster FX only when the character's
        // frame grants the jetpack permission flag. This prevents ground-locked frames (LGV driver,
        // turret operator) from incorrectly displaying thruster particles at login.
        // Effect 986 = thruster trail FX, Effect 472 = jetpack idle FX (confirmed via SDB scan).
        // NOTE (Polish): Effect IDs are currently hard-coded but should eventually map to frame VfxEffects.
        if (CharacterEntity.CurrentPermissions[AeroMessages.GSS.Character.Controller.PermissionFlagsData.CharacterPermissionFlags.jetpack])
        {
            CharacterEntity.AddEffect(AssignedShard.Abilities.Factory.LoadEffect(986), new Systems.Aptitude.Context(AssignedShard, CharacterEntity)
            {
                InitTime = AssignedShard.CurrentTime,
            });
            CharacterEntity.AddEffect(AssignedShard.Abilities.Factory.LoadEffect(472), new Systems.Aptitude.Context(AssignedShard, CharacterEntity)
            {
                InitTime = AssignedShard.CurrentTime,
            });
        }

        var combatController = CharacterEntity.Character_CombatController ?? new CombatController();
        combatController.CombatTimer_0Prop = AssignedShard.CurrentTime;
        combatController.PermissionFlagsProp = CharacterEntity.PermissionFlags;
        NetChannels[ChannelType.ReliableGss].SendChanges(combatController, CharacterEntity.EntityId);

        // InventoryUpdate
        Inventory.SendFullInventory();
        Inventory.EnablePartialUpdates = true;

        AssignedShard.Physics.UpdateEntity(CharacterEntity);
        CharacterEntity.Alive = true; // Accept MovementInputs only after Respawn
        CharacterEntity.MovementState = unchecked((short)((ushort)CharacterEntity.MovementState | 0x0400));
        CharacterEntity.MovementStateContainer.MovementStateValue |= 0x0400;
        CharacterEntity.RefreshMovementView();
        AssignedShard.CharacterLifecycle.OnCharacterCreated(CharacterEntity);
    }

    public void Ready()
    {
        Status = IPlayer.PlayerStatus.Playing;

        if (CharacterEntity != null && CurrentZone != null)
        {
            CharacterEntity.MovementState = unchecked((short)((ushort)CharacterEntity.MovementState | 0x0400));
            CharacterEntity.MovementStateContainer.MovementStateValue |= 0x0400;
            CharacterEntity.RefreshMovementView();

            var outpostId = FindClosestAvailableOutpost(CurrentZone, CurrentOutpostId);
            SpawnPoint defaultSpawn;
            if (outpostId != 0 && AssignedShard.Outposts.TryGetValue(CurrentZone.ID, out var zoneOutposts) && zoneOutposts.TryGetValue(outpostId, out var op))
            {
                defaultSpawn = op.RandomSpawnPoint;
            }
            else if (CurrentZone.POIs != null && CurrentZone.POIs.TryGetValue("spawn", out var sp))
            {
                defaultSpawn = new SpawnPoint { Position = sp };
            }
            else
            {
                defaultSpawn = new SpawnPoint { Position = new Vector3(-380.0f, -428.0f, 428.5f) };
            }
            var spawnPoint = CurrentSpawnPoint ?? defaultSpawn;

            // If character fell through map during loading or drifted far away, anchor firmly to ground spawn
            if ((CurrentZone.ID == 448 && CharacterEntity.Position.Z < 350.0f) || CharacterEntity.Position.Z < spawnPoint.Position.Z - 30.0f || Vector3.Distance(CharacterEntity.Position, spawnPoint.Position) > 50.0f)
            {
                CharacterEntity.PositionAtSpawnPoint(spawnPoint);
                var aimDir = CharacterEntity.AimDirection != Vector3.Zero
                    ? CharacterEntity.AimDirection
                    : (spawnPoint.AimDirection != Vector3.Zero ? spawnPoint.AimDirection : Vector3.UnitY);

                var forcedMove = new ForcedMovement
                {
                    Data = new ForcedMovementData
                    {
                        Type = 1,
                        Unk1 = 0,
                        HaveUnk2 = 0,
                        Params1 = new ForcedMovementType1Params { Position = spawnPoint.Position, Direction = aimDir, Velocity = Vector3.Zero, Time = AssignedShard.CurrentTime + 1 }
                    },
                    ShortTime = AssignedShard.CurrentShortTime
                };
                NetChannels[ChannelType.ReliableGss].SendMessage(forcedMove, CharacterEntity.EntityId);
                AssignedShard.Physics?.UpdateEntity(CharacterEntity);
            }

            // 1. Mark character Alive and transition state from Spawning to Living
            CharacterEntity.Alive = true;
            CharacterEntity.SetCharacterState(CharacterStateData.CharacterStatus.Living, AssignedShard.CurrentTime);

            var baseController = CharacterEntity.Character_BaseController;
            if (baseController != null)
            {
                baseController.GibVisualsIdProp = new GibVisuals { Id = 0, Time = AssignedShard.CurrentTime };
                baseController.RespawnTimesProp = new RespawnTimesData();
                baseController.RespawnTimesProp = null;
                int currentHp = CharacterEntity.CurrentHealth > 0 ? CharacterEntity.CurrentHealth : HardcodedCharacterData.MaxHealth;
                baseController.CurrentHealthProp = currentHp;
                baseController.MaxHealthProp = new MaxVital { Value = HardcodedCharacterData.MaxHealth, Time = AssignedShard.CurrentTime };
                baseController.CurrentShieldsProp = Math.Max(0, CharacterEntity.CurrentShields);
                baseController.TimedDailyRewardProp = Systems.Economy.PlaytimeReward.OnSpawn(baseController.TimedDailyRewardProp, AssignedShard.CurrentTime, CharacterId, DateTime.UtcNow);

                var respawnZoneUnlockBits = Systems.World.MapUnlocks.ZoneBitsForZone(AssignedShard?.ZoneId ?? 448);
                var respawnRegionUnlockBits = Systems.World.MapUnlocks.RegionMaskForZone(AssignedShard?.ZoneId ?? 448);
                bool copaUnlocked = CharacterEntity.CompletedMissions.Contains(636) || CharacterEntity.CompletedMissions.Contains(469) || CharacterEntity.TutorialCompleted || CharacterEntity.ZoneUnlocks != 0;
                var effectiveZoneUnlocks = (copaUnlocked || CharacterEntity.ZoneUnlocks != 0) ? (CharacterEntity.ZoneUnlocks | respawnZoneUnlockBits) : respawnZoneUnlockBits;
                var effectiveRegionUnlocks = (copaUnlocked || CharacterEntity.RegionUnlocks != 0) ? (CharacterEntity.RegionUnlocks | respawnRegionUnlockBits) : respawnRegionUnlockBits;
                CharacterEntity.ZoneUnlocks = effectiveZoneUnlocks;
                CharacterEntity.RegionUnlocks = effectiveRegionUnlocks;
                baseController.ZoneUnlocksProp = effectiveZoneUnlocks;
                baseController.RegionUnlocksProp = effectiveRegionUnlocks;
                baseController.PersonalFactionStanceProp = new PersonalFactionStanceData
                {
                    Friendly = new PersonalFactionStanceBitfield { NumFactions = 50, Bitfield = [0x09, 0x0e, 0x5d, 0xff, 0x5f, 0x08, 0x00, 0x00] },
                    Hostile = new PersonalFactionStanceBitfield { NumFactions = 50, Bitfield = [0xf2, 0x00, 0x20, 0x00, 0x00, 0xf2, 0x00, 0x00] }
                };

                NetChannels[ChannelType.ReliableGss].SendChanges(baseController, CharacterEntity.EntityId);
            }

            // 2. Add Jetpack (986) & Glider (472) effects so movement capabilities are active
            CharacterEntity.AddEffect(AssignedShard.Abilities.Factory.LoadEffect(986), new Systems.Aptitude.Context(AssignedShard, CharacterEntity)
            {
                InitTime = AssignedShard.CurrentTime,
            });
            CharacterEntity.AddEffect(AssignedShard.Abilities.Factory.LoadEffect(472), new Systems.Aptitude.Context(AssignedShard, CharacterEntity)
            {
                InitTime = AssignedShard.CurrentTime,
            });

            // 3. CombatController initialization
            var combatController = CharacterEntity.Character_CombatController ?? new CombatController();
            combatController.CombatTimer_0Prop = AssignedShard.CurrentTime;
            combatController.PermissionFlagsProp = CharacterEntity.PermissionFlags;
            NetChannels[ChannelType.ReliableGss].SendChanges(combatController, CharacterEntity.EntityId);

            // 4. Send full inventory (once per zone entry) and enable partial updates
            if (!_readyInventorySent)
            {
                Inventory.SendFullInventory();
                _readyInventorySent = true;
            }

            Inventory.EnablePartialUpdates = true;

            // 5. Update physics representation and notify lifecycle
            AssignedShard.Physics?.UpdateEntity(CharacterEntity);
            AssignedShard.CharacterLifecycle?.OnCharacterCreated(CharacterEntity);

            // Refresh the native cache after the client has finished loading its owned character.
            AssignedShard.EntityMan.SendEliteLevelsInitialization(this, CharacterEntity);

            AssignedShard.Missions?.OnPlayerReady(this);

            if (CharacterEntity.CurrentLoadout != null)
            {
                NetChannels[ChannelType.ReliableGss].SendMessage(new ProgressionXPRefresh()
                {
                    Frames = [
                        new ()
                        {
                            ChassisID = CharacterEntity.CurrentLoadout.ChassisID,
                            XpValue1 = CharacterEntity.ProgressionXp,
                            XpValue2 = CharacterEntity.ProgressionXp,
                            CurrentLevel = (byte)CharacterEntity.CurrentLevel,
                            Unk = 0,
                        },
                    ]
                }, CharacterEntity.EntityId);
            }

            Logger.Information("[PlayerInit][Character={CharacterId}] Client ready received; movement unlocked and playable state entered (Alive=true, State=Living)", CharacterId);

            // PIN RECONSTRUCTION FIX (BUG-0081, 2026-09-22): removed an unconditional
            // SendConsoleCommand("screenshot") that fired here every time a player finished
            // loading into the world, forcing an automatic client-side screenshot capture on
            // every login. This has no equivalent in original Firefall client/server behavior -
            // screenshots there are only ever player-initiated (the \screenshot chat command,
            // see ScreenshotChatCommand.cs, still works unchanged). This appears to have been a
            // leftover QA/evidence-capture hook rather than intended gameplay behavior.
        }

        SendUnlocks();
    }

    public void SendUnlocks()
    {
        // Grant Certificate 5499 to enable Bounties interface after client is ready
        CharacterEntity.AddUnlocksWithoutNotify("certificate", [5499]);

        // QA 2026-10-09: the retail login sent market_slots 1..8 (2016-11-15 capture, UNLOCKS.md). Without them the
        // Marketplace "Sell"/"Transactions" tabs had zero listing slots.
        CharacterEntity.AddUnlocksWithoutNotify("market_slots", [1, 2, 3, 4, 5, 6, 7, 8]);

        // AUDIT: full unlock list as the retail server sends it at login (2016-11-15 capture, research/captures/
        // 2016-11-15/UNLOCKS.md): one group per unlock type; class certificates are sent per frame
        // (UnlockGroupEntry.Unk1 = chassis); owned chassis are listed in "battleframe". Unlocks granted by items
        // (UnlockCerts/UnlockWarpaints/...) are persisted and restored here.
        var groups = new List<UnlockGroup>();
        var chassisList = Inventory?.GetLoadoutChassisIds() ?? [];
        foreach (var (key, ids) in CharacterEntity.Unlocks.Where(g => !CharacterEntity.ServerOnlyUnlockGroups.Contains(g.Key) && g.Value.Count > 0))
        {
            var entries = ids.Where(v => CharacterEntity.HasUnlock(key, v)).OrderBy(v => v).Select(v => CharacterEntity.UnlockEntry(key, v)).ToList();
            if (key == "certificate")
            {
                foreach (var chassis in chassisList)
                {
                    entries.AddRange(StaticDB.FrameCertificates.For(chassis).Select(c => new UnlockGroupEntry { UnlockId = c, HaveUnk1 = 1, Unk1 = chassis }));
                }
            }

            groups.Add(new UnlockGroup { Key = key, AddEntries = entries.ToArray(), RemEntries = [] });
        }

        if (chassisList.Count > 0)
        {
            groups.Add(new UnlockGroup { Key = "battleframe", AddEntries = chassisList.Select(c => new UnlockGroupEntry { UnlockId = c }).ToArray(), RemEntries = [] });
        }

        // The retail wire format chains 255-entry chunks for longer lists; Aero writes a single count byte, so long groups
        // are split over several messages (the first clears, the following ones are additive).
        const int MaxEntries = 254;
        bool first = true;
        var pending = new List<UnlockGroup>();
        foreach (var g in groups)
        {
            for (int offset = 0; offset < Math.Max(1, g.AddEntries.Length); offset += MaxEntries)
            {
                pending.Add(new UnlockGroup { Key = g.Key, AddEntries = g.AddEntries.Skip(offset).Take(MaxEntries).ToArray(), RemEntries = [] });
                SendPendingUnlocks(pending, ref first);
            }
        }

        if (first)
        {
            pending.Clear();
            SendPendingUnlocks(pending, ref first, force: true);
        }

        // AUDIT: account status effects (VIP, boosts) that are still active are put back on the character.
        CharacterEntity.ApplyAccountStatusEffects();

        // AUDIT: persisted faction reputation (retail sends the full list at login, see the 2016-11-15 capture).
        if (CharacterEntity.FactionReputation.Count > 0)
        {
            NetChannels[ChannelType.ReliableGss].SendMessage(new FactionReputationUpdate
            {
                Data = CharacterEntity.FactionReputation.Select(kv => new FactionReputationData { FactionId = (byte)kv.Key, Points = unchecked((uint)kv.Value) }).ToArray(),
                HideUiNotification = 1,
            }, CharacterEntity.EntityId);
        }
    }

    private void SendPendingUnlocks(List<UnlockGroup> pending, ref bool first, bool force = false)
    {
        if (pending.Count == 0 && !force)
        {
            return;
        }

        NetChannels[ChannelType.ReliableGss].SendMessage(new UnlocksUpdate
        {
            ClearExistingData = (sbyte)(first ? 1 : 0),
            Groups = pending.ToArray(),
        }, CharacterEntity.EntityId);
        first = false;
        pending.Clear();
    }

    public void RequestRevive(INetworkPlayer reviver)
    {
        if (reviver == null || CharacterEntity == null)
        {
            return;
        }

        AssignedShard.CharacterLifecycle.TryRevive(CharacterEntity, reviver.CharacterEntity);
    }

    public void Jump()
    {
        CharacterEntity.TimeSinceLastJump = -1;
    }

    public void Tick(double deltaTime, ulong currentTime, CancellationToken ct)
    {
        // PIN RECONSTRUCTION AUDIT FIX (M-12): Login state progression.
        // Current states: Connected â†’ LoggingIn â†’ Loading â†’ Playing
        // This is a minimal functional FSM for single-shard operation.
        // A full FSM would add: timeout guards per state, error/disconnect recovery paths,
        // shard migration handshake (MigrateIn/MigrateOut), and re-login throttle.
        switch (Status)
        {
            case IPlayer.PlayerStatus.Connected:
                // Advance to LoggingIn immediately â€” the Matrix handshake that set Connected
                // has already validated the client version and assigned a socket ID.
                Status = IPlayer.PlayerStatus.LoggingIn;
                break;
            case IPlayer.PlayerStatus.Loading:
                // Loading state is managed by the login flow in SendInitialState/SendZoneData.
                // Transition to Playing happens when the client sends PlayerReady.
                break;
            case IPlayer.PlayerStatus.Playing:
                // Active play state â€” all game updates are driven by entity tick and network tick.
                break;
        }
    }

    public uint FindClosestAvailableOutpost(Zone zone, uint targetOutpostId = 0)
    {
        if (zone == null)
        {
            return 0;
        }

        bool haveOutposts = AssignedShard.Outposts.TryGetValue(zone.ID, out var outposts);
        if (!haveOutposts || outposts == null || outposts.Count == 0)
        {
            return 0;
        }
        else if (targetOutpostId == 0)
        {
            return zone.DefaultOutpostId;
        }

        if (outposts.TryGetValue(targetOutpostId, out var targetOutpost))
        {
            if (!targetOutpost.IsCapturedByHostiles)
            {
                return targetOutpostId;
            }
        }

        Vector3 sourcePosition = targetOutpost?.Outpost_ObserverView.PositionProp ?? Vector3.Zero;
        Vector3 defaultSpawn = zone.POIs != null && zone.POIs.TryGetValue("spawn", out var sp) ? sp : new Vector3(-380.0f, -428.0f, 428.5f);

        var minDistance = targetOutpost != null ? Vector3.DistanceSquared(sourcePosition, defaultSpawn) : float.MaxValue;
        var closestOutpostId = zone.DefaultOutpostId;

        foreach (var outpost in outposts)
        {
            if (outpost.Value.IsCapturedByHostiles)
            {
                continue;
            }

            var distance = Vector3.DistanceSquared(sourcePosition, outpost.Value.Outpost_ObserverView.PositionProp);
            if (distance < minDistance)
            {
                minDistance = distance;
                closestOutpostId = outpost.Key;
            }
        }

        return closestOutpostId;
    }

    public bool HandleFireWeaponProjectile(uint time, Vector3 aim, Vector3? shooterVelocity = null)
    {
        return AssignedShard.WeaponSim.OnFireWeaponProjectile(CharacterEntity, time, aim, shooterVelocity);
    }

    /// <summary>
    /// PIN RECONSTRUCTION FIX (BUG-0072): zone-aware last-resort spawn resolution. The hardcoded
    /// fallback in <see cref="EnterZone"/> is a New Eden (448) coordinate, which is meaningless in
    /// any other zone - entering Diamond Head (162), whose terrain sits roughly 350m lower, it would
    /// have placed the player far above/outside the world. Any outpost registered for the target
    /// zone is a far better answer, and OutpostEntity always exposes at least one spawn point (it
    /// synthesizes one from the outpost's own position when the static data defines none).
    /// </summary>
    private SpawnPoint ResolveAnyOutpostSpawn(uint zoneId)
    {
        if (AssignedShard?.Outposts != null && AssignedShard.Outposts.TryGetValue(zoneId, out var zoneOutposts))
        {
            foreach (var outpost in zoneOutposts.Values)
            {
                return outpost.RandomSpawnPoint;
            }
        }

        return null;
    }

    internal void PrepareZoneChannels()
    {
        // A zone handoff reuses the established UDP session. Reusing reliable
        // sequence numbers makes destination keyframes look like old packets.
        // Only the first zone entry starts a fresh GSS stream; Matrix is unchanged.
        if (CurrentZone == null)
        {
            ResetChannels();
        }
    }

    public void EnterZone(Zone z, uint outpostId = 0)
    {
        _readyInventorySent = false;
        if (CurrentZone != null && CurrentZone.IsOpenWorld)
        {
            ReturnZoneId = CurrentZone.ID;
        }

        // PIN RECONSTRUCTION FIX (BUG-0072): make this shard the active host for the target zone
        // before building the EnterZone message below. Previously AssignedShard.Physics.ZoneFileTimestamp
        // only ever reflected whichever zone was loaded at process startup (always 448), so a
        // transition to any other zone (e.g. 162/Diamond Head) sent a stale/mismatched timestamp
        // for the target ZoneId and the client rejected it with "Unable to load the required zone".
        // ActivateZone loads the target zone's physics/collision (updating ZoneFileTimestamp to match)
        // and spawns its zone entities the first time it is activated; it no-ops if this zone is
        // already the active one. This is a single-shard zone switch (every connected player moves
        // with the shard), not true independent multi-zone hosting.
        // Release gate 2026-09-28: with a ShardHost, move to the shard that hosts this zone (per party for
        // instances) instead of switching the zone of the whole shard.
        if (AssignedShard.Host is { } shardHost && AssignedShard.Settings.MultiShardZones)
        {
            shardHost.Transfer(this, z.ID);
        }
        else
        {
            AssignedShard.ActivateZone(z.ID);
        }

        PrepareZoneChannels();

        // BUG-0122: a direct open-world entry without an outpost (instance return, leave-instance, admin) used the
        // zone's default POI, which in Sertao (1030) lies inside the return gateway: the player bounced back to
        // New Eden on the first movement. Arrive at the zone's arrival hub, as gateway transitions do.
        if (outpostId == 0 && z.IsOpenWorld && z.DefaultOutpostId != 0)
        {
            outpostId = z.DefaultOutpostId;
        }

        SpawnPoint spawnPoint;
        var localChar = LocalCharacterPersistence.LoadCharacter(CharacterId);
        if (localChar != null && (localChar.LastZoneId == z.ID || localChar.LastZoneId == 0) && (localChar.LastPosX != 0 || localChar.LastPosY != 0 || localChar.LastPosZ != 0))
        {
            spawnPoint = new SpawnPoint { Position = new Vector3(localChar.LastPosX, localChar.LastPosY, localChar.LastPosZ) };
            Logger.Information("[PlayerInit][Character={CharacterId}] Resolved saved persistent spawn point at Zone {ZoneId}: ({X:F1}, {Y:F1}, {Z:F1})",
                CharacterId, z.ID, spawnPoint.Position.X, spawnPoint.Position.Y, spawnPoint.Position.Z);
        }
        else if (outpostId != 0 && AssignedShard.Outposts.TryGetValue(z.ID, out var zoneOutposts) && zoneOutposts.TryGetValue(outpostId, out var op))
        {
            spawnPoint = op.RandomSpawnPoint;
            Logger.Information("[PlayerInit][Character={CharacterId}] Resolved outpost spawn point at Outpost {OutpostId}: ({X:F1}, {Y:F1}, {Z:F1})",
                CharacterId, outpostId, spawnPoint.Position.X, spawnPoint.Position.Y, spawnPoint.Position.Z);
        }
        else if (z.POIs != null && z.POIs.TryGetValue("spawn", out var spPos))
        {
            spawnPoint = new SpawnPoint { Position = spPos };
            Logger.Information("[PlayerInit][Character={CharacterId}] Resolved zone default POI spawn point: ({X:F1}, {Y:F1}, {Z:F1})",
                CharacterId, spawnPoint.Position.X, spawnPoint.Position.Y, spawnPoint.Position.Z);
        }
        else if (ResolveAnyOutpostSpawn(z.ID) is { } zoneOutpostSpawn)
        {
            spawnPoint = zoneOutpostSpawn;
            Logger.Information("[PlayerInit][Character={CharacterId}] Resolved zone {ZoneId} outpost fallback spawn point: ({X:F1}, {Y:F1}, {Z:F1})",
                CharacterId, z.ID, spawnPoint.Position.X, spawnPoint.Position.Y, spawnPoint.Position.Z);
        }
        else
        {
            spawnPoint = new SpawnPoint { Position = new Vector3(-380.0f, -428.0f, 428.5f) };

            if (z.ID != 448)
            {
                // PIN RECONSTRUCTION FIX (BUG-0072): this last-resort coordinate is a New Eden (448)
                // position. Reaching it for any other zone means the player is about to be placed at
                // coordinates that do not belong to the zone they are entering, so make that loud
                // rather than silently dropping them out of the world.
                Logger.Warning("[PlayerInit][Character={CharacterId}] No spawn point could be resolved for zone {ZoneId}; falling back to a New Eden coordinate, which is almost certainly wrong for this zone", CharacterId, z.ID);
            }

            Logger.Information("[PlayerInit][Character={CharacterId}] Resolved fallback default spawn point: ({X:F1}, {Y:F1}, {Z:F1})",
                CharacterId, spawnPoint.Position.X, spawnPoint.Position.Y, spawnPoint.Position.Z);
        }

        CurrentSpawnPoint = spawnPoint;

        // Ensure character entity is placed at the respawn point
        CharacterEntity.PositionAtSpawnPoint(spawnPoint);
        CharacterEntity.SetSpawnPose();

        CurrentZone = z;
        CurrentOutpostId = outpostId;

        AssignedShard?.Missions?.OnPlayerEnteringZone(this, z.ID);
        AssignedShard?.Missions?.OnPlayerEnteredZone(this, z.ID);

        var msg = new EnterZone
        {
            InstanceId = AssignedShard.InstanceId,
            ZoneId = CurrentZone.ID,
            ZoneTimestamp = AssignedShard.Physics.ZoneFileTimestamp ?? (long)CurrentZone.Timestamp,
            ZoneFlags = 0,
            ZoneOwner = "r5_exec",
            StreamingProtocol = 0x4c5f,
            SvnRevision = 0x0c9f5,
            HotfixLevel = 0,
            MatchId = 0,
            Unk2 = 0,
            SimulationSeedMs = 0x63e2db5e,
            ZoneName = CurrentZone.Name,
            HaveDevZoneInfo = 0,
            ZoneTimeSyncInfo = new ZoneTimeSyncData { FictionDateTimeOffsetMicros = 0, DayLengthFactor = 12.0F, DayPhaseOffset = 0.896445870399F },
            GameClockInfo = new GameClockInfoData
            {
                MicroUnix_1 = 1478970208392232,
                MicroUnix_2 = 1478774752697322,
                Timescale = 1.0,
                Unk3 = 0,
                Unk4 = 0,
                Paused = 0
            },
            SpectatorModeFlag = 0
        };

        NetChannels[ChannelType.Matrix].SendMessage(msg);

        Status = IPlayer.PlayerStatus.Loading;
    }

    public void ReloadVisualsFromPersistence()
    {
        try
        {
            if (CharacterEntity == null || Status != IPlayer.PlayerStatus.Playing)
            {
                return;
            }

            var localChar = LocalCharacterPersistence.LoadCharacter(CharacterId);
            if (localChar == null)
            {
                return;
            }

            var headAccessories = localChar.Visuals?.HeadAccessories != null
                ? localChar.Visuals.HeadAccessories.Select(item => (uint)item.Id).Where(id => id > 0).ToList()
                : new List<uint>();

            if (localChar.Visuals?.Hair != null && localChar.Visuals.Hair.Id > 0 && !headAccessories.Contains((uint)localChar.Visuals.Hair.Id))
            {
                headAccessories.Add((uint)localChar.Visuals.Hair.Id);
            }

            if (localChar.Visuals?.FacialHair != null && localChar.Visuals.FacialHair.Id > 0 && !headAccessories.Contains((uint)localChar.Visuals.FacialHair.Id))
            {
                headAccessories.Add((uint)localChar.Visuals.FacialHair.Id);
            }

            var ornaments = localChar.Visuals?.Ornaments != null
                ? localChar.Visuals.Ornaments.Select(item => (uint)item.Id).Where(id => id > 0).ToList()
                : new List<uint>();

            var current = CharacterEntity.StaticInfo;
            var updated = current;
            var genderChanged = current.Gender != (byte)localChar.Gender;
            updated.Gender = (byte)localChar.Gender;

            if (localChar.Visuals?.Head?.Id is > 0)
            {
                updated.HeadMain = (uint)localChar.Visuals.Head.Id;
            }

            if (localChar.Visuals?.Eyes?.Id is > 0)
            {
                updated.Eyes = (uint)localChar.Visuals.Eyes.Id;
            }

            if (localChar.Visuals?.VoiceSet?.Id is > 0)
            {
                updated.VoiceSet = (uint)localChar.Visuals.VoiceSet.Id;
            }

            updated.HeadAccessories = [.. headAccessories];

            var colors = current.Visuals.Colors != null && current.Visuals.Colors.Length >= 5
                ? (uint[])current.Visuals.Colors.Clone()
                : [4273365544, 4294903873, 1633685600, 1917780001, 1917780001];

            if (localChar.Visuals?.SkinColor != null)
            {
                var skinPalId = (uint)localChar.Visuals.SkinColor.Id;
                var fallback = localChar.Visuals.SkinColor.Value?.Color ?? 4273365544;
                if (fallback == 4294930822)
                {
                    fallback = 4273365544;
                }

                colors[0] = ResolvePaletteColor(skinPalId, fallback);
            }

            if (localChar.Visuals?.LipColor?.Value != null)
            {
                colors[1] = localChar.Visuals.LipColor.Value.Color;
            }

            if (localChar.Visuals?.EyeColor != null)
            {
                var eyePalId = (uint)localChar.Visuals.EyeColor.Id;
                var fallback = localChar.Visuals.EyeColor.Value?.Color ?? 1633685600;
                colors[2] = ResolvePaletteColor(eyePalId, fallback);
            }

            if (localChar.Visuals?.HairColor != null)
            {
                var hairPalId = (uint)localChar.Visuals.HairColor.Id;
                var fallback = localChar.Visuals.HairColor.Value?.Color ?? 1917780001;
                colors[3] = ResolvePaletteColor(hairPalId, fallback);
            }

            if (localChar.Visuals?.FacialHairColor != null)
            {
                var facialPalId = (uint)localChar.Visuals.FacialHairColor.Id;
                var fallback = localChar.Visuals.FacialHairColor.Value?.Color ?? 1917780001;
                colors[4] = ResolvePaletteColor(facialPalId, fallback);
            }

            var vb = current.Visuals;
            vb.Colors = colors;
            vb.OrnamentGroupIds = [.. ornaments];

            if (localChar.Visuals?.Decals != null && localChar.Visuals.Decals.Count > 0)
            {
                vb.Decals = localChar.Visuals.Decals.Select(d => new AeroMessages.GSS.Character.VisualsDecalsBlock
                {
                    DecalId = d.SdbId,
                    Color = d.Color,
                    Transform = [
                        (HalfVector4)new Vector4(1.0f, 0.0f, 0.0f, 0.0f),
                        (HalfVector4)new Vector4(0.0f, 1.0f, 0.0f, 0.0f),
                        (HalfVector4)new Vector4(0.0f, 0.0f, 1.0f, 0.0f)
                    ],
                    Usage = 0
                }).ToArray();
            }

            updated.Visuals = vb;

            bool warpaintChanged = false;
            if (CharacterEntity.CurrentLoadout != null && localChar.Visuals != null)
            {
                warpaintChanged = ApplyWarpaintToLoadout(CharacterEntity.CurrentLoadout, localChar.Visuals);
            }

            bool visualsChanged =
                genderChanged ||
                warpaintChanged ||
                current.HeadMain != updated.HeadMain ||
                current.Eyes != updated.Eyes ||
                current.VoiceSet != updated.VoiceSet ||
                !StructuralComparisons.StructuralEqualityComparer.Equals(current.HeadAccessories, updated.HeadAccessories) ||
                !StructuralComparisons.StructuralEqualityComparer.Equals(current.Visuals.Colors, updated.Visuals.Colors) ||
                !StructuralComparisons.StructuralEqualityComparer.Equals(current.Visuals.OrnamentGroupIds, updated.Visuals.OrnamentGroupIds) ||
                (current.Visuals.Decals?.Length ?? 0) != (updated.Visuals.Decals?.Length ?? 0);

            if (!visualsChanged)
            {
                return;
            }

            CharacterEntity.SetStaticInfo(updated);

            if ((genderChanged || warpaintChanged) && CharacterEntity.CurrentLoadout != null)
            {
                CharacterEntity.ApplyLoadout(CharacterEntity.CurrentLoadout);
            }

            // 1. Send Keyframes to this player
            if (CanReceiveGSS)
            {
                if (CharacterEntity.Character_BaseController != null)
                {
                    NetChannels[ChannelType.ReliableGss].SendControllerKeyframe(CharacterEntity.Character_BaseController, CharacterEntity.EntityId, PlayerId);
                }

                if (CharacterEntity.Character_ObserverView != null)
                {
                    NetChannels[ChannelType.ReliableGss].SendViewKeyframe(CharacterEntity.Character_ObserverView, CharacterEntity.EntityId);
                }
            }

            // 2. Broadcast Keyframes to all scoped observers (other players in view)
            AssignedShard?.EntityMan?.BroadcastVisualKeyframes(CharacterEntity);

            // 3. Flush view changes
            AssignedShard?.EntityMan?.FlushChanges(CharacterEntity);

            Logger.Information("NetworkPlayer: Live-reloaded visuals and broadcasted keyframes for character {Name} ({Guid})", localChar.Name, CharacterId);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "NetworkPlayer: Failed to reload visuals for character {Guid}", CharacterId);
        }
    }

    private static bool ApplyWarpaintToLoadout(CharacterLoadout loadout, CharacterVisualsFileRecord visuals)
    {
        if (loadout == null || visuals == null)
        {
            return false;
        }

        bool changed = false;
        uint warpaintId = visuals.WarpaintId.HasValue && !VisualPaletteResolver.IsDummyPinkWarpaint(visuals.WarpaintId.Value)
            ? (uint)visuals.WarpaintId.Value
            : 0;

        if (warpaintId > 0)
        {
            var newWarpaint = SDBUtils.GetChassisWarpaint(loadout.ChassisID, warpaintId, 0, 0, 0);
            if (newWarpaint != null && (loadout.ChassisWarpaint == null || !loadout.ChassisWarpaint.Colors.SequenceEqual(newWarpaint.Colors)))
            {
                loadout.ChassisWarpaint = newWarpaint;
                changed = true;
            }
        }

        if (visuals.Warpaint != null && visuals.Warpaint.Count == 7)
        {
            var colors = visuals.Warpaint.Select(c => (uint)c).ToArray();
            if (!VisualPaletteResolver.IsDummyPinkWarpaint(colors))
            {
                if (loadout.ChassisWarpaint == null)
                {
                    loadout.ChassisWarpaint = SDBUtils.GetChassisWarpaint(loadout.ChassisID, 0, 0, 0, 0);
                }

                if (loadout.ChassisWarpaint != null)
                {
                    if (loadout.ChassisWarpaint.Colors == null || !loadout.ChassisWarpaint.Colors.SequenceEqual(colors))
                    {
                        loadout.ChassisWarpaint.Colors = colors;
                        changed = true;
                    }
                }
            }
        }

        return changed;
    }

    private static uint ResolvePaletteColor(uint paletteId, uint defaultColor)
    {
        if (defaultColor == 4294930822)
        {
            defaultColor = 4273365544;
        }

        if (paletteId == 0)
        {
            return defaultColor;
        }

        var palette = SDBInterface.GetWarpaintPalette(paletteId);
        if (palette != null)
        {
            return FColor.CombineLightDark(palette.Color1Highlight, palette.Color1Shadow);
        }

        return defaultColor;
    }
}
