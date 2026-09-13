using System.Collections.Generic;
using AeroMessages.GSS.Character.Command;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.dbfabrication;
using GameServer.StaticDB.Records.dbitems;
using GameServer.Systems.Fabrication;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Fabrication;

public class FabricationServiceTests
{
    private readonly FakeShard _shard;
    private readonly FabricationService _service;

    public FabricationServiceTests()
    {
        _shard = new FakeShard();
        _service = new FabricationService(_shard);
    }

    [Fact]
    public void HandleExecuteTinkeringPlan_UnknownPlan_ReturnsFailure()
    {
        var player = new TestPlayer(_shard) { PlayerId = 1001 };
        var req = new ExecuteTinkeringPlan
        {
            Unk1 = 999999, // unknown plan
            Unk2 = [],
            Unk3 = [],
            Unk4 = [],
        };

        var resp = _service.HandleExecuteTinkeringPlan(player, req);

        Assert.NotNull(resp);
        Assert.Equal(0, resp.Unk3); // 0 = fail
        Assert.Equal("INVALID_PLAN", resp.Unk1);
    }

    [Fact]
    public void HandleFabricationStartAndClaim_LifecycleWorks()
    {
        var player = new TestPlayer(_shard) { PlayerId = 1002 };
        var startReq = new FabricationStart
        {
            Unk1 = 10001, // recipe id
            Unk2 = 1,
        };

        _service.HandleFabricationStart(player, startReq);

        // Fetch instances should return 1 instance
        _service.HandleFabricationFetchAllInstances(player);

        // Claim instance
        var claimReq = new FabricationClaim
        {
            Unk1 = 10001,
            Unk2 = 0,
        };

        _service.HandleFabricationClaim(player, claimReq);
    }
}
