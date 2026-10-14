using System;
using System.Collections.Generic;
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

public class GliderChallenge : BaseEncounter, IProximityHandler, ICanTimeout
{
    private const uint _crystite = 10;
    private const uint _mustangDoubloon = 77324;
    private const uint _gliderChallenge = 183671;
    private const uint _finalTime = 152919;
    private const uint _pfxFinishLine = 212597;
    private const ushort _mapMarkerRace = 26;

    private readonly ulong _startTime;
    private readonly uint _leaderboardId;
    private readonly GliderChallengeDef _data;
    private readonly AreaVisualDataEntity _finishLine;

    public GliderChallenge(IShard shard, ulong entityId, INetworkPlayer soloParticipant, GliderChallengeDef data)
        : base(shard, entityId, soloParticipant)
    {
        _startTime = Shard.CurrentTimeLong;
        _data = data;
        _leaderboardId = data.LeaderboardId;

        Shard.EncounterMan?.SetRemainingLifetime(this, data.TimeLimitMs);

        View = new RaceView()
        {
            race_typeProp = 1,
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

        if (Shard.EntityMan != null && data.Finish != null)
        {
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
                Scale = 1.2f,
                HaveUnk4 = 0,
                HaveUnk12 = 0,
            });

            _finishLine.Encounter = new EncounterComponent()
            {
                EncounterId = entityId,
                Instance = this,
                Events = EncounterComponent.Event.Proximity,
                ProximityDistance = 8,
            };
            Shard.EncounterMan?.AddCheckingOfProximity(_finishLine, this);
        }

        SoloParticipant?.CharacterEntity?.AddMapMarker(
            EntityId,
            new PersonalMapMarkerData()
            {
                EncounterId = AeroEntityId,
                EncounterMarkerId = new EntityId()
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

    public GliderChallengeDef Def => _data;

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

        var time = Shard.CurrentTimeLong - _startTime;
        uint exp;
        ushort doubloons = 0;

        if (time <= _data.GoldTimeMs)
        {
            exp = 3000;
            doubloons = 2;
            PlayDialog(11014);
        }
        else if (time <= _data.SilverTimeMs)
        {
            exp = 2000;
            doubloons = 1;
            PlayDialog(11586);
        }
        else
        {
            exp = 1500;
            doubloons = 0;
        }

        SoloParticipant?.CharacterEntity?.AddExperience(exp, rewardType: (byte)XpRewardType.FromEncounter);

        var crystite = (uint)Rng.Next(50, 100);
        RewardWithResource(_crystite, crystite);
        if (doubloons > 0)
        {
            RewardWithResource(_mustangDoubloon, doubloons);
        }

        if (_data.MissionId > 0 && SoloParticipant != null && Shard.Missions != null)
        {
            Shard.Missions.CompleteMission(SoloParticipant, _data.MissionId);
        }

        var rewards1 = new List<RewardInfoData>
        {
            new RewardInfoData()
            {
                Unk = 0,
                Boosted = 0,
                SdbId = _crystite,
                Quantity = (ushort)crystite,
                Quality = 0,
                Module1 = 0,
                Module2 = 0,
            }
        };

        if (doubloons > 0)
        {
            rewards1.Add(new RewardInfoData()
            {
                Boosted = 0,
                SdbId = _mustangDoubloon,
                Quantity = doubloons,
                Quality = 0,
                Unk = 0,
                Module1 = 0,
                Module2 = 0
            });
        }

        var msg = new DisplayRewards()
        {
            ResourceTargetId = new EntityId() { Backing = 0 },
            Experience = exp,
            Reputations = [],
            Rewards1 = rewards1.ToArray(),
            Rewards2 = [],
            Stats =
            [
                new StatInfo()
                {
                    NameId = _finalTime,
                    Type = StatInfo.StatType.Time,
                    Value = time / 1000f,
                    Unk3 = string.Empty,
                }
            ],
            Unk1 = 0,
            IndexId = 1,
            DisplayQuality = 0,
            ScreenType = 0,
            ResourceTargetType = 0,
            TitleTextId = _gliderChallenge,
        };

        if (SoloParticipant?.NetChannels != null &&
            SoloParticipant.CharacterEntity != null &&
            SoloParticipant.NetChannels.TryGetValue(ChannelType.ReliableGss, out var channel))
        {
            channel.SendMessage(msg, SoloParticipant.CharacterEntity.EntityId);
        }

        if (_leaderboardId > 0 && SoloParticipant != null)
        {
            _ = GRPCService.SendCommandAsync(new Command()
            {
                SaveLgvRaceFinish = new SaveLgvRaceFinish()
                {
                    CharacterGuid = SoloParticipant.CharacterId + 0xFE,
                    LeaderboardId = _leaderboardId,
                    TimeMs = time,
                }
            });
        }

        base.OnSuccess();
    }

    public override void OnFailure()
    {
        RemoveEntities();

        base.OnFailure();
    }

    private void RemoveEntities()
    {
        if (_finishLine != null)
        {
            Shard.EntityMan?.Remove(_finishLine);
        }

        Shard.Encounters?.Remove(EntityId);
        SoloParticipant?.CharacterEntity?.RemoveEncounterMapMarkers(EntityId);
    }
}
