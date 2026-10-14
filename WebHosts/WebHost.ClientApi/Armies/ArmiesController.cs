#nullable enable
using System.Collections.Generic;
using Microsoft.AspNetCore.Mvc;
using WebHost.ClientApi.Armies.Models;
using WebHost.ClientApi.Characters;

namespace WebHost.ClientApi.Armies;

[ApiController]
public class ArmiesController : ControllerBase
{
    private readonly IArmyRepository _repo;
    private readonly ICharactersRepository? _chars;

    public ArmiesController(IArmyRepository repo, ICharactersRepository? chars = null)
    {
        _repo = repo;
        _chars = chars;
    }

    [Route("api/v3/armies")]
    [HttpGet]
    public object GetArmies([FromQuery] int page = 1, [FromQuery] int per_page = 11, [FromQuery] string q = "")
    {
        return _repo.GetArmies(page, per_page, q);
    }

    [Route("api/v3/armies/{armyId}")]
    [HttpGet]
    public object GetArmy(string armyId)
    {
        if (!ulong.TryParse(armyId, out var guid))
        {
            return NotFound(new { error = "Invalid army ID" });
        }

        var army = _repo.GetArmy(guid);
        if (army == null)
        {
            if (guid == 1)
            {
                var defaultArmy = _repo.GetArmy(59331);
                if (defaultArmy != null)
                {
                    return defaultArmy;
                }
            }

            return NotFound(new { error = "Army not found" });
        }

        return army;
    }

    [Route("api/v3/armies")]
    [HttpPost]
    public object CreateArmy([FromQuery(Name = "character_id")] string? characterId, [FromBody] CreateArmyReq req)
    {
        ulong commanderGuid = 9168405683928077054;
        if (!string.IsNullOrEmpty(characterId) && ulong.TryParse(characterId, out var parsedGuid))
        {
            commanderGuid = parsedGuid;
        }

        string commanderName = "Commander";
        if (_chars != null && commanderGuid != 9168405683928077054)
        {
            var charData = _chars.GetCharacter(commanderGuid);
            if (charData?.Name != null)
            {
                commanderName = charData.Name;
            }
        }

        var army = _repo.CreateArmy(commanderGuid, commanderName, req);
        return army;
    }

    [Route("api/v3/armies/{armyId}")]
    [HttpPut]
    public object UpdateArmy(string armyId, [FromBody] UpdateArmyReq req)
    {
        if (!ulong.TryParse(armyId, out var guid))
        {
            return BadRequest(new { error = "Invalid army ID" });
        }

        var success = _repo.UpdateArmy(guid, req);
        return success ? new { success = true } : NotFound();
    }

    [Route("api/v3/armies/{armyId}/establish")]
    [HttpPut]
    public object EstablishArmyTag(string armyId, [FromBody] EstablishArmyTagReq req)
    {
        if (!ulong.TryParse(armyId, out var guid))
        {
            return BadRequest(new { error = "Invalid army ID" });
        }

        var success = _repo.EstablishArmyTag(guid, req.Tag);
        return success ? new { success = true } : NotFound();
    }

    [Route("api/v3/armies/{armyId}/disband")]
    [HttpPut]
    public object DisbandArmy(string armyId)
    {
        if (!ulong.TryParse(armyId, out var guid))
        {
            return BadRequest(new { error = "Invalid army ID" });
        }

        var success = _repo.DisbandArmy(guid);
        return success ? new { success = true } : NotFound();
    }

    [Route("api/v3/armies/{armyId}/members")]
    [HttpGet]
    [Produces("application/json")]
    public object GetArmyMembers(string armyId, [FromQuery] int page = 1, [FromQuery] int per_page = 100)
    {
        if (!ulong.TryParse(armyId, out var guid))
        {
            return new PageResults { Page = 1, TotalCount = 0, Results = System.Array.Empty<ArmyMember>() };
        }

        return _repo.GetMembers(guid, page, per_page);
    }

