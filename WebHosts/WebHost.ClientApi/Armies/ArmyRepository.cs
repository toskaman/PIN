#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Serilog;
using WebHost.ClientApi.Armies.Models;

namespace WebHost.ClientApi.Armies;

public class ArmyRepository : IArmyRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly object FileLock = new();

    private readonly ConcurrentDictionary<ulong, ArmyState> _armies = new();
    private readonly string _storagePath;
    private readonly ILogger _logger;
    private ulong _nextArmyGuid = 60000;
    private uint _nextRankId = 200000;
    private uint _nextAppId = 300000;

    public ArmyRepository()
    {
        _logger = Log.ForContext<ArmyRepository>();
        var appData = AppDomain.CurrentDomain.BaseDirectory;
        var dir = Path.Combine(appData, "ServerData");
        Directory.CreateDirectory(dir);
        _storagePath = Path.Combine(dir, "armies.json");

        Initialize();
    }

    public ArmyRepository(string storagePath)
    {
        _logger = Log.ForContext<ArmyRepository>();
        _storagePath = storagePath;
        var dir = Path.GetDirectoryName(storagePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        Initialize();
    }

    public PageResults GetArmies(int page, int perPage, string query)
    {
        var list = _armies.Values
            .Where(a => !a.Army.Disbanded.GetValueOrDefault())
            .Where(a => string.IsNullOrWhiteSpace(query) ||
                        a.Army.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        (a.Army.Tag != null && a.Army.Tag.Contains(query, StringComparison.OrdinalIgnoreCase)))
            .Select(a => new ArmyList
            {
                Name = a.Army.Name,
                Commander = a.Officers.FirstOrDefault()?.Name ?? "Unknown",
                Link = $"/armies/{a.Army.ArmyGuid}",
                Personality = a.Army.Personality,
                Playstyle = a.Army.Playstyle,
                IsRecruiting = a.Army.IsRecruiting,
                IsRecruitingStr = a.Army.IsRecruiting ? "Yes" : "No",
                MemberCount = (uint)a.Members.Count,
            })
            .ToList();

        var paged = list
            .Skip(Math.Max(0, (page - 1) * perPage))
            .Take(perPage)
            .ToArray();

        return new PageResults
        {
            Page = (uint)page,
            TotalCount = (uint)list.Count,
            Results = paged,
        };
    }

    public Army? GetArmy(ulong armyGuid)
    {
        if (!_armies.TryGetValue(armyGuid, out var state))
        {
            return null;
        }

        state.Army.MemberCount = (uint)state.Members.Count;
        state.Army.Officers = state.Officers.ToArray();
        return state.Army;
    }

    public Army CreateArmy(ulong commanderGuid, string commanderName, CreateArmyReq req)
    {
        var armyGuid = _nextArmyGuid++;
        var cmdRankId = _nextRankId++;
        var soldierRankId = _nextRankId++;

        var commanderRank = new ArmyRank
        {
            Id = cmdRankId,
            ArmyGuid = armyGuid,
            Name = "Commander",
            IsCommander = true,
            CanInvite = true,
            CanKick = true,
            CanEdit = true,
            CanPromote = true,
            Position = 1,
            IsOfficer = true,
            CanEditMotd = true,
            CanMassEmail = true,
            IsDefault = false,
        };

        var soldierRank = new ArmyRank
        {
            Id = soldierRankId,
            ArmyGuid = armyGuid,
            Name = "Soldier",
            IsCommander = false,
            CanInvite = false,
            CanKick = false,
            CanEdit = false,
            CanPromote = false,
            Position = 2,
            IsOfficer = false,
            CanEditMotd = false,
            CanMassEmail = false,
            IsDefault = true,
        };

        var commanderMember = new ArmyMember
        {
            ArmyGuid = armyGuid,
            CharacterGuid = commanderGuid,
            ArmyRankId = cmdRankId,
            RankName = "Commander",
            RankPosition = 1,
            Name = commanderName,
            IsOnline = true,
            CreatedAt = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            UpdatedAt = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        };

        var army = new Army
        {
            ArmyGuid = armyGuid,
            Name = req.Name,
            Description = req.Description,
            Playstyle = req.Playstyle,
            Personality = req.Personality,
            Region = req.Region,
            Website = req.Website ?? string.Empty,
            Motd = string.Empty,
            IsRecruiting = req.IsRecruiting,
            CommanderGuid = commanderGuid,
            EstablishedAt = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            Tag = string.Empty,
            DefaultRankId = soldierRankId,
            MemberCount = 1,
            Disbanded = false,
        };

        var state = new ArmyState
        {
            Army = army,
            Ranks = [commanderRank, soldierRank],
            Members = [commanderMember],
            Officers = [new Officers { Name = commanderName, RankName = "Commander", IsOnline = true }],
            Applications = [],
        };

        _armies[armyGuid] = state;
        Save();
        return army;
    }

    public bool UpdateArmy(ulong armyGuid, UpdateArmyReq req)
    {
        if (!_armies.TryGetValue(armyGuid, out var state))
        {
            return false;
        }

        if (req.IsRecruiting.HasValue)
        {
            state.Army.IsRecruiting = req.IsRecruiting.Value;
        }

        if (!string.IsNullOrEmpty(req.Playstyle))
        {
            state.Army.Playstyle = req.Playstyle;
        }

        if (!string.IsNullOrEmpty(req.Personality))
        {
            state.Army.Personality = req.Personality;
        }

        if (!string.IsNullOrEmpty(req.Region))
        {
            state.Army.Region = req.Region;
        }

        if (!string.IsNullOrEmpty(req.Motd))
        {
            state.Army.Motd = req.Motd;
        }

        if (!string.IsNullOrEmpty(req.Website))
        {
            state.Army.Website = req.Website;
        }

        if (!string.IsNullOrEmpty(req.Description))
        {
            state.Army.Description = req.Description;
        }

        if (!string.IsNullOrEmpty(req.LoginMessage))
        {
            state.Army.LoginMessage = req.LoginMessage;
        }

        Save();
        return true;
    }

    public bool EstablishArmyTag(ulong armyGuid, string tag)
    {
        if (!_armies.TryGetValue(armyGuid, out var state))
        {
            return false;
        }

        state.Army.Tag = tag;
        Save();
        return true;
    }

    public bool DisbandArmy(ulong armyGuid)
    {
        if (!_armies.TryGetValue(armyGuid, out var state))
        {
            return false;
        }

        state.Army.Disbanded = true;
        Save();
        return true;
    }

    public PageResults GetMembers(ulong armyGuid, int page, int perPage)
    {
        if (!_armies.TryGetValue(armyGuid, out var state))
        {
            return new PageResults { Page = (uint)page, TotalCount = 0, Results = Array.Empty<ArmyMember>() };
        }

        var paged = state.Members
            .Skip(Math.Max(0, (page - 1) * perPage))
            .Take(perPage)
            .ToArray();

        return new PageResults
        {
            Page = (uint)page,
            TotalCount = (uint)state.Members.Count,
            Results = paged,
        };
    }

    public List<ArmyRank> GetRanks(ulong armyGuid)
    {
        if (!_armies.TryGetValue(armyGuid, out var state))
        {
            return [];
        }

        return state.Ranks;
    }

    public ArmyRank? GetRank(ulong armyGuid, uint rankId)
    {
        if (!_armies.TryGetValue(armyGuid, out var state))
        {
            return null;
        }

        return state.Ranks.FirstOrDefault(r => r.Id == rankId);
    }

    public ArmyRank AddRank(ulong armyGuid, ArmyRank rank)
    {
        if (!_armies.TryGetValue(armyGuid, out var state))
        {
            return rank;
        }

        rank.Id = _nextRankId++;
        rank.ArmyGuid = armyGuid;
        state.Ranks.Add(rank);
        Save();
        return rank;
    }

    public bool DeleteRank(ulong armyGuid, uint rankId)
    {
        if (!_armies.TryGetValue(armyGuid, out var state))
        {
            return false;
        }

        var removed = state.Ranks.RemoveAll(r => r.Id == rankId) > 0;
        if (removed)
        {
            Save();
        }

        return removed;
    }

    public bool UpdateRanks(ulong armyGuid, List<ArmyRank> ranks)
    {
        if (!_armies.TryGetValue(armyGuid, out var state))
        {
            return false;
        }

        foreach (var r in ranks)
        {
            var existing = state.Ranks.FirstOrDefault(x => x.Id == r.Id);
            if (existing != null)
            {
                existing.Name = r.Name;
                existing.Position = r.Position;
                existing.CanInvite = r.CanInvite;
                existing.CanKick = r.CanKick;
                existing.CanEdit = r.CanEdit;
                existing.CanPromote = r.CanPromote;
                existing.CanEditMotd = r.CanEditMotd;
                existing.CanMassEmail = r.CanMassEmail;
                existing.IsOfficer = r.IsOfficer;
            }
        }

        Save();
        return true;
    }

    public bool UpdateMemberRank(ulong armyGuid, ulong characterGuid, uint newRankId)
    {
        if (!_armies.TryGetValue(armyGuid, out var state))
        {
            return false;
        }

        var member = state.Members.FirstOrDefault(m => m.CharacterGuid == characterGuid);
        if (member == null)
        {
            return false;
        }

        var rank = state.Ranks.FirstOrDefault(r => r.Id == newRankId);
        if (rank == null)
        {
            return false;
        }

        member.ArmyRankId = newRankId;
        member.RankName = rank.Name;
        member.RankPosition = rank.Position;
        Save();
        return true;
    }

    public bool UpdateMemberPublicNote(ulong armyGuid, ulong characterGuid, string note)
    {
        if (!_armies.TryGetValue(armyGuid, out var state))
        {
            return false;
        }

        var member = state.Members.FirstOrDefault(m => m.CharacterGuid == characterGuid);
        if (member == null)
        {
            return false;
        }

        member.PublicNote = note;
        Save();
        return true;
    }

    public bool KickMember(ulong armyGuid, ulong characterGuid)
    {
        if (!_armies.TryGetValue(armyGuid, out var state))
        {
            return false;
        }

        var removed = state.Members.RemoveAll(m => m.CharacterGuid == characterGuid) > 0;
        state.Officers.RemoveAll(o => o.Name == state.Members.FirstOrDefault(m => m.CharacterGuid == characterGuid)?.Name);
        if (removed)
        {
            Save();
        }

        return removed;
    }

    public List<ArmyApplication> GetApplications(ulong armyGuid)
    {
        if (!_armies.TryGetValue(armyGuid, out var state))
        {
            return [];
        }

        return state.Applications;
    }

    public List<ArmyApplication> GetCharacterApplications(ulong characterGuid)
    {
        var list = new List<ArmyApplication>();
        foreach (var armyState in _armies.Values)
        {
            list.AddRange(armyState.Applications.Where(a => a.CharacterGuid == characterGuid && a.Direction == "apply"));
        }

        return list;
    }

    public List<ArmyApplication> GetCharacterInvites(ulong characterGuid)
    {
        var list = new List<ArmyApplication>();
        foreach (var armyState in _armies.Values)
        {
            list.AddRange(armyState.Applications.Where(a => a.CharacterGuid == characterGuid && a.Direction == "invite"));
        }

        return list;
    }

    public bool ApplyToArmy(ulong armyGuid, ulong characterGuid, string characterName, string message)
    {
        if (!_armies.TryGetValue(armyGuid, out var state))
        {
            return false;
        }

        var app = new ArmyApplication
        {
            Id = _nextAppId++,
            ArmyGuid = armyGuid,
            CharacterGuid = characterGuid,
            Name = characterName,
            Message = message,
            Direction = "apply",
            CreatedAt = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            IsOnline = true,
        };

        state.Applications.Add(app);
        Save();
        return true;
    }

    public bool InviteToArmy(ulong armyGuid, ulong inviterGuid, string characterName, string message)
    {
        if (!_armies.TryGetValue(armyGuid, out var state))
        {
            return false;
        }

        var app = new ArmyApplication
        {
            Id = _nextAppId++,
            ArmyGuid = armyGuid,
            CharacterGuid = inviterGuid,
            Name = characterName,
            Message = message,
            Direction = "invite",
            CreatedAt = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            IsOnline = true,
        };

        state.Applications.Add(app);
        Save();
        return true;
    }

    public bool ApproveApplication(ulong armyGuid, uint applicationId)
    {
        if (!_armies.TryGetValue(armyGuid, out var state))
        {
            return false;
        }

        var app = state.Applications.FirstOrDefault(a => a.Id == applicationId);
        if (app == null)
        {
            return false;
        }

        var defaultRank = state.Ranks.FirstOrDefault(r => r.IsDefault.GetValueOrDefault()) ??
                          state.Ranks.LastOrDefault() ??
                          new ArmyRank { Id = 1, Name = "Soldier", Position = 2 };

        var newMember = new ArmyMember
        {
            ArmyGuid = armyGuid,
            CharacterGuid = app.CharacterGuid,
            ArmyRankId = defaultRank.Id,
            RankName = defaultRank.Name,
            RankPosition = defaultRank.Position,
            Name = app.Name,
            IsOnline = true,
            CreatedAt = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            UpdatedAt = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        };

        state.Members.Add(newMember);
        state.Applications.Remove(app);
        Save();
        return true;
    }

    public bool RejectApplication(ulong armyGuid, uint applicationId)
    {
        if (!_armies.TryGetValue(armyGuid, out var state))
        {
            return false;
        }

        var removed = state.Applications.RemoveAll(a => a.Id == applicationId) > 0;
        if (removed)
        {
            Save();
        }

        return removed;
    }

    public bool LeaveArmy(ulong armyGuid, ulong characterGuid)
    {
        return KickMember(armyGuid, characterGuid);
    }

    public bool StepDown(ulong armyGuid, ulong currentCommanderGuid, string newCommanderName)
    {
        if (!_armies.TryGetValue(armyGuid, out var state))
        {
            return false;
        }

        var targetMember = state.Members.FirstOrDefault(m =>
            string.Equals(m.Name, newCommanderName, StringComparison.OrdinalIgnoreCase));
        if (targetMember == null)
        {
            return false;
        }

        var commanderRank = state.Ranks.FirstOrDefault(r => r.IsCommander.GetValueOrDefault());
        var officerRank = state.Ranks.FirstOrDefault(r => r.IsOfficer.GetValueOrDefault() && !r.IsCommander.GetValueOrDefault()) ??
                          state.Ranks.FirstOrDefault(r => r.Position == 2);

        if (commanderRank != null && officerRank != null)
        {
            var oldCommander = state.Members.FirstOrDefault(m => m.CharacterGuid == currentCommanderGuid);
            if (oldCommander != null)
            {
                oldCommander.ArmyRankId = officerRank.Id;
                oldCommander.RankName = officerRank.Name;
                oldCommander.RankPosition = officerRank.Position;
            }

            targetMember.ArmyRankId = commanderRank.Id;
            targetMember.RankName = commanderRank.Name;
            targetMember.RankPosition = commanderRank.Position;
            state.Army.CommanderGuid = targetMember.CharacterGuid;

            Save();
            return true;
        }

        return false;
    }

    private void Initialize()
    {
        lock (FileLock)
        {
            if (File.Exists(_storagePath))
            {
                Load();
            }

            if (_armies.IsEmpty)
            {
                SeedDefaultArmy();
            }
        }
    }

    private void SeedDefaultArmy()
    {
        ulong defaultGuid = 59331;
        var army = new Army
        {
            ArmyGuid = defaultGuid,
            Name = "ARMY Corp",
            Description = "Description of [ARMY].",
            Playstyle = "pve",
            Personality = "moderate",
            Motd = "Pink Fluffy Unicorns!",
            IsRecruiting = true,
            CommanderGuid = 9168405683928077054,
            EstablishedAt = 1364160283,
            Tag = "ARMY",
            MemberCount = 3,
            Disbanded = false,
        };

        var ranks = new List<ArmyRank>
        {
            new() { Id = 165531, ArmyGuid = defaultGuid, Name = "Commander", IsCommander = true, CanInvite = true, CanKick = true, CanEdit = true, CanPromote = true, Position = 1, IsOfficer = true, CanEditMotd = true },
            new() { Id = 165631, ArmyGuid = defaultGuid, Name = "Officer", IsCommander = false, CanInvite = true, CanKick = true, CanEdit = false, CanPromote = false, Position = 2, IsOfficer = true, CanEditMotd = true },
            new() { Id = 165731, ArmyGuid = defaultGuid, Name = "Soldier", IsCommander = false, CanInvite = false, CanKick = false, CanEdit = false, CanPromote = false, Position = 3, IsOfficer = false, CanEditMotd = false, IsDefault = true },
        };

        var members = new List<ArmyMember>
        {
            new() { ArmyGuid = defaultGuid, CharacterGuid = 9168405683928077054, ArmyRankId = 165531, RankName = "Commander", RankPosition = 1, Name = "Fallback", IsOnline = true, LastZoneId = 448 },
            new() { ArmyGuid = defaultGuid, CharacterGuid = 9162788533740412926, ArmyRankId = 165631, RankName = "Officer", RankPosition = 2, Name = "TestUser1", IsOnline = true, LastZoneId = 448 },
            new() { ArmyGuid = defaultGuid, CharacterGuid = 9153042507174448638, ArmyRankId = 165731, RankName = "Soldier", RankPosition = 3, Name = "TestUser2", IsOnline = false, LastZoneId = 1030 },
        };

        var officers = new List<Officers>
        {
            new() { RankName = "Commander", IsOnline = true, Name = "Fallback" },
            new() { RankName = "Officer", IsOnline = true, Name = "TestUser1" },
        };

        var applications = new List<ArmyApplication>
        {
            new() { Id = 15063821, ArmyGuid = defaultGuid, CharacterGuid = 2329448601048208126, Name = "TestUser10", Direction = "apply", Message = string.Empty, IsOnline = true },
            new() { Id = 12944121, ArmyGuid = defaultGuid, CharacterGuid = 2329448601048208126, Name = "TestUser11", Direction = "invite", Message = "Hello, i would like to join the main army.", IsOnline = true },
        };

        _armies[defaultGuid] = new ArmyState
        {
            Army = army,
            Ranks = ranks,
            Members = members,
            Officers = officers,
            Applications = applications,
        };

        Save();
    }

    private void Load()
    {
        try
        {
            var json = File.ReadAllText(_storagePath);
            var data = JsonSerializer.Deserialize<Dictionary<ulong, ArmyState>>(json);
            if (data != null)
            {
                foreach (var kv in data)
                {
                    _armies[kv.Key] = kv.Value;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "ArmyRepository: failed to load {Path}", _storagePath);
        }
    }

    private void Save()
    {
        try
        {
            lock (FileLock)
            {
                var json = JsonSerializer.Serialize(new Dictionary<ulong, ArmyState>(_armies), JsonOptions);
                File.WriteAllText(_storagePath, json);
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "ArmyRepository: failed to save {Path}", _storagePath);
        }
    }

    public class ArmyState
    {
        public Army Army { get; set; } = new();
        public List<ArmyRank> Ranks { get; set; } = [];
        public List<ArmyMember> Members { get; set; } = [];
        public List<Officers> Officers { get; set; } = [];
        public List<ArmyApplication> Applications { get; set; } = [];
    }
}
