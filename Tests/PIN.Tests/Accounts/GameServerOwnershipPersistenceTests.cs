using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using GameServer.Data;
using Xunit;

namespace PIN.Tests.Accounts;

// One collection for every test that sets the static LocalCharacterPersistence.CustomStoragePath: in different
// collections xUnit ran them in parallel and they overwrote each other's storage path (flaky lifecycle tests).
[Collection("StaticDB")]
public class GameServerOwnershipPersistenceTests
{
    [Fact]
    public void GameServerFrameSave_PreservesWebAssignedOwnership()
    {
        var previous = LocalCharacterPersistence.CustomStoragePath;
        var path = Path.Combine(Path.GetTempPath(), "pin-server-owner-" + Guid.NewGuid().ToString("N") + ".json");
        const ulong guid = 0x4658281c142e9f00ul;
        try
        {
            File.WriteAllText(path, "[{\"CharacterGuid\":" + guid + ",\"Name\":\"Pilot\",\"AccountUid\":\"owner-uid\",\"FrameSdbId\":76331}]");
            LocalCharacterPersistence.CustomStoragePath = path;
            Assert.True(LocalCharacterPersistence.SaveCharacterFrame(guid, 76335));
            var saved = JsonNode.Parse(File.ReadAllText(path))!.AsArray().Single()!;
            Assert.Equal("owner-uid", (string?)saved["AccountUid"]);
            Assert.Equal(76335, (int)saved["FrameSdbId"]!);
        }
        finally
        {
            LocalCharacterPersistence.CustomStoragePath = previous;
            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
                // A background persistence flush may still hold the temp file; it lives in %TEMP% anyway.
            }
        }
    }
}