    [Route("api/v3/armies/{armyId}/applications")]
    [HttpGet]
    public object GetArmyMemberApplications(string armyId)
    {
        if (!ulong.TryParse(armyId, out var guid))
        {
            return new List<ArmyApplication>();
        }

        return _repo.GetApplications(guid);
    }

    [Route("api/v3/characters/{characterId}/army_applications")]
    [Route("characters/{characterId}/army_applications")]
    [HttpGet]
    [Produces("application/json")]
    public object GetCharacterArmyApplications(string characterId)
    {
        if (string.IsNullOrEmpty(characterId) || characterId.Equals("nil", System.StringComparison.OrdinalIgnoreCase) || !ulong.TryParse(characterId, out var guid))
        {
            return System.Array.Empty<ArmyApplication>();
        }

        return _repo.GetCharacterApplications(guid);
    }

    [Route("api/v3/characters/{characterId}/army_invites")]
    [Route("characters/{characterId}/army_invites")]
    [HttpGet]
    [Produces("application/json")]
    public object GetCharacterArmyInvites(string characterId)
    {
        if (string.IsNullOrEmpty(characterId) || characterId.Equals("nil", System.StringComparison.OrdinalIgnoreCase) || !ulong.TryParse(characterId, out var guid))
        {
            return System.Array.Empty<ArmyApplication>();
        }

        return _repo.GetCharacterInvites(guid);
    }

    [Route("api/v3/armies/{armyId}/ranks")]
    [Route("api/v3/armies/{armyId}/members/ranks")]
    [HttpGet]
    public object GetArmyRanks(string armyId)
    {
        if (!ulong.TryParse(armyId, out var guid))
        {
            return new List<ArmyRank>();
        }

        return _repo.GetRanks(guid);
    }

    [Route("api/v3/armies/{armyId}/ranks/{rankId}")]
    [HttpGet]
    public object GetArmyRankAccess(string armyId, string rankId)
    {
        if (!ulong.TryParse(armyId, out var guid) || !uint.TryParse(rankId, out var rId))
        {
            return NotFound(new { error = "Invalid ID" });
        }

        var rank = _repo.GetRank(guid, rId);
        if (rank == null)
        {
            return NotFound(new { error = "Rank not found" });
        }

        return rank;
    }

    [Route("api/v3/armies/{armyId}/ranks")]
    [HttpPost]
    public object CreateRank(string armyId, [FromBody] ArmyRank rank)
    {
        if (!ulong.TryParse(armyId, out var guid))
        {
            return BadRequest(new { error = "Invalid army ID" });
        }

        var created = _repo.AddRank(guid, rank);
        return created;
    }

    [Route("api/v3/armies/{armyId}/ranks/{rankId}")]
    [HttpDelete]
    public object DeleteRank(string armyId, string rankId)
    {
        if (!ulong.TryParse(armyId, out var guid) || !uint.TryParse(rankId, out var rId))
        {
            return BadRequest(new { error = "Invalid ID" });
        }

        var success = _repo.DeleteRank(guid, rId);
        return success ? new { success = true } : NotFound();
    }

    [Route("api/v3/armies/{armyId}/ranks/batch")]
    [HttpPut]
    public object BatchUpdateRanks(string armyId, [FromBody] BatchRanksReq req)
    {
        if (!ulong.TryParse(armyId, out var guid))
        {
            return BadRequest(new { error = "Invalid army ID" });
        }

        var success = _repo.UpdateRanks(guid, req.Ranks);
        return success ? new { success = true } : NotFound();
    }

    [Route("api/v3/armies/{armyId}/members/{characterGuid}/rank")]
    [HttpPut]
    public object UpdateMemberRank(string armyId, string characterGuid, [FromBody] MemberRankUpdate req)
    {
        if (!ulong.TryParse(armyId, out var aGuid) || !ulong.TryParse(characterGuid, out var cGuid))
        {
            return BadRequest(new { error = "Invalid ID" });
        }

