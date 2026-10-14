using System;
using GameServer.Entities.Character;
using GameServer.Enums;
using GameServer.StaticDB;

namespace GameServer.Systems.Aptitude;

/// <summary>
/// AUDIT: single place that turns InstantActivation / InflictCooldown / TimeCooldown parameters into server cooldown
/// state. Before this, cooldown regops were ignored (item-stat driven cooldowns such as "1000 ms x register" became
/// 1 s), category and global cooldowns were never stored or checked, and the HUD slot prop was written to the wrong slot.
/// </summary>
public static class AbilityCooldownHelper
{
    public static uint Now(Context context) => context.InitTime > 0 ? context.InitTime : context.Shard.CurrentTime;

    /// <summary>Resolves a cooldown parameter against the register using its regop.</summary>
    public static uint Resolve(Context context, uint baseMs, byte regop)
    {
        if (baseMs == 0 && regop == (byte)Operand.ASSIGN)
        {
            return 0;
        }

        float value = AbilitySystem.RegistryOp(context.Register, baseMs, (Operand)regop);
        if (float.IsNaN(value) || float.IsInfinity(value) || value <= 0f)
        {
            // Register was never loaded (item stat missing on this loadout): fall back to the authored base value
            // rather than granting a zero cooldown.
            return baseMs;
        }

        return (uint)Math.Min(uint.MaxValue / 2, MathF.Round(value));
    }

    public static void Apply(Context context, CharacterEntity character, uint abilityId, uint localMs, uint category, uint categoryMs, uint globalMs)
    {
        uint now = Now(context);
        float mod = character.GetCurrentStatModifierValue(AptitudeStat.CooldownModifier);
        if (float.IsNaN(mod) || mod < 0f)
        {
            mod = 1f;
        }

        if (localMs > 0 && abilityId != 0)
        {
            uint end = now + (uint)MathF.Round(localMs * mod);
            character.AbilityCooldowns[abilityId] = end;
            character.AbilityCooldownStarts[abilityId] = now;
            SetSlotCooldownProp(character, abilityId, end);
        }

        if (categoryMs > 0 && category != 0)
        {
            character.CategoryCooldowns[category] = now + (uint)MathF.Round(categoryMs * mod);
            character.CategoryCooldownStarts[category] = now;
        }

        if (globalMs > 0)
        {
            character.GlobalCooldownStart = now;
            character.GlobalCooldownEnd = now + globalMs;
        }
    }

    public static bool IsOnCooldown(CharacterEntity character, uint abilityId, uint now, bool checkLocal, bool checkGlobal, uint category, bool checkCategory)
    {
        if (checkLocal && abilityId != 0 && character.AbilityCooldowns.TryGetValue(abilityId, out uint end) && end > now)
        {
            return true;
        }

        if (checkCategory && category != 0 && character.CategoryCooldowns.TryGetValue(category, out uint catEnd) && catEnd > now)
        {
            return true;
        }

        if (checkGlobal && character.GlobalCooldownEnd > now)
        {
            return true;
        }

        return false;
    }

    /// <summary>Writes the HUD cooldown prop of the ability slot that holds <paramref name="abilityId"/>.</summary>
    public static void SetSlotCooldownProp(CharacterEntity character, uint abilityId, uint endTime)
    {
        if (character.Character_CombatView == null || character.CurrentLoadout == null)
        {
            return;
        }

        for (byte slot = 0; slot < 4; slot++)
        {
            var moduleId = character.CurrentLoadout.GetAbilityModuleIdBySlotIndex(slot);
            if (moduleId == 0)
            {
                continue;
            }

            var mod = SDBInterface.GetAbilityModule(moduleId);
            if (mod == null || mod.AbilityChainId != abilityId)
            {
                continue;
            }

            switch (slot)
            {
                case 0: character.Character_CombatView.AbilityCooldownEndMs_0Prop = endTime; break;
                case 1: character.Character_CombatView.AbilityCooldownEndMs_1Prop = endTime; break;
                case 2: character.Character_CombatView.AbilityCooldownEndMs_2Prop = endTime; break;
                case 3: character.Character_CombatView.AbilityCooldownEndMs_3Prop = endTime; break;
            }

            return;
        }
    }
}
