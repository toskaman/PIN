using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using GameServer.Data;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.dbitems;
using GameServer.Systems.Aptitude;
using PIN.Tests.TestHelpers;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Xunit;
using Xunit.Abstractions;

namespace PIN.Tests.Audit;

/// <summary>
/// Runtime audit: executes every in-scope ability (player frame skills + consumables, calldowns, weapons,
/// modules/perks; thumpers excluded) on a real CharacterEntity against a hostile NPC and a friendly player, then
/// ticks the ability system for 12 simulated seconds so apply/update/duration/remove chains all run.
/// Any exception, error log, or unimplemented (placeholder) command hit is recorded.
/// Output: research/audit/RUNTIME_AUDIT.md + runtime_audit.tsv
/// </summary>
[Collection("StaticDB")]
public class RuntimeAbilityAuditTests
{
    private static readonly Dictionary<uint, uint> ClassCertToChassis = new()
    {
        [732] = 76164, [733] = 76133, [734] = 76132, [735] = 75775, [736] = 76337, [737] = 76338,
        [738] = 75774, [739] = 76335, [740] = 76336, [741] = 75772, [742] = 76331, [743] = 76332,
        [744] = 75773, [745] = 76333, [746] = 76334, [748] = 82360, [749] = 82394,
    };

    private readonly ITestOutputHelper _out;

    public RuntimeAbilityAuditTests(ITestOutputHelper output) => _out = output;

    public sealed class CaptureSink : ILogEventSink
    {
        public ConcurrentQueue<LogEvent> Events { get; } = new();

        public void Emit(LogEvent logEvent)
        {
            if (logEvent.Level >= LogEventLevel.Warning)
            {
                Events.Enqueue(logEvent);
            }
        }
    }

    public sealed class RunResult
    {
        public uint AbilityId;
        public string Category = string.Empty;
        public string? Exception;
        public List<string> Errors = new();
        public List<string> Warnings = new();
        public int HostileDamage;
        public int FriendlyHealthDelta;
        public int SelfHealthDelta;
        public int SelfEffects;
        public int HostileEffects;
        public int FriendlyEffects;
        public int Spawned;
        public int StatMods;
        public int Projectiles;
        public Dictionary<string, long> PlaceholdersHit = new();
        public bool Ok => Exception == null && Errors.Count == 0;
    }

    private static ushort _defaultVehicleId;

