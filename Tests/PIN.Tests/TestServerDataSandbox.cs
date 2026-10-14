using System;
using System.IO;
using System.Runtime.CompilerServices;

namespace PIN.Tests;

/// <summary>
/// QA 2026-10-06: the suite used to resolve ServerData by climbing to PIN.sln, i.e. the live
/// ServerData/characters.json of the dev install. Every run appended TestUser*/BuyerTest/TradeTester_* characters
/// there and rewrote the file the running servers use. Before any test runs, PIN_ROOT now points to a throwaway
/// copy of ServerData; tests that pick their own path (CustomStoragePath, PathOverride, PIN_ROOT) are unaffected.
/// </summary>
internal static class TestServerDataSandbox
{
    public static string Root { get; private set; } = string.Empty;

    [ModuleInitializer]
    internal static void Initialize()
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PIN_TESTS_USE_LIVE_SERVERDATA")))
        {
            return;
        }

        Root = Path.Combine(Path.GetTempPath(), "pin-tests-" + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N")[..8]);
        var target = Directory.CreateDirectory(Path.Combine(Root, "ServerData")).FullName;
        File.WriteAllText(Path.Combine(Root, "PIN.sln"), string.Empty);
        var live = FindLiveServerData();
        if (live != null)
        {
            foreach (var file in Directory.GetFiles(live))
            {
                var name = Path.GetFileName(file);
                // Lock/heartbeat/bridge files belong to running servers; never copy them.
                if (name.EndsWith(".heartbeat", StringComparison.OrdinalIgnoreCase) || name.EndsWith("_request.json", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    File.Copy(file, Path.Combine(target, name), true);
                }
                catch (IOException)
                {
                }
            }
        }

        if (!File.Exists(Path.Combine(target, "characters.json")))
        {
            File.WriteAllText(Path.Combine(target, "characters.json"), "[]");
        }

        Environment.SetEnvironmentVariable("PIN_ROOT", Root);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                Directory.Delete(Root, true);
            }
            catch (Exception)
            {
            }
        };
    }

    private static string? FindLiveServerData()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && dir != null; i++)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PIN.sln")) && Directory.Exists(Path.Combine(dir.FullName, "ServerData")))
            {
                return Path.Combine(dir.FullName, "ServerData");
            }

            dir = dir.Parent;
        }

        return null;
    }
}
