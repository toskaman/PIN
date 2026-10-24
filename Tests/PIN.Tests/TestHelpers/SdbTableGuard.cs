using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace PIN.Tests.TestHelpers;

/// <summary>
/// AUDIT pass 9 (test isolation): snapshots every static table of SDBInterface / CustomDBInterface and puts them back on
/// Dispose. Tests that install fake tables (Set*ForTesting) or clear them in Dispose left the real tables replaced for
/// the rest of the run, so later real-data tests saw missing rows (e.g. no item module 130415 after ModuleSocketTests,
/// only test tiny objects after TinyObjectCommandTests).
/// </summary>
public sealed class SdbTableGuard : IDisposable
{
    private static readonly Type[] Holders = [typeof(GameServer.StaticDB.SDBInterface), typeof(GameServer.StaticDB.CustomDBInterface)];
    private readonly List<(FieldInfo Field, object? Value)> _saved;

    public SdbTableGuard()
    {
        // snapshot the real tables, not the empty ones of a run that has not loaded the SDB yet (another thread may load
        // it while this test runs, and restoring the empty snapshot would wipe it)
        if (PIN.Tests.Audit.AuditSdb.Available)
        {
            _ = PIN.Tests.Audit.AuditSdb.Raw;
        }

        _saved = Holders.SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
            .Where(f => !f.IsInitOnly && !f.IsLiteral)
            .Select(f => (f, f.GetValue(null)))
            .ToList();
    }

    public void Dispose()
    {
        foreach (var (field, value) in _saved)
        {
            field.SetValue(null, value);
        }
    }
}
