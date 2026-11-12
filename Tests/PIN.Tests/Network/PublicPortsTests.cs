using System;
using System.IO;
using Shared.Common;
using Xunit;

namespace PIN.Tests.Network;

public class PublicPortsTests
{
    [Theory]
    [InlineData("[]", 25000)]
    [InlineData("{\"Matrix\":\"26000\"}", 25000)]
    [InlineData("{\"Matrix\":26000}", 26000)]
    public void MatrixPortHandlesConfigurationShape(string json, int expected)
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var data = Directory.CreateDirectory(Path.Combine(root, "ServerData"));
        var oldRoot = Environment.GetEnvironmentVariable("PIN_ROOT");
        var oldPort = Environment.GetEnvironmentVariable("PIN_PUBLIC_MATRIX_PORT");
        try
        {
            File.WriteAllText(Path.Combine(data.FullName, "public_ports.json"), json);
            Environment.SetEnvironmentVariable("PIN_ROOT", root);
            Environment.SetEnvironmentVariable("PIN_PUBLIC_MATRIX_PORT", null);
            Assert.Equal((ushort)expected, PublicPorts.Matrix());
        }
        finally
        {
            Environment.SetEnvironmentVariable("PIN_ROOT", oldRoot);
            Environment.SetEnvironmentVariable("PIN_PUBLIC_MATRIX_PORT", oldPort);
            File.Delete(Path.Combine(data.FullName, "public_ports.json"));
            Directory.Delete(data.FullName);
            Directory.Delete(root);
        }
    }
}
