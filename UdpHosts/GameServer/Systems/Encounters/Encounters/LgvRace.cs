using System.Threading;
using AeroMessages.Common;
using AeroMessages.GSS.AreaVisualData;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Controller;
using AeroMessages.GSS.Character.Event;
using AeroMessages.GSS.Generic.Event.EncounterView;
using GameServer.Entities;
using GameServer.Entities.AreaVisualData;
using GameServer.Enums;
using GameServer.GRPC;
using GameServer.StaticDB.Records.customdata.Encounters;
using GrpcGameServerAPIClient;
using Command = GrpcGameServerAPIClient.Command;
using SinCardTimer = AeroMessages.GSS.Timer;

namespace GameServer.Systems.Encounters.Encounters;

public class LgvRace : BaseEncounter, IExitAttachmentHandler, IProximityHandler, ICanTimeout
{
    private const ushort _terromotoCobra = 48;
    private const uint _crystite = 10;
    private const uint _mustangDoubloon = 77324;
    private const uint _lgvRace = 183671;
    private const uint _finalTime = 152919;
    private const uint _pfxFinishLine = 212597;
    private const ushort _mapMarkerRace = 26;

    private readonly ulong _startTime;
    private readonly uint _leaderboardId;
    private readonly uint _bonusTimeMs;
    private readonly AreaVisualDataEntity _finishLine;
    private readonly Entities.Vehicle.VehicleEntity _vehicle;

    public LgvRace(IShard shard, ulong entityId, INetworkPlayer soloParticipant, LgvRaceDef data)
        : base(shard, entityId, soloParticipant)
    {
        _startTime = Shard.CurrentTimeLong;
        Shard.EncounterMan.SetRemainingLifetime(this, data.TimeLimitMs);

        _leaderboardId = data.LeaderboardId;

        var vehicle = Shard.EntityMan.SpawnVehicle(
            _terromotoCobra,
            data.Start.Position,
            data.Start.Orientation,
            SoloParticipant.CharacterEntity,
            true);
        vehicle.Encounter = new EncounterComponent()
            {
                EncounterId = entityId, Instance = this, Events = EncounterComponent.Event.ExitAttachment
            };
        _vehicle = vehicle;
        vehicle.AddOccupant(SoloParticipant.CharacterEntity);

        View = new RaceView()
        {
            race_typeProp = 0,
            track_nameProp = data.Label,
            challenge_nameProp = data.Label,
            waypoint_counterProp = 0,
            waypoint_goalProp = 1,
            lap_counterProp = 0,
            lap_goalProp = 1,
            objective_timerProp = new SinCardTimer()
            {
                Micro = (_startTime + data.TimeLimitMs) * 1000,
                State = SinCardTimer.TimerState.CountingDown,
            },
            race_startedProp = 1,
        };

        PlayDialog(data.StartDialog);

        _bonusTimeMs = data.BonusTimeLimitMs;
        var bonusTimeDialog = (data.TimeLimitMs - data.BonusTimeLimitMs) switch
            {
                30_000 => 11155u,
                45_000 => 11060u,
                60_000 => 11133u,
                _  => 0u,
            };

        var timer = new Timer(state =>
            {
                if (shard.Encounters.ContainsKey(EntityId))
                {
                    PlayDialog(bonusTimeDialog);
                }

                ((Timer)state)?.Dispose();
            });
        timer.Change(30_000, Timeout.Infinite);

        _finishLine = Shard.EntityMan.SpawnAreaVisualData(data.Finish.Position, new ScopingComponent() { Range = 150 });
        _finishLine.SetPosition(data.Finish.Position);
        _finishLine.AddParticleEffect(new ParticleEffect()
        {
            PfxEntityId = AeroEntityId,
            PfxAssetId = _pfxFinishLine,
            Position = data.Finish.Position,
            Rotation = data.Finish.Orientation,
            Unk9 = 1,
            Unk10 = 1,
            Scale = 0.7f,
            HaveUnk4 = 0,
            HaveUnk12 = 0,
        });

        _finishLine.Encounter = new EncounterComponent()
            {
                EncounterId = entityId,
                Instance = this,
                Events = EncounterComponent.Event.Proximity,
                ProximityDistance = 15,
            };
        Shard.EncounterMan.AddCheckingOfProximity(_finishLine, this);

        SoloParticipant.CharacterEntity.AddMapMarker(
            EntityId,
            new PersonalMapMarkerData()
            {
                EncounterId = AeroEntityId,
                EncounterMarkerId =
                    new EntityId()
                    {
                        Backing = AeroEntityId.Backing,
                        ControllerId = Controller.Generic,
                    },
                TitleId = data.Label,
                HasDuration = 0,
                Position = data.Finish.Position,
                MarkerType = _mapMarkerRace,
            });
    }

