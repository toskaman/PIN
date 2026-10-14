using System.Collections.Concurrent;
using System.Numerics;
using GameServer.Entities.Outpost;
using GameServer.Systems.Admin;
using GameServer.Systems.Admin.Commands;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Warfront;

public class WarfrontServerCommandTests
{
    private readonly FakeShard _shard;
    private readonly OutpostEntity _outpost;
    private readonly uint _outpostId = 101;
    private readonly WarfrontServerCommand _command;
    private readonly ServerCommandContext _context;

    public WarfrontServerCommandTests()
    {
        _shard = new FakeShard();

        var record = new GameServer.StaticDB.Records.customdata.Outpost
        {
            OutpostName = 10001,
            Position = new Vector3(100, 200, 10),
            FactionId = 1,
            SinUnlockIndex = (byte)_outpostId,
            Radius = 30f,
            LevelBandId = 1,
            MarkerType = 1,
            OutpostType = 1,
            SpawnPoints = [new() { Position = new Vector3(100, 200, 10) }]
        };

        _outpost = new OutpostEntity(_shard, 5001, record);
        var zoneOutposts = new ConcurrentDictionary<uint, OutpostEntity>();
        zoneOutposts[_outpostId] = _outpost;
        _shard.Outposts[_shard.ZoneId] = zoneOutposts;
        _shard.Entities[_outpost.EntityId] = _outpost;

        _command = new WarfrontServerCommand();
        _context = new ServerCommandContext
        {
            Shard = _shard,
            SourcePlayer = null,
            Service = null,
            Target = null
        };
    }

    [Fact]
    public void Status_Command_ExecutesWithoutError()
    {
        _command.Execute(["status"], _context);
        _shard.Warfront.TriggerIncursion(_outpostId);
        _command.Execute(["status"], _context);
    }

    [Fact]
    public void List_Command_ExecutesWithoutError()
    {
        _command.Execute(["list"], _context);
    }

    [Fact]
    public void Trigger_WithOutpostId_StartsIncursion()
    {
        Assert.False(_shard.Warfront.GetActiveIncursions().ContainsKey(_outpostId));
        _command.Execute(["trigger", _outpostId.ToString()], _context);
        Assert.True(_shard.Warfront.GetActiveIncursions().ContainsKey(_outpostId));
    }

    [Fact]
    public void Trigger_WithoutParam_TriggersRandomIncursion()
    {
        Assert.Empty(_shard.Warfront.GetActiveIncursions());
        _command.Execute(["trigger"], _context);
        Assert.NotEmpty(_shard.Warfront.GetActiveIncursions());
    }

    [Fact]
    public void Recapture_Command_RestoresAccordControl()
    {
        _shard.Warfront.TriggerIncursion(_outpostId);
        _shard.Warfront.Tick(0.05, _shard.CurrentTimeLong + 200_000, System.Threading.CancellationToken.None);
        Assert.Equal((byte)2, _outpost.Outpost_ObserverView.FactionIdProp);

        _command.Execute(["recapture", _outpostId.ToString()], _context);

        Assert.Equal((byte)1, _outpost.Outpost_ObserverView.FactionIdProp);
        Assert.False(_shard.Warfront.GetActiveIncursions().ContainsKey(_outpostId));
    }
}
