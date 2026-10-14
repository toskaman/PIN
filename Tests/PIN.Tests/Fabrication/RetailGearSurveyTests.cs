using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FauFau.Formats;
using GameServer.StaticDB.Records.dbitems;
using GameServer.StaticDB.Records.dblocalization;
using Xunit;
using Xunit.Abstractions;

namespace PIN.Tests.Fabrication;

/// <summary>
/// Surveys the 1.7 gear that could be bridged into the classic nanoprinter: how much of it there
/// is, whether it carries the Mass / Power / CPU attributes the 0.8 fitting budgets were built on,
/// and whether Tier.Stage lines up with the classic Stage I to IV.
/// </summary>
[Collection("StaticDB")]
public class RetailGearSurveyTests
{
    private const string SdbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";

    private readonly ITestOutputHelper _output;

    public RetailGearSurveyTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void SurveyRetailGear()
    {
        if (!File.Exists(SdbPath))
        {
            _output.WriteLine("SDB not found at: " + SdbPath);
            return;
        }

        var sdb = new StaticDB();
        sdb.Read(SdbPath);

        var loc = SdbTableLoader.Load<LocalizedText>(sdb, "dblocalization::LocalizedText")
            .GroupBy(l => l.Id)
            .ToDictionary(
                g => g.Key,
                g => g.Select(l => l.English?.Trim() ?? string.Empty)
                      .FirstOrDefault(t => !string.IsNullOrWhiteSpace(t)) ?? string.Empty);

        string L(uint id) => loc.TryGetValue(id, out var v) ? v : string.Empty;

        var attributes = SdbTableLoader.Load<AttributeDefinition>(sdb, "dbitems::AttributeDefinition");
        _output.WriteLine("AttributeDefinition rows: " + attributes.Count);
        foreach (var a in attributes.OrderBy(a => a.Id))
        {
            _output.WriteLine("  attr #" + a.Id + " name='" + a.Name + "' loc='" + L(a.LocalizedNameId)
                + "' category=" + a.AttributeCategory + " dataType=" + a.DataType + " isModifier=" + a.IsModifier);
        }

        var tiers = SdbTableLoader.Load<TierRecord>(sdb, "dbitems::Tier");
        _output.WriteLine("Tier rows: " + tiers.Count);
        foreach (var t in tiers.OrderBy(t => t.Type).ThenBy(t => t.Tier))
        {
            _output.WriteLine("  tier #" + t.Id + " type=" + t.Type + " tier=" + t.Tier + " stage=" + t.Stage + " name='" + L(t.LocalizedNameId) + "'");
        }

        var rootItems = SdbTableLoader.Load<RootItem>(sdb, "dbitems::RootItem");
        var named = rootItems.Where(r => !string.IsNullOrWhiteSpace(L(r.NameId))).ToList();
        byte[] gearTypes = [1, 2, 3, 4, 5, 6, 10, 11];
        var gear = named.Where(r => gearTypes.Contains(r.Type)).ToList();
        var approved = gear.Where(r => r.ApprovalState == 1).ToList();
        var referenced = approved.Where(r => r.IsReferenced != 0).ToList();

        _output.WriteLine("named items: " + named.Count);
        _output.WriteLine("  of gear types: " + gear.Count);
        _output.WriteLine("  approved (ApprovalState 1): " + approved.Count);
        _output.WriteLine("  and referenced: " + referenced.Count);
        _output.WriteLine("  distinct names among those: " + referenced.Select(r => L(r.NameId)).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        _output.WriteLine("  by type: " + string.Join(", ", referenced.GroupBy(r => r.Type).OrderBy(g => g.Key).Select(g => g.Key + "=" + g.Count())));
        _output.WriteLine("  by tier: " + string.Join(", ", referenced.GroupBy(r => r.TierId).OrderBy(g => g.Key).Select(g => g.Key + "=" + g.Count())));
        _output.WriteLine("  RequiredLevel spread: " + string.Join(", ", referenced.GroupBy(r => r.RequiredLevel).OrderBy(g => g.Key).Take(12).Select(g => g.Key + "=" + g.Count())));

        var ranges = SdbTableLoader.Load<AttributeRange>(sdb, "dbitems::AttributeRange");
        _output.WriteLine("AttributeRange rows: " + ranges.Count);
        var byItem = ranges.GroupBy(r => r.ItemId).ToDictionary(g => g.Key, g => g.ToList());
        _output.WriteLine("  items with attributes: " + byItem.Count);
        _output.WriteLine("  referenced gear with attributes: " + referenced.Count(r => byItem.ContainsKey(r.SdbId)));

        var attrName = attributes.ToDictionary(a => (ushort)a.Id, a => a.Name ?? string.Empty);
        var interesting = attributes
            .Where(a => (a.Name ?? string.Empty).Contains("mass", StringComparison.OrdinalIgnoreCase)
                        || (a.Name ?? string.Empty).Contains("power", StringComparison.OrdinalIgnoreCase)
                        || (a.Name ?? string.Empty).Contains("cpu", StringComparison.OrdinalIgnoreCase))
            .Select(a => (ushort)a.Id)
            .ToHashSet();
        _output.WriteLine("  mass/power/cpu attribute ids: " + string.Join(", ", interesting));
        _output.WriteLine("  referenced gear carrying one of those: "
            + referenced.Count(r => byItem.TryGetValue(r.SdbId, out var rows) && rows.Any(x => interesting.Contains(x.AttributeId))));

        // 951 Mass, 952 Power, 953 CPU: the three fitting budgets the 0.8 nanoprinter was built
        // around, still carried per item in retail.
        ushort[] fitting = [951, 952, 953];
        bool HasFitting(RootItem r) => byItem.TryGetValue(r.SdbId, out var rows) && rows.Any(x => fitting.Contains(x.AttributeId));
        bool IsCreature(RootItem r)
        {
            var n = L(r.NameId);
            return n.StartsWith("MONSTER", StringComparison.OrdinalIgnoreCase)
                   || n.StartsWith("NPC", StringComparison.OrdinalIgnoreCase)
                   || n.Contains("DEV ", StringComparison.OrdinalIgnoreCase)
                   || n.Contains("TEST", StringComparison.OrdinalIgnoreCase);
        }

        var playable = referenced.Where(r => !IsCreature(r)).ToList();
        var withFitting = playable.Where(HasFitting).ToList();
        _output.WriteLine("playable gear (creature/dev rows removed): " + playable.Count
            + ", distinct names " + playable.Select(r => L(r.NameId)).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        _output.WriteLine("  carrying Mass/Power/CPU: " + withFitting.Count
            + ", distinct names " + withFitting.Select(r => L(r.NameId)).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        _output.WriteLine("  by type: " + string.Join(", ", withFitting.GroupBy(r => r.Type).OrderBy(g => g.Key).Select(g => g.Key + "=" + g.Count())));

        var tierStage = tiers.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First().Stage);
        _output.WriteLine("  by classic stage: " + string.Join(", ", withFitting
            .GroupBy(r => tierStage.TryGetValue(r.TierId, out var st) ? st : -99)
            .OrderBy(g => g.Key).Select(g => g.Key + "=" + g.Count())));

        foreach (var sample in withFitting.Take(6))
        {
            var rows = byItem[sample.SdbId].Where(x => fitting.Contains(x.AttributeId)).ToList();
            _output.WriteLine("  FIT '" + L(sample.NameId) + "' type=" + sample.Type + " tierId=" + sample.TierId
                + " lvl=" + sample.RequiredLevel + " -> "
                + string.Join(", ", rows.Select(x => (attrName.TryGetValue(x.AttributeId, out var n) ? n : "?")
                    + "=" + x.Base.ToString("0.##") + "+" + x.PerLevel.ToString("0.###") + "/lvl")));
        }

        foreach (var sample in referenced.Where(r => byItem.ContainsKey(r.SdbId)).Take(4))
        {
            _output.WriteLine("  sample '" + L(sample.NameId) + "' type=" + sample.Type + " tier=" + sample.TierId + " lvl=" + sample.RequiredLevel);
            foreach (var row in byItem[sample.SdbId].Take(10))
            {
                _output.WriteLine("      " + (attrName.TryGetValue(row.AttributeId, out var n) ? n : "attr#" + row.AttributeId)
                    + " base=" + row.Base.ToString("0.##") + " perLevel=" + row.PerLevel.ToString("0.###"));
            }
        }

        Assert.NotEmpty(rootItems);
    }
}