    public override RaceView View { get; }

    public void OnExitAttachment(BaseEntity targetEntity, INetworkPlayer player)
    {
        OnFailure();
    }

    public void OnProximity(BaseEntity sourceEntity, INetworkPlayer player)
    {
        if (player != SoloParticipant)
        {
            return;
        }

        OnSuccess();
    }

    public void OnTimeOut()
    {
        var dialogs = new uint[] { 11015, 11587, 19278 };
        PlayDialog(dialogs[Rng.Next(dialogs.Length)]);

        OnFailure();
    }

    public override void OnSuccess()
    {
        RemoveEntities();

        uint exp;

        var time = Shard.CurrentTimeLong - _startTime;

        if (time < _bonusTimeMs)
        {
            exp = 5000;
            PlayDialog(11014);
            RewardWithResource(_mustangDoubloon, 1);
        }
        else
        {
            exp = 3500;
            PlayDialog(11586);
        }

        var crystite = (uint)Rng.Next(70, 90);

        RewardWithResource(_crystite, crystite);

        var msg = new DisplayRewards()
                {
                    ResourceTargetId = new EntityId() { Backing = 0 },
                    Experience = exp,
                    Reputations = [],
                    Rewards1 =
                               [
                                   new RewardInfoData()
                                   {
                                       Unk = 0,
                                       Boosted = 0,
                                       SdbId = _crystite,
                                       Quantity = (ushort)crystite,
                                       Quality = 0,
                                       Module1 = 0,
                                       Module2 = 0,
                                   },
                                   new RewardInfoData()
                                   {
                                       Boosted = 0,
                                       SdbId = _mustangDoubloon,
                                       Quantity = 1,
                                       Quality = 0,
                                       Unk = 0,
                                       Module1 = 0,
                                       Module2 = 0
                                   }
                               ],
                    Rewards2 = [],
                    Stats =
                            [
                                new StatInfo()
                                {
                                    NameId = _finalTime, Type = StatInfo.StatType.Time, Value = time / 1000f, Unk3 = string.Empty,
                                }
                            ],
                    Unk1 = 0,
                    IndexId = 1,
                    DisplayQuality = 0,
                    ScreenType = 0,
                    ResourceTargetType = 0,
                    TitleTextId = _lgvRace,
                };

        SoloParticipant?.CharacterEntity?.AddExperience(exp, rewardType: (byte)XpRewardType.FromEncounter);
        SoloParticipant?.CharacterEntity?.UnlockAchievement(183671);
        SoloParticipant.NetChannels[ChannelType.ReliableGss].SendMessage(msg, SoloParticipant.CharacterEntity.EntityId);

        _ = GRPCService.SendCommandAsync(new Command()
            {
                SaveLgvRaceFinish = new SaveLgvRaceFinish()
                    {
                        CharacterGuid = SoloParticipant.CharacterId + 0xFE,
                        LeaderboardId = _leaderboardId,
                        TimeMs = time,
                    }
            });

        base.OnSuccess();
    }

    public override void OnFailure()
    {
        RemoveEntities();

        base.OnFailure();
    }

    private void RemoveEntities()
    {
        if (_vehicle != null)
        {
            Shard.EntityMan.Remove(_vehicle);
        }
        Shard.EntityMan.Remove(_finishLine);
        SoloParticipant?.CharacterEntity?.RemoveEncounterMapMarkers(EntityId);
    }
}