using System;
using System.IO;
using WebHost.ClientApi.Services;
using Xunit;

namespace PIN.Tests.Accounts;

public class ServerDataRootTests
{
    [Fact]
    public void ExplicitPinRoot_UsesPackagedServerData_AndFailsClosedWhenMissing()
    {
        var previousRoot = Environment.GetEnvironmentVariable("PIN_ROOT");
        var previousOverride = TransactionBridgeClient.DirectoryOverride;
        var root = Path.Combine(Path.GetTempPath(), "pin-root-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            TransactionBridgeClient.DirectoryOverride = null;
            Environment.SetEnvironmentVariable("PIN_ROOT", root);
            Assert.Null(TransactionBridgeClient.ServerDataDirectory);
            var data = Path.Combine(root, "ServerData");
            Directory.CreateDirectory(data);
            Assert.Equal(data, TransactionBridgeClient.ServerDataDirectory);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PIN_ROOT", previousRoot);
            TransactionBridgeClient.DirectoryOverride = previousOverride;
            Directory.Delete(root, true);
        }
    }
}
