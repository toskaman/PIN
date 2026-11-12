using System.IO;
using System.Linq;
using FauFau.Formats;
using GameServer.StaticDB;
using GameServer.Test;
using Xunit;
using Zone = GameServer.Data.Zone;

namespace PIN.Tests.Spawners;

public class SdbZoneClassificationTests
{
    [Fact]
    public void ZoneCategories_MatchEveryProd1962ZoneRecord()
    {
        var clientPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";
        var repositoryPath = Path.GetFullPath(Path.Combine(System.AppContext.BaseDirectory, "../../../../../clientdb.sd2"));
        var path = File.Exists(clientPath) ? clientPath : repositoryPath;
        Assert.True(File.Exists(path), "Compatible clientdb.sd2 is required for the zone classification audit.");
        var database = new StaticDB();
        database.Read(path);
        var zones = new StaticDBLoader(database).LoadZoneRecord().Values.ToList();

        Assert.Equal(39, zones.Count);
        Assert.Equal(zones.Where(z => z.ZoneType == 0).Select(z => z.Id).Order(), Zone.OtherZones.Order());
        Assert.Equal(zones.Where(z => z.ZoneType == 1).Select(z => z.Id).Order(), Zone.OpenWorldZones.Order());
        Assert.Equal(zones.Where(z => z.ZoneType == 2).Select(z => z.Id).Order(), Zone.AdventureZones.Order());
        Assert.Equal(zones.Where(z => z.ZoneType == 3).Select(z => z.Id).Order(), Zone.HolmgangZones.Order());
    }

    [Fact]
    public void ClientCategory_DoesNotEnableUnsupportedTrialOrMissingKanaloaAssets()
    {
        Assert.False(DataUtils.IsPlayableZone(1172));
        Assert.False(DataUtils.IsPlayableZone(1022));
    }
}