        var success = _repo.UpdateMemberRank(aGuid, cGuid, req.ArmyRankId);
        return success ? new { success = true } : NotFound();
    }

    [Route("api/v3/armies/{armyId}/members/{characterGuid}/public_note")]
    [HttpPut]
    public object UpdateMemberPublicNote(string armyId, string characterGuid, [FromBody] PublicNoteReq req)
    {
        if (!ulong.TryParse(armyId, out var aGuid) || !ulong.TryParse(characterGuid, out var cGuid))
        {
            return BadRequest(new { error = "Invalid ID" });
        }

        var success = _repo.UpdateMemberPublicNote(aGuid, cGuid, req.PublicNote);
        return success ? new { success = true } : NotFound();
    }

    [Route("api/v3/armies/{armyId}/members/{characterGuid}/kick")]
    [HttpPut]
    public object KickMember(string armyId, string characterGuid)
    {
        if (!ulong.TryParse(armyId, out var aGuid) || !ulong.TryParse(characterGuid, out var cGuid))
        {
            return BadRequest(new { error = "Invalid ID" });
        }

        var success = _repo.KickMember(aGuid, cGuid);
        return success ? new { success = true } : NotFound();
    }

    [Route("api/v3/armies/{armyId}/apply")]
    [HttpPost]
    public object ApplyToArmy(string armyId, [FromBody] ApplyToArmyReq req)
    {
        if (!ulong.TryParse(armyId, out var guid))
        {
            return BadRequest(new { error = "Invalid army ID" });
        }

        var success = _repo.ApplyToArmy(guid, req.CharacterGuid, req.CharacterName, req.Message);
        return success ? new { success = true } : NotFound();
    }

    [Route("api/v3/armies/{armyId}/invite")]
    [HttpPost]
    public object InviteToArmy(string armyId, [FromBody] InviteToArmyReq req)
    {
        if (!ulong.TryParse(armyId, out var guid))
        {
            return BadRequest(new { error = "Invalid army ID" });
        }

        var success = _repo.InviteToArmy(guid, req.InviterGuid, req.CharacterName, req.Message);
        return success ? new { success = true } : NotFound();
    }

    [Route("api/v3/armies/{armyId}/applications/{applicationId}/approve")]
    [HttpPost]
    public object ApproveApplication(string armyId, string applicationId)
    {
        if (!ulong.TryParse(armyId, out var guid) || !uint.TryParse(applicationId, out var aId))
        {
            return BadRequest(new { error = "Invalid ID" });
        }

        var success = _repo.ApproveApplication(guid, aId);
        return success ? new { success = true } : NotFound();
    }

    [Route("api/v3/armies/{armyId}/applications/{applicationId}/reject")]
    [HttpPost]
    public object RejectApplication(string armyId, string applicationId)
    {
        if (!ulong.TryParse(armyId, out var guid) || !uint.TryParse(applicationId, out var aId))
        {
            return BadRequest(new { error = "Invalid ID" });
        }

        var success = _repo.RejectApplication(guid, aId);
        return success ? new { success = true } : NotFound();
    }

    [Route("api/v3/armies/{armyId}/step_down")]
    [HttpPost]
    public object StepDown(string armyId, [FromQuery(Name = "character_id")] string? characterId, [FromBody] StepDownReq req)
    {
        if (!ulong.TryParse(armyId, out var guid))
        {
            return BadRequest(new { error = "Invalid army ID" });
        }

        ulong commanderGuid = 9168405683928077054;
        if (!string.IsNullOrEmpty(characterId) && ulong.TryParse(characterId, out var parsedGuid))
        {
            commanderGuid = parsedGuid;
        }

        var success = _repo.StepDown(guid, commanderGuid, req.NewCommanderName);
        return success ? new { success = true } : BadRequest(new { error = "Failed to step down" });
    }

    [Route("api/v3/armies/{armyId}/members/{characterId}/rank")]
    [HttpGet]
    public object GetMemberRank(string armyId, string characterId)
    {
        return new { rank = 0 };
    }
}