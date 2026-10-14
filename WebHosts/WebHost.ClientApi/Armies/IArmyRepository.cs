#nullable enable
using System.Collections.Generic;
using WebHost.ClientApi.Armies.Models;

namespace WebHost.ClientApi.Armies;

public interface IArmyRepository
{
    PageResults GetArmies(int page, int perPage, string query);

    Army? GetArmy(ulong armyGuid);

    Army CreateArmy(ulong commanderGuid, string commanderName, CreateArmyReq req);

    bool UpdateArmy(ulong armyGuid, UpdateArmyReq req);

    bool EstablishArmyTag(ulong armyGuid, string tag);

    bool DisbandArmy(ulong armyGuid);

    PageResults GetMembers(ulong armyGuid, int page, int perPage);

    List<ArmyRank> GetRanks(ulong armyGuid);

    ArmyRank? GetRank(ulong armyGuid, uint rankId);

    ArmyRank AddRank(ulong armyGuid, ArmyRank rank);

    bool DeleteRank(ulong armyGuid, uint rankId);

    bool UpdateRanks(ulong armyGuid, List<ArmyRank> ranks);

    bool UpdateMemberRank(ulong armyGuid, ulong characterGuid, uint newRankId);

    bool UpdateMemberPublicNote(ulong armyGuid, ulong characterGuid, string note);

    bool KickMember(ulong armyGuid, ulong characterGuid);

    List<ArmyApplication> GetApplications(ulong armyGuid);

    List<ArmyApplication> GetCharacterApplications(ulong characterGuid);

    List<ArmyApplication> GetCharacterInvites(ulong characterGuid);

    bool ApplyToArmy(ulong armyGuid, ulong characterGuid, string characterName, string message);

    bool InviteToArmy(ulong armyGuid, ulong inviterGuid, string characterName, string message);

    bool ApproveApplication(ulong armyGuid, uint applicationId);

    bool RejectApplication(ulong armyGuid, uint applicationId);

    bool LeaveArmy(ulong armyGuid, ulong characterGuid);

    bool StepDown(ulong armyGuid, ulong currentCommanderGuid, string newCommanderName);
}