    /// <summary>A valid vehicle id for simulated vehicle calldown requests (the real client sends the vehicle it chose).</summary>
    public static ushort DefaultVehicleId
    {
        get
        {
            if (_defaultVehicleId == 0)
            {
                var f = typeof(SDBInterface).GetField("_vehicleInfo", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
                var d = (System.Collections.IDictionary)f.GetValue(null)!;
                foreach (var k in d.Keys)
                {
                    try
                    {
                        if (SDBUtils.GetDetailedVehicleInfo((ushort)k) != null)
                        {
                            _defaultVehicleId = (ushort)k;
                            break;
                        }
                    }
                    catch
                    {
                        // try the next one
                    }
                }
            }

            return _defaultVehicleId;
        }
    }

    public static uint FindHostileMonster()
    {
        var monsters = AuditSdb.SdbDict<GameServer.StaticDB.Records.dbcharacter.Monster>("_monster");
        // Prefer a plain Chosen trooper-like monster (faction 7) that has a chassis.
        var chosen = monsters.Values.Where(m => m.FactionId == 7 && m.ChassisId != 0 && AuditSdb.Text(m.LocalizedNameId).Contains("Chosen", StringComparison.OrdinalIgnoreCase) && AuditSdb.Text(m.LocalizedNameId).Contains("Trooper", StringComparison.OrdinalIgnoreCase)).OrderBy(m => m.Id).Select(m => m.Id).FirstOrDefault();
        return chosen != 0 ? chosen : monsters.Values.Where(m => m.FactionId == 7 && m.ChassisId != 0).OrderBy(m => m.Id).Select(m => m.Id).FirstOrDefault();
    }

    /// <summary>Stands in for the client firing queued ability projectiles: they hit the hostile dummy directly.</summary>
    public static int SimulatePendingProjectiles(FakeShard shard, CharacterEntity ch, CharacterEntity hostile)
    {
        int n = 0;
        while (ch.TryConsumeAbilityProjectile(shard.CurrentTime) is { } p)
        {
            n++;
            var ammo = SDBInterface.GetAmmo(p.AmmoType);
            int dmg = (int)MathF.Round(p.Damage);
            if (dmg > 0)
            {
                shard.Damage.ApplyDamage(hostile, dmg, ch);
            }

            if (ammo != null)
            {
                shard.Abilities.HandleProjectileAbility(ch, ammo, ammo.TouchAbilityId, hostile.Position, hostile.EntityId);
                shard.Abilities.HandleProjectileAbility(ch, ammo, ammo.AbilityId, hostile.Position, hostile.EntityId);
            }
        }

        return n;
    }

    public static RunResult RunOne(StaticAbilityAuditTests.Entry entry, uint monsterId, CaptureSink sink)
    {
        var res = new RunResult { AbilityId = entry.AbilityId, Category = entry.Category };
        while (sink.Events.TryDequeue(out _))
        {
        }

        try
        {
            var shard = new FakeShard { CurrentTimeLong = 1_000_000 };
            var chassis = 76164u;
            var item = entry.Items.FirstOrDefault();
            var ri = item != 0 ? SDBInterface.GetRootItem(item) : null;
            if (ri != null && ClassCertToChassis.TryGetValue(ri.ClassCertId, out var c))
            {
                chassis = c;
            }

            var player = new TestPlayer(shard) { PlayerId = 9001, CharacterId = shard.GetNextGuid() };
            var ch = new CharacterEntity(shard, player.CharacterId) { Position = Vector3.Zero, AimDirection = Vector3.UnitX };
            ch.Load(new BasicCharacterData());
            ch.SetLevel(45);
            ch.SetControllingPlayer(player);
            player.CharacterEntity = ch;
            player.Inventory = new CharacterInventory(shard, player, ch);
            var refData = new LoadoutReferenceData { LoadoutId = 1, ChassisId = chassis };
            if (ri != null && ri.Type == 4)
            {
                refData.SlottedItemsPvE[LoadoutSlotType.Ability1] = item;
            }
            else if (ri != null && ri.Type == 1)
            {
                refData.SlottedItemsPvE[LoadoutSlotType.Primary] = item;
            }

            ch.ApplyLoadout(new CharacterLoadout(refData));
            shard.Entities[ch.EntityId] = ch;
            player.Ready();
            ch.EnergyParams = new AeroMessages.GSS.Character.Controller.EnergyParamsData { Max = 1000f, Delay = 0, Recharge = 1000f, Time = 1 };

            var friendPlayer = new TestPlayer(shard) { PlayerId = 9002, CharacterId = shard.GetNextGuid() };
            var friend = new CharacterEntity(shard, friendPlayer.CharacterId) { Position = new Vector3(-4, 0, 0) };
            friend.Load(new BasicCharacterData());
            friend.SetControllingPlayer(friendPlayer);
            friendPlayer.CharacterEntity = friend;
            friendPlayer.Inventory = new CharacterInventory(shard, friendPlayer, friend);
            shard.Entities[friend.EntityId] = friend;
            friendPlayer.Ready();
            friend.SetCurrentHealth(friend.CurrentHealth / 2);

            var hostile = shard.EntityMan.SpawnCharacter(monsterId, new Vector3(8, 0, 0), level: 30);
            ch.SetCurrentHealth(ch.CurrentHealth / 2);

            var ph0 = GameServer.Systems.Aptitude.Commands.Custom.CustomPlaceholderCommand.ExecutionCounts.ToDictionary(k => k.Key, k => k.Value);
            int h0 = hostile.CurrentHealth, f0 = friend.CurrentHealth, s0 = ch.CurrentHealth;
            int e0 = shard.Entities.Count;

            // Stand in for the client: placement requests are sent before the ability activation.
            shard.Abilities.HandleDeployableCalldownRequest(ch.EntityId, new AeroMessages.GSS.Character.Command.DeployableCalldownRequest { DeployableId = item, Position = new Vector3(3, 2, 0), Rotation = Quaternion.Identity });
            shard.Abilities.HandleVehicleCalldownRequest(ch.EntityId, new AeroMessages.GSS.Character.Command.VehicleCalldownRequest { VehicleID = DefaultVehicleId, Position = new Vector3(3, -2, 0), Rotation = Quaternion.Identity });
            shard.Abilities.ExecuteAbility(shard, ch, entry.AbilityId, shard.CurrentTime, new AptitudeTargets(hostile), item);
            res.Projectiles += SimulatePendingProjectiles(shard, ch, hostile);

            int maxSelf = 0, maxHostile = 0, maxFriend = 0;
            for (int t = 0; t < 120; t++)
            {
                shard.CurrentTimeLong += 100;
                shard.Abilities.RunScheduled(shard.CurrentTimeLong); // deployable constructed / powered-on abilities (pass 9)
                foreach (var ent in shard.Entities.Values.ToList())
                {
                    if (ent is IAptitudeTarget at)
                    {
                        shard.Abilities.ProcessTarget(at, shard.CurrentTimeLong);
                    }
                }

                res.Projectiles += SimulatePendingProjectiles(shard, ch, hostile);
                maxSelf = Math.Max(maxSelf, ch.GetActiveEffects().Count(e => e != null));
                maxHostile = Math.Max(maxHostile, hostile.GetActiveEffects().Count(e => e != null));
                maxFriend = Math.Max(maxFriend, friend.GetActiveEffects().Count(e => e != null));
            }

            foreach (var kv in GameServer.Systems.Aptitude.Commands.Custom.CustomPlaceholderCommand.ExecutionCounts)
            {
                var d = kv.Value - ph0.GetValueOrDefault(kv.Key);
                if (d > 0)
                {
                    res.PlaceholdersHit[kv.Key] = d;
                }
            }

            res.HostileDamage = h0 - hostile.CurrentHealth;
            res.FriendlyHealthDelta = friend.CurrentHealth - f0;
            res.SelfHealthDelta = ch.CurrentHealth - s0;
            res.SelfEffects = maxSelf;
            res.HostileEffects = maxHostile;
            res.FriendlyEffects = maxFriend;
            res.Spawned = shard.Entities.Count - e0;
        }
        catch (Exception ex)
        {
            var frames = new System.Diagnostics.StackTrace(ex, true).GetFrames()?.Where(f => f.GetMethod()?.DeclaringType?.Namespace?.StartsWith("GameServer") == true).Take(4).ToList() ?? new();
            var site = frames.FirstOrDefault();
            res.Exception = $"{ex.GetType().Name}: {ex.Message.Split('\n')[0]} [{string.Join(" < ", frames.Skip(1).Select(f => $"{f.GetMethod()?.DeclaringType?.Name}.{f.GetMethod()?.Name}:{f.GetFileLineNumber()}"))}] @ {site?.GetMethod()?.DeclaringType?.Name}.{site?.GetMethod()?.Name}:{site?.GetFileLineNumber()}";
        }

        foreach (var ev in sink.Events)
        {
            var msg = ev.RenderMessage();
            if (ev.Exception != null)
            {
                msg += " EX:" + ev.Exception.GetType().Name + " " + ev.Exception.Message.Split('\n')[0];
            }

            if (ev.Level >= LogEventLevel.Error)
            {
                res.Errors.Add(msg);
            }
            else
            {
                res.Warnings.Add(msg);
            }
        }

        return res;
    }

    [Fact]
    public void Reconstructed_Triggers_Fire()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        var shard = new FakeShard { CurrentTimeLong = 1_000_000 };
        var player = new TestPlayer(shard) { PlayerId = 9001, CharacterId = shard.GetNextGuid() };
        var ch = new CharacterEntity(shard, player.CharacterId);
        ch.Load(new BasicCharacterData());
        ch.SetControllingPlayer(player);
        player.CharacterEntity = ch;
        player.Inventory = new CharacterInventory(shard, player, ch);
        ch.ApplyLoadout(new CharacterLoadout(new LoadoutReferenceData { LoadoutId = 1, ChassisId = 76331 }));
        shard.Entities[ch.EntityId] = ch;
        player.Ready();
        ch.EnergyParams = new AeroMessages.GSS.Character.Controller.EnergyParamsData { Max = 1000f, Delay = 0, Recharge = 1000f, Time = 1 };
        var hostile = shard.EntityMan.SpawnCharacter(FindHostileMonster(), new Vector3(8, 0, 0), level: 30);

        // Mammoth Personal Shield: using an ability shields the Mammoth (effect 3718 via 35579).
        shard.Abilities.ExecuteAbility(shard, ch, 35501, shard.CurrentTime, new AptitudeTargets());
        Assert.Contains(shard.Abilities.GetTriggers(ch.EntityId), t => t.AbilityId == 35579);
        shard.Abilities.ExecuteAbility(shard, ch, 39257, shard.CurrentTime, new AptitudeTargets()); // Afterburner broadcasts ActivateAbilityTrigger
        Assert.Contains(ch.GetActiveEffects(), e => e?.Effect.Id == 3718);

        // Archangel Energy Intakes: dealing damage fires 35862 (effect 4478).
        shard.Abilities.ExecuteAbility(shard, ch, 35861, shard.CurrentTime, new AptitudeTargets());
        shard.Damage.ApplyDamage(hostile, 50, ch, DamageKind.Weapon, false);
        Assert.Contains(ch.GetActiveEffects(), e => e?.Effect.Id == 4478);

        // Passive refresh clears registrations (they are re-registered by the passives themselves).
        shard.Abilities.RefreshPassiveAbilities(ch);
        Assert.DoesNotContain(shard.Abilities.GetTriggers(ch.EntityId), t => t.AbilityId == 35862);
    }

