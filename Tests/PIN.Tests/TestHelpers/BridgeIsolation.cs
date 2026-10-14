using System;
using System.IO;
using System.Runtime.CompilerServices;

namespace PIN.Tests.TestHelpers;

/// <summary>
/// Round 6: web controllers now reach the game server through the file bridge. Tests must never drop requests into the
/// real ServerData folder (or wait 3 s for a game server that is not there), so every test run gets its own empty
/// bridge folder and a short timeout.
/// </summary>
internal static class BridgeIsolation
{
    public static readonly string Directory = Path.Combine(Path.GetTempPath(), "pin-tests-bridge-" + Guid.NewGuid().ToString("N"));

    public static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(200);

    [ModuleInitializer]
    internal static void Initialize()
    {
        System.IO.Directory.CreateDirectory(Directory);
        WebHost.ClientApi.Services.TransactionBridgeClient.DirectoryOverride = Directory;
        WebHost.ClientApi.Services.TransactionBridgeClient.Timeout = Timeout;
    }
}
