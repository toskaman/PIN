using AeroMessages.Common;
using AeroMessages.GSS;
using AeroMessages.GSS.Character.Event;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using Serilog;

namespace GameServer.Systems.Combat;

public class HitFeedback
{
    private readonly IShard _shard;
    private readonly ILogger _logger;
    private readonly EntityManager.EntityManager _entityMan;

    public HitFeedback(IShard shard)
    {
        _shard = shard;
        _entityMan = shard.EntityMan;
        _logger = shard.Logger.ForContext<HitFeedback>();
    }

    public void TookDebugHit(IEntity target, IEntity source, int damage, bool headshot, bool crit)
    {
        // Build feedback
        DamageResponseFlags damageFlags = 0;

        if (headshot || crit)
        {
            damageFlags |= DamageResponseFlags.Critical;
        }

        ushort shortTime = _shard.CurrentShortTime;
        byte unk2 = 0;
        DamageHitStruct damageData = new()
        {
            Target = target.AeroEntityId,
            HaveDealer = (byte)(source != null ? 1 : 0),
            Dealer = source != null ? source.AeroEntityId : new EntityId(),
            DamageValue = damage,
        };

        // Player Dealt Hit Feedback
        if (source is CharacterEntity sourceCharacter && sourceCharacter.IsPlayerControlled)
        {
            var player = sourceCharacter.Player;
            player.NetChannels[ChannelType.ReliableGss].SendMessage(new DealtHit
            {
                HaveDamage = 1,
                DamageData = damageData,
                DamageFlags = damageFlags,
            },
                sourceCharacter.EntityId);
        }

        // Target Took Hit Feedback
        // AUDIT FIX (retail 2016-11-15 capture, protocol of client 1962): TookHit is a CombatController message, so only
        // the victim's own client receives it (466 TookHit, all on the recording player; none for the NPCs it hit), and
        // DamageData.Target carries the damage SOURCE (193 NPC attackers + 12 self-inflicted) with HaveDealer=0.
        // PIN used to broadcast it for every target to all scoped clients with Target=victim.
        if (target is CharacterEntity { IsPlayerControlled: true } victim && victim.Player?.NetChannels != null)
        {
            victim.Player.NetChannels[ChannelType.ReliableGss].SendMessage(
                new TookHit
                {
                    HaveDamage = 1,
                    DamageData = new DamageHitStruct
                    {
                        Target = source != null ? source.AeroEntityId : target.AeroEntityId,
                        HaveDealer = 0,
                        Dealer = new EntityId(),
                        DamageValue = damage,
                    },
                    DamageFlags = damageFlags,
                    ShortTime = shortTime,
                    Unk2 = unk2,
                },
                victim.EntityId);
        }
    }

    public void TookWeaponHit()
    {
    }

    public void TookAbilityHit()
    {
    }

    public void TookCollisionHit()
    {
    }
}