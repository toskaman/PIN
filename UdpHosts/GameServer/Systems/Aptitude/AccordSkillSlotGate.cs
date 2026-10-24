using GameServer.Data;
using GameServer.Entities.Character;

namespace GameServer.Systems.Aptitude;

/// <summary>
/// Minimum Accord ability slot levels from the installed prod-1962
/// dbitems::LoadoutSlot rows 7, 8, 9 and 6. This does not grant the separate
/// garage unlock certificates or spend frame XP. The level is the checked chassis's own
/// level (per-frame progression, release gate 2026-09-28).
/// </summary>
public static class AccordSkillSlotGate
{
    public static bool CanActivate(CharacterEntity character, byte abilitySlot)
    {
        var chassisId = character.CurrentLoadout?.ChassisID ?? character.CurrentBattleframeSDBId;
        return IsEligible(chassisId, abilitySlot, character.GetFrameLevel(chassisId));
    }

    public static bool CanEquip(CharacterEntity character, uint chassisId, LoadoutSlotType slot)
    {
        var abilitySlot = slot switch
        {
            LoadoutSlotType.Ability1 => 0,
            LoadoutSlotType.Ability2 => 1,
            LoadoutSlotType.Ability3 => 2,
            LoadoutSlotType.AbilityHKM => 3,
            _ => -1
        };
        return abilitySlot < 0 || IsEligible(chassisId, (byte)abilitySlot, character.GetFrameLevel(chassisId));
    }

    private static bool IsEligible(uint chassisId, byte abilitySlot, uint level)
    {
        if (chassisId is not (75772 or 76164 or 75774 or 75775 or 75773))
            return true;

        var minimumLevel = abilitySlot switch
        {
            0 => 3u,
            1 => 6u,
            2 => 9u,
            3 => 10u,
            _ => 0u
        };
        return level >= minimumLevel;
    }
}
