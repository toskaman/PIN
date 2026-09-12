using System.Collections.Generic;
using GameServer.StaticDB.Records.dbcharacter;
using GameServer.Systems.Combat;
using Xunit;

namespace PIN.Tests.Combat;

public class FactionHostilityTests
{
    [Fact]
    public void Player_Accord_Versus_Chosen_IsHostile_AndNotFriendly()
    {
        var (factions, relations) = CreateStandardFactions();
        var hostility = new FactionHostility(factions, relations);

        // Accord (1) vs Chosen (2)
        Assert.True(hostility.IsHostileFaction(1, 2));
        Assert.False(hostility.IsFriendlyFaction(1, 2));
        Assert.Equal(HostilityStance.Hostile, hostility.GetFactionStance(1, 2));

        // Chosen (2) vs Accord (1) - Bidirectional
        Assert.True(hostility.IsHostileFaction(2, 1));
        Assert.False(hostility.IsFriendlyFaction(2, 1));
        Assert.Equal(HostilityStance.Hostile, hostility.GetFactionStance(2, 1));
    }

    [Fact]
    public void Player_Accord_Versus_Accord_IsFriendly_AndNotHostile()
    {
        var (factions, relations) = CreateStandardFactions();
        var hostility = new FactionHostility(factions, relations);

        // Same faction is friendly and not hostile
        Assert.False(hostility.IsHostileFaction(1, 1));
        Assert.True(hostility.IsFriendlyFaction(1, 1));
        Assert.Equal(HostilityStance.Friendly, hostility.GetFactionStance(1, 1));
    }

    [Fact]
    public void Player_Accord_Versus_FriendlyCitizen_IsFriendly_AndNotHostile()
    {
        var (factions, relations) = CreateStandardFactions();
        var hostility = new FactionHostility(factions, relations);

        // Accord (1) vs Citizen (3)
        Assert.False(hostility.IsHostileFaction(1, 3));
        Assert.True(hostility.IsFriendlyFaction(1, 3));
        Assert.Equal(HostilityStance.Friendly, hostility.GetFactionStance(1, 3));
    }

    [Fact]
    public void Player_Accord_Versus_HostileMob_DefaultStanceNegative_IsHostile()
    {
        var (factions, relations) = CreateStandardFactions();
        var hostility = new FactionHostility(factions, relations);

        // Aranha (7) has DefaultStance = -1 and no explicit relation with Accord (1)
        Assert.True(hostility.IsHostileFaction(1, 7));
        Assert.False(hostility.IsFriendlyFaction(1, 7));
        Assert.Equal(HostilityStance.Hostile, hostility.GetFactionStance(1, 7));

        // Melded Aranha (6) has DefaultStance = -1
        Assert.True(hostility.IsHostileFaction(1, 6));
        Assert.False(hostility.IsFriendlyFaction(1, 6));

        // Tanken (17) has DefaultStance = -1
        Assert.True(hostility.IsHostileFaction(1, 17));
        Assert.False(hostility.IsFriendlyFaction(1, 17));
    }

    [Fact]
    public void WildcardRelation_AppliesToAllFactions_AndSpecificOverridesWildcard()
    {
        var factions = new List<Faction>
        {
            new Faction { Id = 1, DefaultStance = 0 },
            new Faction { Id = 2, DefaultStance = 0 },
            new Faction { Id = 5, DefaultStance = 0 }
        };

        // Wildcard: FactionA = 0 (all) vs FactionB = 5 is Hostile (-1)
        // Specific override: FactionA = 1 vs FactionB = 5 is Friendly (1)
        var relations = new List<FactionRelations>
        {
            new FactionRelations
            {
                FactionA = 0,
                FactionB = 5,
                HostilityStance = -1,
                HostilityBidirectional = 1
            },
            new FactionRelations
            {
                FactionA = 1,
                FactionB = 5,
                HostilityStance = 1,
                HostilityBidirectional = 1
            }
        };

        var hostility = new FactionHostility(factions, relations);

        // Faction 1 vs 5 should be friendly (specific override)
        Assert.True(hostility.IsFriendlyFaction(1, 5));
        Assert.False(hostility.IsHostileFaction(1, 5));
        Assert.Equal(HostilityStance.Friendly, hostility.GetFactionStance(1, 5));

        // Faction 2 vs 5 should be hostile (from wildcard)
        Assert.True(hostility.IsHostileFaction(2, 5));
        Assert.False(hostility.IsFriendlyFaction(2, 5));
        Assert.Equal(HostilityStance.Hostile, hostility.GetFactionStance(2, 5));
    }

    [Fact]
    public void Fallback_DifferentUnknownFactions_DefaultToHostile()
    {
        var hostility = new FactionHostility(new List<Faction>(), new List<FactionRelations>());

        // Unknown different factions fallback to hostile
        Assert.True(hostility.IsHostileFaction(100, 200));
        Assert.False(hostility.IsFriendlyFaction(100, 200));

        // Same unknown faction is not hostile
        Assert.False(hostility.IsHostileFaction(100, 100));
        Assert.True(hostility.IsFriendlyFaction(100, 100));
    }

    private static (List<Faction> factions, List<FactionRelations> relations) CreateStandardFactions()
    {
        var factions = new List<Faction>
        {
            new Faction { Id = 1, InternalName = "accord", DefaultStance = 0 },         // Accord (Player)
            new Faction { Id = 2, InternalName = "chosen", DefaultStance = -1 },        // Chosen (Hostile)
            new Faction { Id = 3, InternalName = "citizen", DefaultStance = 1 },       // Citizen (Friendly)
            new Faction { Id = 6, InternalName = "melded_aranha", DefaultStance = -1 }, // Melded Aranha (Hostile)
            new Faction { Id = 7, InternalName = "aranha", DefaultStance = -1 },       // Aranha (Hostile)
            new Faction { Id = 17, InternalName = "tanken", DefaultStance = -1 },      // Tanken (Hostile)
            new Faction { Id = 22, InternalName = "bandits", DefaultStance = -1 },     // Bandits (Hostile)
            new Faction { Id = 30, InternalName = "neutral_fauna", DefaultStance = 0 }  // Neutral fauna
        };

        var relations = new List<FactionRelations>
        {
            // Accord vs Chosen is explicitly Hostile (-1) and bidirectional
            new FactionRelations
            {
                FactionA = 1,
                FactionB = 2,
                HostilityStance = -1,
                HostilityBidirectional = 1
            },

            // Accord vs Citizen is explicitly Friendly (1) and bidirectional
            new FactionRelations
            {
                FactionA = 1,
                FactionB = 3,
                HostilityStance = 1,
                HostilityBidirectional = 1
            },

            // Bandits vs Accord is explicitly Hostile (-1)
            new FactionRelations
            {
                FactionA = 22,
                FactionB = 1,
                HostilityStance = -1,
                HostilityBidirectional = 1
            }
        };

        return (factions, relations);
    }
}
