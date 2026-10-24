#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;
using AeroMessages.GSS.Generic;
using GameServer.Entities.Deployable;
using GameServer.Enums;
using GameServer.Systems.Encounters.Encounters;
using Serilog;
using Shared.Common.Economy;

namespace GameServer.Systems.Missions;

/// <summary>
/// Round 9 (2026-09-29): ARES Job board, protocol recovered from FirefallClient.exe (prod-1962):
/// <list type="bullet">
/// <item>Board contents arrive as <c>EncounterToUIMessage</c> with header <c>ENC_MENU_ARC_JOB_BOARD</c>
/// (dispatcher 0xecc9c0 routes every "ENC_MENU_ARC_*" header to the arc job manager, parser 0xd27620):
/// JSON <c>{"&lt;board_id&gt;":[{"arc":N,"completed":N,"pr":bool,"rep":bool},...]}</c>; the client then fires
/// ON_ARC_JOB_LIST_UPDATED {board_id} and JobBoard.lua reads Game.GetArcJobs(board_id).</item>
/// <item>Accepting sends <c>UIToEncounterMessage</c> "StartArc" with <c>{arc: %u, board: %u}</c> (0xd287c2).</item>
/// <item>The server answers <c>ENC_MENU_ARC_ACKNOWLEDGE</c> <c>{"status":bool,"info":"...","arc":N}</c>
/// (fires ON_ARC_ACKNOWLEDGE {arc_id, status, delay}).</item>
/// </list>
/// Arcs and boards: SDB dbencounterdata::Arcs (name, description, level band in the "faction" column) and
/// ArcJobBoards (one board per hub). The arcs' own server scripts are lost, so an accepted job runs as one of the
/// retail open-world encounters near the player; finishing it marks the arc completed and feeds "Complete X ARES
/// jobs" bounties.
/// </summary>
public static class ArcJobService
{
    private static readonly ILogger Logger = Log.ForContext(typeof(ArcJobService));

    public sealed record ArcJob(uint Id, uint Zone, uint MinLevel, uint MaxLevel, string Name);

    /// <summary>Outpost id (CustomData/outpost.json) → ArcJobBoards id with the same hub name.</summary>
    public static readonly IReadOnlyDictionary<uint, uint> BoardByOutpost = new Dictionary<uint, uint>
    {
        [23] = 10001, [30] = 10004, [18] = 10005, [33] = 10006, [22] = 10007, [39] = 10008, [36] = 10009, [27] = 10010,
        [21] = 10034, [59] = 10019, [55] = 10025, [65] = 10024, [66] = 10023, [72] = 10027, [83] = 10028, [75] = 10029,
        [85] = 10030, [73] = 10031, [76] = 10032,
    };

    public const int JobsPerBoard = 8;

    private static IReadOnlyList<ArcJob>? _jobs;
    private readonly record struct ActiveJob(uint Arc, uint Board, ulong EncounterId);
    private static readonly ConcurrentDictionary<ulong, ActiveJob> ActiveJobs = new();
    private const float BoardUseRange = 8f;

    public static IReadOnlyList<ArcJob> Jobs => _jobs ??= Load();

    private static IReadOnlyList<ArcJob> Load()
    {
        foreach (var dir in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var d = new DirectoryInfo(dir);
            while (d != null)
            {
                foreach (var p in new[] { Path.Combine(d.FullName, "StaticDB", "CustomData", "arc_jobs.json"), Path.Combine(d.FullName, "UdpHosts", "GameServer", "StaticDB", "CustomData", "arc_jobs.json") })
                {
                    if (File.Exists(p))
                    {
                        return JsonSerializer.Deserialize<List<ArcJob>>(File.ReadAllText(p)) ?? [];
                    }
                }

                d = d.Parent;
            }
        }

        Logger.Warning("arc_jobs.json not found; ARES job boards will be empty");
        return [];
    }

    /// <summary>Board of the hub nearest to <paramref name="position"/> in the shard's zone.</summary>
    public static uint BoardFor(IShard shard, Vector3 position)
    {
        if (shard.Outposts == null || !shard.Outposts.TryGetValue(shard.ZoneId, out var outposts))
        {
            return 10001;
        }

        var best = outposts.Where(o => BoardByOutpost.ContainsKey(o.Key))
            .OrderBy(o => Vector3.DistanceSquared(o.Value.Position, position)).Select(o => o.Key).FirstOrDefault();
        return best != 0 ? BoardByOutpost[best] : 10001;
    }

    /// <summary>Jobs a board offers today to a character of <paramref name="level"/> in <paramref name="zone"/>.</summary>
    public static List<ArcJob> Offers(uint zone, uint board, uint level, DateTime utcNow)
    {
        var pool = Jobs.Where(j => j.Zone == zone).ToList();
        var fitting = pool.Where(j => level + 3 >= j.MinLevel && level <= j.MaxLevel + 3).ToList();
        if (fitting.Count < 3)
        {
            fitting = pool;
        }

        var rng = new Random(unchecked((int)(board * 31 + (uint)utcNow.Date.Subtract(new DateTime(2000, 1, 1)).TotalDays)));
        return fitting.OrderBy(_ => rng.Next()).Take(JobsPerBoard).ToList();
    }

