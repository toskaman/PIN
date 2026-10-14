using System;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Entities.Vehicle;
using GameServer.Enums;

namespace GameServer.Systems.Aptitude;

/// <summary>
/// AUDIT: reads the current value of an aptitude stat from an entity, for StatRequirement / LoadRegisterFromStat.
/// Vital stats (health, shields, energy and their maxima) are absolute values; every other stat is its current
/// modifier expressed in percent (100 = unmodified), which is how the SDB authors compare them.
/// </summary>
public static class AptitudeStatReader
{
    public static float Get(IAptitudeTarget target, AptitudeStat stat)
    {
        switch (target)
        {
            case CharacterEntity c:
                return stat switch
                {
                    AptitudeStat.Health => c.CurrentHealth,
                    AptitudeStat.MaxHealth => c.MaxHealth.Value,
                    AptitudeStat.Shields => c.CurrentShields,
                    AptitudeStat.MaxShields => c.MaxShields.Value,
                    AptitudeStat.Energy => c.CurrentEnergy,
                    AptitudeStat.MaxEnergy => c.EnergyParams.Max,
                    _ => c.GetStatMultiplier(stat) * 100f,
                };
            case DeployableEntity d:
                return stat switch
                {
                    AptitudeStat.Health => d.CurrentHealth,
                    AptitudeStat.MaxHealth => d.MaxHealth,
                    _ => stat is AptitudeStat.Shields or AptitudeStat.MaxShields or AptitudeStat.Energy or AptitudeStat.MaxEnergy ? 0f : 100f,
                };
            case VehicleEntity v:
                return stat switch
                {
                    AptitudeStat.Health => v.CurrentHealth,
                    AptitudeStat.MaxHealth => v.MaxHealth,
                    _ => stat is AptitudeStat.Shields or AptitudeStat.MaxShields or AptitudeStat.Energy or AptitudeStat.MaxEnergy ? 0f : 100f,
                };
            default:
                return 0f;
        }
    }
}
