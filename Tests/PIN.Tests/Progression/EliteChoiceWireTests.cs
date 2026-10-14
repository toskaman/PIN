using System;
using System.IO;
using System.Linq;
using FauFau.Formats;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Progression;

[Collection("StaticDB")]
public class EliteChoiceWireTests
{
    [Fact]
    public void RolledStatCardsReferenceNativeUpgradeIdsAndFloatBonuses()
    {
        const string path = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";
        Assert.True(File.Exists(path), "Native prod-1962 SDB is required for this wire regression.");
        var database = new StaticDB();
        database.Read(path);
        SDBInterface.Init(database);
        var table = database.GetTableByName("dbelitelevels::EliteLevelsUpgradeTable");
        int idColumn = table.GetColumnIndexByName("id");
        int nameColumn = table.GetColumnIndexByName("name_id");
        var names = table.Rows.ToDictionary(row => Convert.ToUInt32(row[idColumn]), row => Convert.ToUInt32(row[nameColumn]));
        using var shard = new FakeShard();
        var character = new CharacterEntity(shard, 0x9201);
        character.RollEliteUpgrades();
        Assert.NotEmpty(character.CurrentAvailableEliteUpgrades);
        foreach (var choice in character.CurrentAvailableEliteUpgrades)
        {
            Assert.True(names.ContainsKey(choice.UpgradeId), $"Unknown native upgrade ID {choice.UpgradeId}");
            Assert.Equal(1u, choice.Unk_1);
            Assert.Equal(names[choice.UpgradeId], choice.LocalizationId);
            float bonus = BitConverter.UInt32BitsToSingle(choice.StatValue);
            Assert.True(float.IsFinite(bonus) && bonus >= 0.01f, $"Invalid stat bonus {bonus}");
            // Client RE: category 1 needs data[0] = upgrade_level (first level is 1 for a fresh character).
            Assert.Equal(new uint[] { 1u }, choice.AdditionalInfo);
        }
    }
}
