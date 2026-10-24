using System.Linq;
using System.Numerics;
using GameServer.Entities.Character;
using GameServer.Systems.Encounters;
using GameServer.Systems.Encounters.Encounters;
using GameServer.Systems.EntityManager;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Encounters;

/// <summary>Release gate 2026-09-28: encounter HUD reaches late-joining participants and receives updates.</summary>
public sealed class EncounterHudSyncTests
{
    private static TestPlayer Player(FakeShard shard, ulong id)
    {
        var p = new TestPlayer(shard) { PlayerId = id, CharacterId = id, SocketId = (uint)id };
        var c = new CharacterEntity(shard, id) { Position = new Vector3(0, 0, 0) };
        c.SetControllingPlayer(p);
        p.CharacterEntity = c;
        return p;
    }

    [Fact]
    public void LateJoiners_GetFullScopeIn_AndExistingOnesOnlyUpdates()
    {
        var shard = new FakeShard();
        shard.Settings.LoadZoneEntities = true;
        shard.EntityMan = new EntityManager(shard);
        shard.EncounterMan = new EncounterManager(shard);
        shard.EncounterMan.SpawnInstanceBossIfNeeded(1069);
        var boss = Assert.Single(shard.Encounters.Values.OfType<TitanBossEncounter>());
        Assert.Empty(boss.Participants);

        var a = Player(shard, 0x7100);
        boss.Participants.Add(a);
        int before = a.SequencedMessages.Count;
        shard.EncounterMan.SyncEncounterHud(boss);
        Assert.True(a.SequencedMessages.Count > before, "late joiner received no HUD scope-in");

        int afterScope = a.SequencedMessages.Count;
        shard.EncounterMan.SyncEncounterHud(boss);
        Assert.Equal(afterScope, a.SequencedMessages.Count); // nothing new, nothing sent

        EncounterManager.MarkAllHudFieldsChanged(boss.View);
        shard.EncounterMan.SyncEncounterHud(boss);
        Assert.Equal(afterScope + 1, a.SequencedMessages.Count); // one EncounterUIUpdate

        var b = Player(shard, 0x7200);
        boss.Participants.Add(b);
        int aBefore = a.SequencedMessages.Count;
        shard.EncounterMan.SyncEncounterHud(boss);
        Assert.True(b.SequencedMessages.Count > 0);
        Assert.Equal(aBefore, a.SequencedMessages.Count); // full-state packet only to the newcomer
    }
}
