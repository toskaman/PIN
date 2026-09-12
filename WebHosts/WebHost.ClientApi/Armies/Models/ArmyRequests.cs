#nullable enable
using System.Collections.Generic;

namespace WebHost.ClientApi.Armies.Models;

public class CreateArmyReq
{
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool IsRecruiting { get; set; } = true;
    public string Playstyle { get; set; } = "pve";
    public string Personality { get; set; } = "Casual";
    public string Region { get; set; } = "All";
    public string? Website { get; set; }
}

public class UpdateArmyReq
{
    public bool? IsRecruiting { get; set; }
    public string? Playstyle { get; set; }
    public string? Personality { get; set; }
    public string? Region { get; set; }
    public string? Motd { get; set; }
    public string? Website { get; set; }
    public string? Description { get; set; }
    public string? LoginMessage { get; set; }
}

public class EstablishArmyTagReq
{
    public string Tag { get; set; } = string.Empty;
}

public class InviteToArmyReq
{
    public string CharacterName { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public ulong InviterGuid { get; set; }
}

public class ApplyToArmyReq
{
    public ulong CharacterGuid { get; set; }
    public string CharacterName { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
}

public class BatchRanksReq
{
    public List<ArmyRank> Ranks { get; set; } = [];
}

public class BatchMemberRankReq
{
    public List<MemberRankUpdate> Updates { get; set; } = [];
}

public class MemberRankUpdate
{
    public ulong CharacterGuid { get; set; }
    public uint ArmyRankId { get; set; }
}

public class PublicNoteReq
{
    public string PublicNote { get; set; } = string.Empty;
}

public class StepDownReq
{
    public string NewCommanderName { get; set; } = string.Empty;
}

public class BatchApproveReq
{
    public List<uint> ApplicationIds { get; set; } = [];
}
