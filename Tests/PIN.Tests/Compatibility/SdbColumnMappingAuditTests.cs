using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using FauFau.Formats;
using GameServer.StaticDB;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Xunit;
using Xunit.Abstractions;

namespace PIN.Tests.Compatibility;

[Collection("StaticDB")]
public class SdbColumnMappingAuditTests
{
    private readonly ITestOutputHelper _output;

    public SdbColumnMappingAuditTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void Audit_All_Sdb_Loaders_For_Missing_Columns()
    {
        const string sdbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";
        if (!File.Exists(sdbPath))
        {
            _output.WriteLine("SDB not found.");
            return;
        }

        var sdb = new StaticDB();
        sdb.Read(sdbPath);

        var captured = new List<string>();
        var originalLogger = Log.Logger;
        try
        {
            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Verbose()
                .WriteTo.Sink(new DelegatingSink(evt =>
                {
                    if (evt.Level >= LogEventLevel.Warning)
                    {
                        captured.Add($"[{evt.Level}] {evt.RenderMessage()}");
                    }
                }))
                .CreateLogger();

            var loader = new StaticDBLoader(sdb);
            var methods = typeof(StaticDBLoader)
                .GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(m => m.Name.StartsWith("Load") && m.GetParameters().Length == 0)
                .OrderBy(m => m.Name)
                .ToList();

            _output.WriteLine($"Found {methods.Count} loader methods.");

            foreach (var method in methods)
            {
                try
                {
                    method.Invoke(loader, null);
                }
                catch (Exception ex)
                {
                    _output.WriteLine($"Error calling {method.Name}: {ex.InnerException?.Message ?? ex.Message}");
                }
            }

            _output.WriteLine($"=== TOTAL WARNINGS/ERRORS: {captured.Count} ===");
            foreach (var w in captured.Distinct())
            {
                _output.WriteLine(w);
            }
        }
        finally
        {
            Log.Logger = originalLogger;
        }

        // Assert that zero warnings and zero errors were emitted across all 268 SDB loaders
        Assert.Empty(captured);

        // Verify mathematical hash identity for both resolved SDB column names
        uint targetTurret = 0xE0A9C93B;
        uint targetMission = 0x79A13C3B;

        var getHashMethod = typeof(StaticDB).GetMethod("GetHash", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        var getHash = (Func<string, uint>)Delegate.CreateDelegate(typeof(Func<string, uint>), getHashMethod!);

        Assert.Equal(targetTurret, getHash("muzzle_hardpoint_name"));
        Assert.Equal(targetMission, getHash("show_SIN_trail"));

        // Verify loaded data has columns properly populated
        var loaderInstance = new StaticDBLoader(sdb);

        var turretWeapons = loaderInstance.LoadTurretWeapon();
        Assert.NotEmpty(turretWeapons);
        Assert.Contains(turretWeapons.Values, t => !string.IsNullOrEmpty(t.MuzzleHardpoint));

        var missionObjectives = loaderInstance.LoadMissionObjectives();
        Assert.NotEmpty(missionObjectives);
        Assert.Contains(missionObjectives.Values.SelectMany(list => list), o => o.ShowSINTrail == 1);
    }

    [Fact]
    public void Test_MonsterScaling_And_AttributeRange()
    {
        const string sdbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";
        if (!File.Exists(sdbPath))
        {
            return;
        }

        var sdb = new StaticDB();
        sdb.Read(sdbPath);
        var tableNames = new[] { "dbcharacter::MonsterScaling", "dbcharacter::MonsterAttributeRange" };
        var lines = new List<string>();
        foreach (var name in tableNames)
        {
            var t = sdb.GetTableByName(name);
            lines.Add($"Table {name}: {(t != null ? $"Found with {t.Rows.Count} rows, {t.Columns.Count} cols" : "NULL")}");
            if (t != null)
            {
                // Inspect Column fields & properties
                var colFields = typeof(StaticDB.Column).GetFields();
                for (int i = 0; i < t.Columns.Count; i++)
                {
                    var col = t.Columns[i];
                    var details = string.Join(", ", colFields.Select(p => $"{p.Name}={p.GetValue(col)}"));
                    lines.Add($"   Col {i}: {details}");
                }

                // Test column names
                var candidates = new[] { "damage", "health", "level", "damage_scaling", "health_scaling", "level_scaling", "dmg", "hp", "lvl", "id", "scale", "scalar", "val", "value" };
                foreach (var c in candidates)
                {
                    var idx = t.GetColumnIndexByName(c);
                    if (idx != -1)
                    {
                        lines.Add($"   Candidate match: '{c}' -> col {idx}");
                    }
                }

                for (int r = 0; r < Math.Min(5, t.Rows.Count); r++)
                {
                    var row = t.Rows[r];
                    var rowVals = string.Join(", ", Enumerable.Range(0, t.Columns.Count).Select(c => $"{row[c]}"));
                    lines.Add($"   Row {r}: [{rowVals}]");
                }
            }
        }

        var monsterTable = sdb.GetTableByName("dbcharacter::Monster");
        if (monsterTable != null)
        {
            var loaderInst = new StaticDBLoader(sdb);
            var monsters = loaderInst.LoadMonster();
            var sampleIds = new uint[] { 528, 2342, 1184, 347, 506, 609, 1196, 452, 1304, 2407 };
            foreach (var sid in sampleIds)
            {
                if (monsters.TryGetValue(sid, out var m))
                {
                    lines.Add($"Monster {sid}: ScalingTableId={m.ScalingTableId}, DiffCost={m.DifficultyCost}, Chassis={m.ChassisId}, Behav={m.Behavior}");
                }
            }
            var allScalingIds = monsters.Values.Select(m => m.ScalingTableId).Distinct().ToList();
            lines.Add($"Distinct Monster ScalingTableIds: {string.Join(", ", allScalingIds)}");
        }

        var lbTable = sdb.GetTableByName("dbitems::LevelBand");
        if (lbTable != null)
        {
            var loaderInst = new StaticDBLoader(sdb);
            var lbs = loaderInst.LoadLevelBand();
            foreach (var lbid in new uint[] { 10013, 10062, 10017, 10018, 10015, 10063, 10048, 10014, 10016, 10021, 10020, 10022, 10024, 10025, 10026 })
            {
                if (lbs.TryGetValue(lbid, out var lb))
                {
                    lines.Add($"LevelBand {lbid}: Min={lb.Min}, Max={lb.Max}");
                }
            }
        }

        var marTable = sdb.GetTableByName("dbcharacter::MonsterAttributeRange");
        if (marTable != null)
        {
            var targetMonsterIds = new HashSet<uint> { 528, 2342, 1184, 347, 506, 609, 1196, 452, 1304, 2407 };
            for (int r = 0; r < marTable.Rows.Count; r++)
            {
                var row = marTable.Rows[r];
                uint mid = (uint)row[0];
                if (targetMonsterIds.Contains(mid))
                {
                    lines.Add($"   MAR for mob {mid}: Attr={(ushort)row[1]}, Min={(Half)row[2]}, Max={(Half)row[3]}, Base={(Half)row[4]}");
                }
            }
        }

        var outDir = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "research");
        File.WriteAllLines(Path.Combine(outDir, "monster_tables_check.txt"), lines);
    }



    private class DelegatingSink(Action<LogEvent> emit) : ILogEventSink
    {
        public void Emit(LogEvent logEvent) => emit(logEvent);
    }
}


