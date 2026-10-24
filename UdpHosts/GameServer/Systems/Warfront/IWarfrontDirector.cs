#nullable enable
using System.Collections.Generic;
using System.Threading;
using GameServer.Entities.Outpost;

namespace GameServer.Systems.Warfront;

public enum IncursionPhase
{
    Idle,
    Landing,
    UnderAttack,
    CapturedByChosen,
    Recaptured
}

public class WarfrontIncursion
{
    public uint OutpostId { get; set; }
    public OutpostEntity? Outpost { get; set; }
    public IncursionPhase Phase { get; set; } = IncursionPhase.Idle;
    public ulong StartedAt { get; set; }
    public ulong DefenseExpiresAt { get; set; }
    public List<ulong> InvaderEntityIds { get; } = [];
    public List<ulong> GarrisonEntityIds { get; } = [];
}

public interface IWarfrontDirector
{
    void Tick(double deltaTime, ulong currentTime, CancellationToken ct);
    bool TriggerIncursion(uint outpostId);
    bool TriggerRandomIncursion();
    bool RecaptureOutpost(uint outpostId);
    IReadOnlyDictionary<uint, WarfrontIncursion> GetActiveIncursions();
}

