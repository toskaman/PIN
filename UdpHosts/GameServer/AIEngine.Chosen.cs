using System;
using System.Numerics;
using GameServer.Entities.Character;

namespace GameServer;

/// <summary>
///     Chosen and humanoid archetype combat behaviors.
///     Provides tactical repositioning for Snipers (backpedaling when rushed)
///     and close-quarters suppression/shockwaves for Juggernauts.
/// </summary>
public partial class AIEngine
{
    private const float SniperRetreatMinRange = 10f;
    private const ulong ShockwaveCooldownMs = 8000;
    private const float ShockwaveRadius = 5f;
    private const int ShockwaveDamage = 250;

    /// <summary>Returns true for Chosen combatants or humanoid sniper/heavy archetypes.</summary>
    private static bool IsChosenLike(AiProfile profile)
    {
        return profile.FactionId == 2 || profile.IsSniper || profile.IsHeavy;
    }

    /// <summary>
    ///     Executes tactical archetypal behaviors for Chosen combatants.
    ///     Returns true if tactical behavior took control of movement/action.
    /// </summary>
    private bool TryChosenTactics(CharacterEntity npc, BrainState brain, CharacterEntity playerTarget, Vector3 toTarget, float horizontalDistance, float deltaSeconds, ulong currentTime)
    {
        if (playerTarget == null)
        {
            return false;
        }

        // 1. Chosen Sniper tactical retreat / backpedal when a player closes within melee/rush distance
        if (brain.Profile.IsSniper && horizontalDistance < SniperRetreatMinRange)
        {
            var retreatDir = -SafeNormalize(new Vector3(toTarget.X, toTarget.Y, 0f));
            if (retreatDir != Vector3.Zero)
            {
                var step = Math.Min(brain.Profile.FastSpeed * deltaSeconds, SniperRetreatMinRange - horizontalDistance);
                var nextPos = npc.Position + (retreatDir * step);
                nextPos.Z = _shard.Physics?.GetGroundHeight(nextPos) ?? npc.Position.Z;

                var aimDirection = SafeNormalize(new Vector3(toTarget.X, toTarget.Y, toTarget.Z));
                SetMovement(npc, aimDirection, RunningMovementState, nextPos);
                BroadcastPoseIfDue(npc, brain, currentTime);
                return true;
            }
        }

        // 2. Chosen Juggernaut / Heavy close-range shockwave slam
        if (brain.Profile.IsHeavy && horizontalDistance <= ShockwaveRadius)
        {
            if (currentTime >= brain.NextTacticalActionAt)
            {
                brain.NextTacticalActionAt = currentTime + ShockwaveCooldownMs;
                _shard.Damage?.ApplyDamage(playerTarget, ShockwaveDamage, npc);

                // Replicate visual aim / melee feedback
                var aimDirection = SafeNormalize(new Vector3(toTarget.X, toTarget.Y, toTarget.Z));
                npc.SetAimDirection(aimDirection);
                AnnounceBurst(npc, aimDirection);
                return false; // allow standard movement to continue following shockwave
            }
        }

        return false;
    }
}
