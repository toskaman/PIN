using System;
using System.Collections.Generic;
using System.Linq;

namespace GameServer.Data;

/// <summary>
/// PIN RELEASE GATE (2026-09-28): battleframe progression is per chassis. The installed prod-1962
/// Lua reads XP per battleframe SDB id (<c>Player.GetAllProgressionXp</c>, <c>SNV_LoadoutSlotter.lua</c>
/// per-frame XP) and <c>ProgressionXPRefresh</c>/<c>LevelUpEvent</c> carry a chassis id. The server
/// previously kept one character-wide level, so a high-level character could switch to an unplayed
/// frame and pass that frame's Accord slot level gates. This book stores level/XP per chassis; the
/// active frame's values are mirrored into <c>CharacterEntity.CurrentLevel/ProgressionXp</c>.
/// </summary>
public sealed class FrameProgressionBook
{
    public const uint MaxLevel = 45;

    private readonly Dictionary<uint, (uint Level, uint Xp)> _frames = new();

    /// <summary>
    /// Level given to a chassis without a record. 1 for characters created with per-frame progression;
    /// legacy saves (single global level) keep their former level for every frame so migration never
    /// takes progress away.
    /// </summary>
    public uint DefaultLevel { get; set; } = 1;

    public IReadOnlyDictionary<uint, (uint Level, uint Xp)> Frames => _frames;

    public uint HighestLevel => _frames.Count == 0 ? Math.Max(1, DefaultLevel) : Math.Max(_frames.Values.Max(f => f.Level), 1);

    public void Record(uint chassisId, uint level, uint xp)
    {
        if (chassisId == 0)
        {
            return;
        }

        _frames[chassisId] = (Math.Clamp(level, 1, MaxLevel), xp);
    }

    public (uint Level, uint Xp) Get(uint chassisId)
        => _frames.TryGetValue(chassisId, out var p) ? p : (Math.Clamp(DefaultLevel, 1, MaxLevel), 0u);

    public void Clear() => _frames.Clear();

    /// <summary>Loads persisted state; a legacy save without per-frame rows seeds from its global level.</summary>
    public void LoadFromFile(IDictionary<string, FrameProgressionFileRecord>? rows, int legacyFrameLevel, uint activeChassis, int globalLevel, uint globalXp)
    {
        _frames.Clear();
        if (rows != null && rows.Count > 0)
        {
            DefaultLevel = legacyFrameLevel > 0 ? (uint)legacyFrameLevel : 1;
            foreach (var (key, row) in rows)
            {
                if (uint.TryParse(key, out var chassis))
                {
                    Record(chassis, (uint)Math.Max(1, row.Level), row.Experience);
                }
            }

            return;
        }

        uint legacyLevel = (uint)Math.Max(1, globalLevel);
        DefaultLevel = legacyLevel;
        Record(activeChassis, legacyLevel, globalXp);
    }
}

public class FrameProgressionFileRecord
{
    public int Level { get; set; } = 1;
    public uint Experience { get; set; }
}
