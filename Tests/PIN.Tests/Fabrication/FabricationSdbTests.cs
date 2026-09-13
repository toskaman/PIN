using System;
using System.IO;
using System.Linq;
using System.Reflection;
using FauFau.Formats;
using GameServer.StaticDB.Records.dbfabrication;
using GameServer.StaticDB.Records.dbitems;
using Xunit;
using Xunit.Abstractions;

namespace PIN.Tests.Fabrication;

[Collection("StaticDB")]
public class FabricationSdbTests
{
    private const string SdbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";
    private readonly ITestOutputHelper _output;

    public FabricationSdbTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void VerifyFabricationAndTinkeringSdbTables()
    {
        if (!File.Exists(SdbPath))
        {
            _output.WriteLine("SDB not found at: " + SdbPath);
            return;
        }

        var sdb = new StaticDB();
        sdb.Read(SdbPath);

        // Check dbfabrication::Recipe
        var recipes = LoadTableSafe<Recipe>(sdb, "dbfabrication::Recipe");
        _output.WriteLine($"dbfabrication::Recipe count: {recipes?.Count ?? -1}");
        Assert.NotNull(recipes);
        Assert.True(recipes.Count > 0);

        // Check dbfabrication::Ingredient
        var ingredients = LoadTableSafe<Ingredient>(sdb, "dbfabrication::Ingredient");
        _output.WriteLine($"dbfabrication::Ingredient count: {ingredients?.Count ?? -1}");

        // Check dbitems::Blueprints
        var blueprints = LoadTableSafe<Blueprints>(sdb, "dbitems::Blueprints");
        _output.WriteLine($"dbitems::Blueprints count: {blueprints?.Count ?? -1}");

        // Check dbitems::Blueprint_Items
        var blueprintItems = LoadTableSafe<Blueprint_Items>(sdb, "dbitems::Blueprint_Items");
        _output.WriteLine($"dbitems::Blueprint_Items count: {blueprintItems?.Count ?? -1}");

        // Check dbitems::TinkerPlans
        var tinkerPlans = LoadTableSafe<TinkerPlans>(sdb, "dbitems::TinkerPlans");
        _output.WriteLine($"dbitems::TinkerPlans count: {tinkerPlans?.Count ?? -1}");

        // Check dbitems::TinkerPlansInputItems
        var tinkerInputs = LoadTableSafe<TinkerPlansInputItems>(sdb, "dbitems::TinkerPlansInputItems");
        _output.WriteLine($"dbitems::TinkerPlansInputItems count: {tinkerInputs?.Count ?? -1}");

        // Check dbitems::TinkerPlansOutputItems
        var tinkerOutputs = LoadTableSafe<TinkerPlansOutputItems>(sdb, "dbitems::TinkerPlansOutputItems");
        _output.WriteLine($"dbitems::TinkerPlansOutputItems count: {tinkerOutputs?.Count ?? -1}");

        foreach (var p in tinkerPlans?.Take(3) ?? [])
        {
            _output.WriteLine($"TinkerPlan Id={p.Id} CritChance={p.BaseCriticalChance} MinRank={p.MinRank} MaxRank={p.MaxRank}");
            var inputs = tinkerInputs?.Where(i => i.TinkerplansId == p.Id);
            foreach (var inp in inputs ?? [])
            {
                _output.WriteLine($"  Input: ItemId={inp.ItemId} Qty={inp.Quantity} IsGear={inp.IsGear} RankOffset={inp.RankOffset}");
            }

            var outputs = tinkerOutputs?.Where(o => o.TinkerplansId == p.Id);
            foreach (var outp in outputs ?? [])
            {
                _output.WriteLine($"  Output: ItemId={outp.ItemId} IsGear={outp.IsGear} RankOffset={outp.RankOffset} CritType={outp.CriticalType}");
            }
        }
    }

    private System.Collections.Generic.List<T>? LoadTableSafe<T>(StaticDB sdb, string tableName)
        where T : class, new()
    {
        try
        {
            var table = sdb.GetTableByName(tableName);
            if (table == null)
            {
                _output.WriteLine($"Table {tableName} not found in SDB");
                return null;
            }

            var list = new System.Collections.Generic.List<T>();
            var propNaming = new Shared.Common.SnakeCasePropertyNamingPolicy();
            var properties = typeof(T).GetProperties()
                .Select(p => new
                {
                    Prop = p,
                    Index = table.GetColumnIndexByName(propNaming.ConvertName(p.Name)) != -1
                        ? table.GetColumnIndexByName(propNaming.ConvertName(p.Name))
                        : table.GetColumnIndexByName(p.Name),
                })
                .Where(x => x.Index != -1)
                .ToList();

            foreach (var row in table.Rows)
            {
                var item = new T();
                foreach (var p in properties)
                {
                    try
                    {
                        object val = row[p.Index];
                        if (val != null)
                        {
                            if (p.Prop.PropertyType == typeof(string) && val is string str)
                            {
                                p.Prop.SetValue(item, str.Replace("\0", string.Empty));
                            }
                            else
                            {
                                p.Prop.SetValue(item, Convert.ChangeType(val, Nullable.GetUnderlyingType(p.Prop.PropertyType) ?? p.Prop.PropertyType));
                            }
                        }
                    }
                    catch
                    {
                    }
                }

                list.Add(item);
            }

            return list;
        }
        catch (Exception ex)
        {
            _output.WriteLine($"Error loading {tableName}: {ex.Message}");
            return null;
        }
    }
}
