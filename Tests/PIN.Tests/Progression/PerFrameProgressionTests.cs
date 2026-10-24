using System.Collections.Generic;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.Systems.Aptitude;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Progression;

/// <summary>
/// Release gate 2026-09-28: level/XP belong to each battleframe, so switching to an unplayed Accord
/// frame cannot inherit another frame's slot unlock levels.
/// </summary>
public sealed class PerFrameProgressionTests
{
    private const uint Assault = 76164;
    private const uint Biotech = 75772;

    [Fact]
    public void SwitchingFrame_RestoresThatFramesOwnLevel()
    {
        using var shard = new FakeShard();
        var character = new CharacterEntity(shard, 0x9101);
        character.FrameProgression.LoadFromFile(new Dictionary<string, FrameProgressionFileRecord>(), 0, Assault, 1, 0);
        character.BindFrameProgression(Assault);
        character.SetLevel(20);
        character.SetProgressionXp(1234);

        Assert.True(character.SwitchFrameProgression(Biotech));
        Assert.Equal(1u, character.CurrentLevel);
        Assert.Equal(0u, character.ProgressionXp);

        character.SetLevel(4);
        Assert.True(character.SwitchFrameProgression(Assault));
        Assert.Equal(20u, character.CurrentLevel);
        Assert.Equal(1234u, character.ProgressionXp);
        Assert.Equal(4u, character.GetFrameLevel(Biotech));
        Assert.False(character.SwitchFrameProgression(Assault));
    }

    [Fact]
    public void HighLevelFrame_DoesNotUnlockAccordSlotsOfUnplayedFrame()
    {
        using var shard = new FakeShard();
        var character = new CharacterEntity(shard, 0x9102);
        character.FrameProgression.LoadFromFile(null, 0, Assault, 1, 0);
        character.BindFrameProgression(Assault);
        character.SetLevel(30);
        character.CurrentLoadout = new CharacterLoadout { ChassisID = Assault };
        Assert.True(AccordSkillSlotGate.CanActivate(character, 3));

        // Garage edit of another frame is checked against that frame's own level.
        Assert.False(AccordSkillSlotGate.CanEquip(character, Biotech, LoadoutSlotType.Ability2));

        character.SwitchFrameProgression(Biotech);
        character.CurrentLoadout = new CharacterLoadout { ChassisID = Biotech };
        Assert.False(AccordSkillSlotGate.CanActivate(character, 0));
        Assert.True(AccordSkillSlotGate.CanEquip(character, Assault, LoadoutSlotType.AbilityHKM));
    }

    [Fact]
    public void LegacyGlobalSave_MigratesWithoutLosingLevels()
    {
        var book = new FrameProgressionBook();
        book.LoadFromFile(new Dictionary<string, FrameProgressionFileRecord>(), 0, Assault, globalLevel: 25, globalXp: 77);
        Assert.Equal((25u, 77u), book.Get(Assault));
        Assert.Equal(25u, book.Get(Biotech).Level); // legacy: other frames keep the former global level
        Assert.Equal(0u, book.Get(Biotech).Xp);
    }

    [Fact]
    public void PerFrameSave_RoundTripsAndNewFramesStartAtOne()
    {
        var rows = new Dictionary<string, FrameProgressionFileRecord>
        {
            ["76164"] = new() { Level = 12, Experience = 500 },
            ["75772"] = new() { Level = 3, Experience = 10 },
        };
        var book = new FrameProgressionBook();
        book.LoadFromFile(rows, legacyFrameLevel: 0, Assault, globalLevel: 12, globalXp: 500);
        Assert.Equal((12u, 500u), book.Get(Assault));
        Assert.Equal((3u, 10u), book.Get(Biotech));
        Assert.Equal((1u, 0u), book.Get(75774));
        Assert.Equal(12u, book.HighestLevel);

        var migrated = new FrameProgressionBook();
        migrated.LoadFromFile(rows, legacyFrameLevel: 25, Assault, 12, 500);
        Assert.Equal(25u, migrated.Get(75774).Level);
    }
}