    [Fact]
    public void Runtime_Audit_Frame_Passives()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        var sink = new CaptureSink();
        var prevLogger = Log.Logger;
        Log.Logger = new LoggerConfiguration().MinimumLevel.Warning().WriteTo.Sink(sink).CreateLogger();
        var sb = new StringBuilder();
        sb.AppendLine("# Frame passives runtime check (generated)");
        sb.AppendLine();
        sb.AppendLine("Each player chassis is equipped (hard-coded starter loadout when one exists), spawned, and the ability system ticked: passives are collected and executed through `AbilitySystem.RefreshPassiveAbilities`.");
        sb.AppendLine();
        sb.AppendLine("| Chassis | Passive abilities | Active effects after 3 s | Exceptions | Warnings |");
        sb.AppendLine("|---|---|---|---|---|");
        try
        {
            foreach (var chassis in StaticAbilityAuditTests.PlayerChassis)
            {
                while (sink.Events.TryDequeue(out _))
                {
                }

                string ex = string.Empty;
                int passives = 0, effects = 0;
                try
                {
                    var shard = new FakeShard { CurrentTimeLong = 1_000_000 };
                    var player = new TestPlayer(shard) { PlayerId = 9001, CharacterId = shard.GetNextGuid() };
                    var ch = new CharacterEntity(shard, player.CharacterId);
                    ch.Load(new BasicCharacterData());
                    ch.SetLevel(45);
                    ch.SetControllingPlayer(player);
                    player.CharacterEntity = ch;
                    player.Inventory = new CharacterInventory(shard, player, ch);
                    var hard = HardcodedCharacterData.TempHardcodedLoadouts.FirstOrDefault(l => l.ChassisId == chassis);
                    var refData = new LoadoutReferenceData { LoadoutId = 1, ChassisId = chassis, SlottedItemsPvE = hard?.SlottedItemsPvE != null ? new Dictionary<LoadoutSlotType, uint>(hard.SlottedItemsPvE) : new() };
                    ch.ApplyLoadout(new CharacterLoadout(refData));
                    shard.Entities[ch.EntityId] = ch;
                    player.Ready();
                    passives = AbilitySystem.CollectPassiveAbilities(ch).Count;
                    for (int t = 0; t < 30; t++)
                    {
                        shard.CurrentTimeLong += 100;
                        shard.Abilities.Tick(0.1, shard.CurrentTimeLong, default);
                    }

                    effects = ch.GetActiveEffects().Count(e => e != null);
                }
                catch (Exception e)
                {
                    ex = $"{e.GetType().Name}: {e.Message.Split('\n')[0]}";
                }

                sb.AppendLine($"| {chassis} {AuditSdb.ItemName(chassis)} | {passives} | {effects} | {ex} | {sink.Events.Count(e => e.Level >= LogEventLevel.Warning)} |");
            }
        }
        finally
        {
            Log.Logger = prevLogger;
        }

        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "RUNTIME_PASSIVES.md"), sb.ToString());
        Assert.DoesNotContain("Exception:", sb.ToString());
    }

    [Fact]
    public void Runtime_Audit_All_InScope_Abilities()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        var scope = StaticAbilityAuditTests.CollectScope();
        var walker = new AptitudeGraphWalker();
        var sink = new CaptureSink();
        var prevLogger = Log.Logger;
        Log.Logger = new LoggerConfiguration().MinimumLevel.Warning().WriteTo.Sink(sink).CreateLogger();
        var monster = FindHostileMonster();
        var results = new List<RunResult>();
        try
        {
            foreach (var e in scope.Values.OrderBy(e => e.Category).ThenBy(e => e.AbilityId))
            {
                var rep = walker.WalkAbility(e.AbilityId);
                if (rep.Placeholders.ContainsKey("ResourceNodeBeaconCalldown") || rep.Implemented.ContainsKey("ResourceNodeBeaconCalldown"))
                {
                    continue;
                }

                results.Add(RunOne(e, monster, sink));
            }
        }
        finally
        {
            Log.Logger = prevLogger;
        }

        var sb = new StringBuilder();
        sb.AppendLine("# Runtime ability/item audit (generated)");
        sb.AppendLine();
        sb.AppendLine($"Hostile dummy monster: {monster} '{AuditSdb.Text(SDBInterface.GetMonster(monster)?.LocalizedNameId ?? 0)}'. Each ability executed once then ticked for 12 s.");
        sb.AppendLine();
        sb.AppendLine("| Category | Abilities run | Exceptions | With error logs | Reached an unimplemented cmd | Damaged hostile | Healed friend/self | Applied effects |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|");
        foreach (var g in results.GroupBy(r => r.Category).OrderBy(g => g.Key))
        {
            sb.AppendLine($"| {g.Key} | {g.Count()} | {g.Count(r => r.Exception != null)} | {g.Count(r => r.Errors.Count > 0)} | {g.Count(r => r.PlaceholdersHit.Count > 0)} | {g.Count(r => r.HostileDamage > 0)} | {g.Count(r => r.FriendlyHealthDelta > 0 || r.SelfHealthDelta > 0)} | {g.Count(r => r.SelfEffects + r.HostileEffects + r.FriendlyEffects > 0)} |");
        }

        sb.AppendLine();
        sb.AppendLine("## Unimplemented commands actually reached at runtime (abilities / executions)");
        foreach (var g in results.SelectMany(r => r.PlaceholdersHit.Select(p => (r, p.Key, p.Value))).GroupBy(x => x.Key).OrderByDescending(g => g.Count()))
        {
            sb.AppendLine($"- {g.Key}: {g.Count()} abilities ({g.Count(x => x.r.Category.StartsWith("frame:"))} frame skills), {g.Sum(x => x.Value)} executions");
        }

        sb.AppendLine();
        sb.AppendLine("## Exceptions (grouped by site)");
        foreach (var g in results.Where(r => r.Exception != null).GroupBy(r => r.Exception!.Split(" @ ").Last()).OrderByDescending(g => g.Count()))
        {
            sb.AppendLine($"- **{g.Count()}x** at `{g.Key}` e.g. ability {g.First().AbilityId} ({g.First().Category}): `{g.First().Exception}`");
        }

        sb.AppendLine();
        sb.AppendLine("## Error logs (grouped)");
        foreach (var g in results.SelectMany(r => r.Errors.Select(er => (r, er))).GroupBy(x => System.Text.RegularExpressions.Regex.Replace(x.er, @"\d+", "#")).OrderByDescending(g => g.Count()).Take(60))
        {
            sb.AppendLine($"- **{g.Count()}x** `{g.Key[..Math.Min(200, g.Key.Length)]}` e.g. ability {g.First().r.AbilityId}");
        }

        sb.AppendLine();
        sb.AppendLine("## Warning logs (grouped, top 60)");
        foreach (var g in results.SelectMany(r => r.Warnings.Select(er => (r, er))).GroupBy(x => System.Text.RegularExpressions.Regex.Replace(x.er, @"\d+", "#")).OrderByDescending(g => g.Count()).Take(60))
        {
            sb.AppendLine($"- **{g.Count()}x** `{g.Key[..Math.Min(200, g.Key.Length)]}` e.g. ability {g.First().r.AbilityId}");

            // the distinct raw messages (command / effect ids) behind the group and the abilities that reached them
            foreach (var m in g.GroupBy(x => x.er).OrderByDescending(m => m.Count()).Take(4))
            {
                sb.AppendLine($"  - {m.Count()}x `{m.Key[..Math.Min(200, m.Key.Length)]}` — abilities {string.Join(", ", m.Select(x => x.r.AbilityId).Distinct().Take(6))}");
            }
        }

        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "RUNTIME_AUDIT.md"), sb.ToString());
        var tsv = new StringBuilder("category\tability\tname\texception\terrors\thostile_dmg\tfriend_dhp\tself_dhp\tself_fx\thostile_fx\tfriend_fx\tspawned\tprojectiles\tplaceholders_hit\n");
        foreach (var r in results)
        {
            tsv.AppendLine($"{r.Category}\t{r.AbilityId}\t{AuditSdb.AbilityName(r.AbilityId)}\t{r.Exception}\t{string.Join(" | ", r.Errors.Take(3))}\t{r.HostileDamage}\t{r.FriendlyHealthDelta}\t{r.SelfHealthDelta}\t{r.SelfEffects}\t{r.HostileEffects}\t{r.FriendlyEffects}\t{r.Spawned}\t{r.Projectiles}\t{string.Join(",", r.PlaceholdersHit.Keys)}");
        }

        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "runtime_audit.tsv"), tsv.ToString());
        _out.WriteLine(sb.ToString());
    }
}
