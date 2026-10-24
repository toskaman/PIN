namespace GameServer.Enums;

/// <summary>
///     Firefall client XP reward types mapped from FirefallClient.exe lookup table at VA 0x1B4484C (offset 0x1743B08).
///     Used by RewardInfo (0x70) to show floating XP text with the appropriate subtitle label in Rewards.lua / Chat.lua.
/// </summary>
public enum XpRewardType : byte
{
    None = 0,               // XP_REWARD_NONE
    Kill = 1,               // XP_REWARD_KILL
    Assist = 2,             // XP_REWARD_ASSIST
    AssistCritical = 3,     // XP_REWARD_ASSIST_CRITICAL
    Execute = 4,            // XP_REWARD_EXECUTE
    Revive = 5,             // XP_REWARD_REVIVE
    Heal = 6,               // XP_REWARD_HEAL
    Headshot = 7,           // XP_REWARD_HEADSHOT
    KillStreak = 8,         // XP_REWARD_KILL_STREAK
    EndKillStreak = 9,      // XP_REWARD_END_KILL_STREAK
    MultipleKill = 10,      // XP_REWARD_MULTIPLE_KILL
    FromEncounter = 11,     // XP_REWARD_FROM_ENCOUNTER
    FromMission = 12,       // XP_REWARD_FROM_MISSION
    CmdAddXp = 13,          // XP_REWARD_CMD_ADD_XP
    CmdResetXp = 14,        // XP_REWARD_CMD_RESET_XP
    FrameLevelUp = 15,      // XP_REWARD_FRAME_LEVEL_UP
    MatchFirstKill = 16,    // XP_REWARD_MATCH_FIRST_KILL
    MatchLastKill = 17,     // XP_REWARD_MATCH_LAST_KILL
}