    public static string BoardJson(uint board, IEnumerable<ArcJob> jobs, ulong characterId)
    {
        var entry = EconomyLedger.Get(characterId);
        var list = jobs.Select((j, i) => new
        {
            arc = j.Id,
            completed = entry.AchievementCounters.GetValueOrDefault("arc:" + j.Id),
            pr = i == 0,
            rep = true,
        });
        return JsonSerializer.Serialize(new Dictionary<string, object> { [board.ToString(System.Globalization.CultureInfo.InvariantCulture)] = list });
    }

    /// <summary>Terminal authorized: sends the board list (ENC_MENU_ARC_JOB_BOARD).</summary>
    public static void SendBoard(INetworkPlayer player, IShard shard, ulong terminalEntityId, Vector3 terminalPosition)
    {
        if (player?.CharacterEntity == null)
        {
            return;
        }

        uint board = BoardFor(shard, terminalPosition);
        var offers = Offers(shard.ZoneId, board, player.CharacterEntity.CurrentLevel, DateTime.UtcNow);
        Send(player, terminalEntityId, "ENC_MENU_ARC_JOB_BOARD", BoardJson(board, offers, player.CharacterId));
    }

    private static readonly Regex StartArcRegex = new(@"arc\W*(\d+)\W+board\W*(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>UIToEncounterMessage from the client; handles "StartArc" / "CancelArc".</summary>
    public static bool HandleUiMessage(INetworkPlayer player, IShard shard, string key1, string key2, string json)
    {
        string all = $"{key1} {key2}";
        var m = StartArcRegex.Match(json ?? string.Empty);
        if (all.Contains("StartArc", StringComparison.OrdinalIgnoreCase) && m.Success
            && uint.TryParse(m.Groups[1].Value, out var arcId)
            && uint.TryParse(m.Groups[2].Value, out var boardId))
        {
            StartArc(player, shard, arcId, boardId);
            return true;
        }

        if (all.Contains("CancelArc", StringComparison.OrdinalIgnoreCase))
        {
            if (player != null && ActiveJobs.TryGetValue(player.CharacterId, out var active))
            {
                if (shard?.Encounters?.TryGetValue(active.EncounterId, out var encounter) == true
                    && encounter is DynamicAmbushEncounter ambush)
                {
                    ambush.OnFailure();
                }

                RemoveActiveJob(player.CharacterId, active);
            }

            return true;
        }

        return false;
    }

    public static bool StartArc(INetworkPlayer player, IShard shard, uint arcId, uint board)
    {
        var character = player?.CharacterEntity;
        var job = Jobs.FirstOrDefault(j => j.Id == arcId);
        if (character == null || shard == null || job == null || shard.EncounterMan == null
            || !ReferenceEquals(player!.AssignedShard, shard)
            || !HasLocalBoardAccess(character, shard, board)
            || job.Zone != shard.ZoneId
            || !Offers(shard.ZoneId, board, character.CurrentLevel, DateTime.UtcNow).Any(j => j.Id == arcId))
        {
            Send(player!, 0, "ENC_MENU_ARC_ACKNOWLEDGE", JsonSerializer.Serialize(new { status = false, info = "Job unavailable at this board.", arc = arcId }));
            return false;
        }

        var templates = AmbientEncounterCatalog.All.Where(c => !c.Seasonal).ToArray();
        var template = templates[(int)(arcId % (uint)templates.Length)];
        var config = new DynamicAmbushConfig
        {
            Type = template.Type, Name = template.Name, Keyword = template.Keyword, MonsterTypeIds = template.MonsterTypeIds,
            RewardXp = template.RewardXp * 2, RewardCrystite = template.RewardCrystite * 2, LifetimeSeconds = 900,
            ProtectMonsterId = template.ProtectMonsterId, ArcId = arcId,
        };
        var p = character.Position;
        double a = (arcId * 2.399) % (Math.PI * 2);
        var pos = p + new Vector3((float)Math.Cos(a) * 80f, (float)Math.Sin(a) * 80f, 0f);
        var ground = shard.Physics?.GetGroundHeight(pos);
        if (ground.HasValue)
        {
            pos.Z = ground.Value + 0.5f;
        }

        var guid = shard.GetNextGuid((byte)AeroMessages.Common.Controller.Encounter);
        var active = new ActiveJob(arcId, board, guid);
        if (!ActiveJobs.TryAdd(player.CharacterId, active))
        {
            Send(player, 0, "ENC_MENU_ARC_ACKNOWLEDGE", JsonSerializer.Serialize(new { status = false, info = "Finish or cancel your current job first.", arc = arcId }));
            return false;
        }

        try
        {
            var enc = new DynamicAmbushEncounter(shard, guid, [player], pos, config);
            shard.EncounterMan.Add(guid, enc);
        }
        catch
        {
            RemoveActiveJob(player.CharacterId, active);
            throw;
        }
        Send(player, 0, "ENC_MENU_ARC_ACKNOWLEDGE", JsonSerializer.Serialize(new { status = true, info = string.Empty, arc = arcId }));
        player.SendChat($"[ARES] Job accepted: {job.Name}. Target marked {Vector3.Distance(p, pos):F0} m away.", ChatChannel.SinMessenger);
        Logger.Information("ARES job {Arc} started for 0x{Char:X} ({Encounter})", arcId, player.CharacterId, config.Name);
        return true;
    }

    /// <summary>The job's encounter was won.</summary>
    public static void OnJobCompleted(INetworkPlayer player, IShard shard, uint arcId, ulong encounterId)
    {
        if (player == null)
        {
            return;
        }

        if (!ActiveJobs.TryGetValue(player.CharacterId, out var active)
            || active.Arc != arcId || active.EncounterId != encounterId
            || !RemoveActiveJob(player.CharacterId, active))
        {
            return;
        }

        EconomyLedger.Update(player.CharacterId, e => e.AchievementCounters["arc:" + arcId] = e.AchievementCounters.GetValueOrDefault("arc:" + arcId) + 1);
        shard.Missions?.OnEncounterCompleted(player, "ares job", "featured ares job", "ares jobs", "ares assistance");
        player.SendChat("[ARES] Job complete. Well done, pilot.", ChatChannel.SinMessenger);
    }

    public static uint? ActiveArc(ulong characterId) => ActiveJobs.TryGetValue(characterId, out var j) ? j.Arc : null;

    public static bool IsActiveEncounter(ulong characterId, uint arcId, ulong encounterId)
        => ActiveJobs.TryGetValue(characterId, out var active) && active.Arc == arcId && active.EncounterId == encounterId;

    public static void OnJobFailed(ulong characterId, uint arcId, ulong encounterId)
    {
        if (ActiveJobs.TryGetValue(characterId, out var active) && active.Arc == arcId && active.EncounterId == encounterId)
        {
            RemoveActiveJob(characterId, active);
        }
    }

    private static bool RemoveActiveJob(ulong characterId, ActiveJob active)
        => ((ICollection<KeyValuePair<ulong, ActiveJob>>)ActiveJobs).Remove(new KeyValuePair<ulong, ActiveJob>(characterId, active));

    private static bool HasLocalBoardAccess(Entities.Character.CharacterEntity character, IShard shard, uint board)
    {
        var terminal = character.AuthorizedTerminal;
        if (terminal.TerminalType != 15
            || (!shard.Entities.TryGetValue(terminal.TerminalEntityId, out var entity)
                && !shard.Entities.TryGetValue(terminal.TerminalEntityId & 0xffffffffffffff00, out entity))
            || entity is not DeployableEntity deployable
            || !IsJobBoardDeployable(deployable.Type)
            || BoardFor(shard, deployable.Position) != board)
        {
            return false;
        }

        return Vector3.DistanceSquared(character.Position, deployable.Position) <= BoardUseRange * BoardUseRange;
    }

    /// <summary>Job board deployables (EndInteractionCommand: 3046, 2243, 2245, 2137, 2758-2776).</summary>
    public static bool IsJobBoardDeployable(uint type) => type is 3046 or 2243 or 2245 or 2137 || (type >= 2758 && type <= 2776);

    /// <summary>
    /// Round 10: ENC_JOB_PROVIDERS (dispatcher 0xecc9c0 → parser 0xd27d80, fires ON_QUEST_GIVERS_AVAILABLE):
    /// {"added":[{"guid":N,"jobBoardId":N,"location":{"x":f,"y":f,"z":f}}],"removed":[N,...]}. Location key names are
    /// not in the binary (read positionally as three floats); x/y/z is assumed.
    /// </summary>
    public static string ProvidersJson(IEnumerable<(ulong Guid, uint Board, Vector3 Pos)> boards)
        => JsonSerializer.Serialize(new
        {
            added = boards.Select(b => new { guid = b.Guid, jobBoardId = b.Board, location = new { x = b.Pos.X, y = b.Pos.Y, z = b.Pos.Z } }).ToArray(),
            removed = Array.Empty<ulong>(),
        });

    /// <summary>Tells a player where the job boards of the shard are.</summary>
    public static void SendProviders(INetworkPlayer player, IShard shard)
    {
        var boards = shard.Entities.Values.OfType<Entities.Deployable.DeployableEntity>()
            .Where(d => IsJobBoardDeployable(d.Type))
            .Select(d => (d.AeroEntityId.Backing, BoardFor(shard, d.Position), d.Position)).ToList();
        if (boards.Count > 0)
        {
            Send(player, 0, "ENC_JOB_PROVIDERS", ProvidersJson(boards));
        }
    }

    private static void Send(INetworkPlayer player, ulong encounterId, string header, string json)
    {
        if (player?.NetChannels == null || player.CharacterEntity == null || !player.NetChannels.TryGetValue(ChannelType.ReliableGss, out var channel))
        {
            return;
        }

        channel.SendMessage(new EncounterToUIMessage { EncounterId = new AeroMessages.Common.EntityId { Backing = encounterId }, Header = header, JSON = json }, player.CharacterEntity.EntityId);
    }
}
