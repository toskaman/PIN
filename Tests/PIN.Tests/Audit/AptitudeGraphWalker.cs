using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GameServer.StaticDB;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.Custom;
using PIN.Tests.TestHelpers;

namespace PIN.Tests.Audit;

/// <summary>
/// Statically walks the full aptitude graph reachable from an ability (chains, sub-chains, called abilities,
/// status effects and their apply/remove/update/duration chains, projectile ammo abilities, deployable abilities)
/// using the real server <see cref="Factory"/>, so that anything the live server would choke on is surfaced.
/// </summary>
public sealed class AptitudeGraphWalker
{
    private static readonly string[] AbilityProps = ["AbilityId", "LandedAbility", "CompletedAbility", "DeathAbility"];
    private static readonly string[] ChainProps = ["Chain", "IfChain", "ThenChain", "ElseChain", "PreApplyChain", "AndChain", "NegateChain", "OrChain", "AChain", "BChain", "BodyChain", "ConditionChain"];
    private static readonly string[] EffectProps = ["EffectId", "SelfEffectId"];

    private readonly Factory _factory;
    private readonly Dictionary<uint, List<(uint CmdId, uint Subtype, ICommand? Cmd, string? Error)>> _chainCache = new();

    public AptitudeGraphWalker()
    {
        var shard = new FakeShard();
        _factory = shard.Abilities.Factory;
    }

    public sealed class Report
    {
        public HashSet<uint> Abilities { get; } = new();
        public HashSet<uint> Chains { get; } = new();
        public HashSet<uint> Effects { get; } = new();
        public Dictionary<string, int> Implemented { get; } = new();
        public Dictionary<string, int> Placeholders { get; } = new();
        public Dictionary<string, int> ClientOnly { get; } = new();
        public List<string> Errors { get; } = new();
        public HashSet<uint> AmmoAbilities { get; } = new();
        public HashSet<uint> DeployableAbilities { get; } = new();
        public HashSet<uint> Deployables { get; } = new();
        public HashSet<uint> Ammo { get; } = new();

        public bool IsClean => Errors.Count == 0 && Placeholders.Count == 0;
    }

    public Report WalkAbility(uint abilityId, bool followProjectiles = true, bool followDeployables = true)
    {
        var r = new Report();
        VisitAbility(abilityId, r, followProjectiles, followDeployables);
        return r;
    }

    public Report WalkEffect(uint effectId)
    {
        var r = new Report();
        VisitEffect(effectId, r, true, true);
        return r;
    }

    private void VisitAbility(uint id, Report r, bool proj, bool dep)
    {
        if (id == 0 || !r.Abilities.Add(id))
        {
            return;
        }

        var data = SDBInterface.GetAbilityData(id);
        if (data == null)
        {
            r.Errors.Add($"ability {id}: no apt::AbilityData row (HandleActivateAbility silently does nothing)");
            return;
        }

        if (data.Chain == 0)
        {
            return;
        }

        VisitChain(data.Chain, r, proj, dep);
    }

    private void VisitEffect(uint id, Report r, bool proj, bool dep)
    {
        if (id == 0 || !r.Effects.Add(id))
        {
            return;
        }

        var data = SDBInterface.GetStatusEffectData(id);
        if (data == null)
        {
            r.Errors.Add($"effect {id}: no apt::StatusEffectData row (Factory.LoadEffect throws NullReferenceException)");
            return;
        }

        VisitChain(data.ApplyChain, r, proj, dep);
        VisitChain(data.RemoveChain, r, proj, dep);
        VisitChain(data.UpdateChain, r, proj, dep);
        VisitChain(data.DurationChain, r, proj, dep);
    }

    public List<(uint CmdId, uint Subtype, ICommand? Cmd, string? Error)> LoadChainCommands(uint chainId)
    {
        if (_chainCache.TryGetValue(chainId, out var cached))
        {
            return cached;
        }

        var list = new List<(uint, uint, ICommand?, string?)>();
        uint next = chainId;
        int guard = 0;
        while (next != 0 && guard++ < 500)
        {
            var baseDef = SDBInterface.GetBaseCommandDef(next);
            if (baseDef == null)
            {
                list.Add((next, 0, null, $"chain {chainId}: BaseCommandDef {next} missing (Factory.LoadChain throws)"));
                break;
            }

            ICommand? cmd = null;
            string? err = null;
            try
            {
                cmd = _factory.LoadCommand(baseDef.Id, baseDef.Subtype);
            }
            catch (Exception ex)
            {
                err = $"chain {chainId}: command {baseDef.Id} ({(CommandType)baseDef.Subtype}) failed to load: {ex.GetType().Name} {ex.Message.Split('\n')[0]}";
            }

            list.Add((baseDef.Id, baseDef.Subtype, cmd, err));
            next = baseDef.Next;
        }

        _chainCache[chainId] = list;
        return list;
    }

    private void VisitChain(uint chainId, Report r, bool proj, bool dep)
    {
        if (chainId == 0 || !r.Chains.Add(chainId))
        {
            return;
        }

        foreach (var (cmdId, subtype, cmd, err) in LoadChainCommands(chainId))
        {
            var typeName = ((CommandType)subtype).ToString();
            if (err != null)
            {
                r.Errors.Add(err);
                continue;
            }

            if (cmd is CustomPlaceholderCommand)
            {
                Inc(r.Placeholders, typeName);
                continue;
            }

            if (cmd is CustomNOOPCommand)
            {
                Inc(r.ClientOnly, typeName);
                continue;
            }

            Inc(r.Implemented, typeName);
            var def = GetDef(cmd!);
            if (def == null)
            {
                continue;
            }

            foreach (var p in AbilityProps)
            {
                var v = GetU(def, p);
                if (v != 0)
                {
                    VisitAbility(v, r, proj, dep);
                }
            }

            foreach (var p in ChainProps)
            {
                var v = GetU(def, p);
                if (v != 0)
                {
                    VisitChain(v, r, proj, dep);
                }
            }

            foreach (var p in EffectProps)
            {
                var v = GetU(def, p);
                if (v != 0)
                {
                    VisitEffect(v, r, proj, dep);
                }
            }

            if (proj)
            {
                var ammoId = GetU(def, "Ammotype");
                if (ammoId != 0)
                {
                    r.Ammo.Add(ammoId);
                    var ammo = SDBInterface.GetAmmo(ammoId);
                    if (ammo == null)
                    {
                        r.Errors.Add($"command {cmdId} ({typeName}): ammo {ammoId} missing");
                    }
                    else
                    {
                        foreach (var a in new[] { ammo.AbilityId, ammo.TouchAbilityId, ammo.AirburstAbilityId, ammo.PeriodAbilityId })
                        {
                            if (a != 0)
                            {
                                r.AmmoAbilities.Add(a);
                                VisitAbility(a, r, proj, dep);
                            }
                        }
                    }
                }
            }

            if (dep)
            {
                var depId = GetU(def, "DeployableType");
                if (depId == 0)
                {
                    depId = GetU(def, "DeployableTypeId");
                }

                if (depId != 0 && r.Deployables.Add(depId))
                {
                    var d = SDBInterface.GetDeployable(depId);
                    if (d == null)
                    {
                        r.Errors.Add($"command {cmdId} ({typeName}): deployable {depId} missing");
                    }
                    else
                    {
                        foreach (var a in new[] { d.SpawnAbilityid, d.ConstructedAbilityid, d.PoweredOnAbility, d.PoweredOffAbility, d.DeathAbilityid, d.HitAbilityid, d.InteractAbilityid, d.InteractCompletedAbilityid })
                        {
                            if (a != 0)
                            {
                                r.DeployableAbilities.Add(a);
                                VisitAbility(a, r, proj, dep);
                            }
                        }
                    }
                }
            }
        }
    }

    private static void Inc(Dictionary<string, int> d, string k) => d[k] = d.GetValueOrDefault(k) + 1;

    public static object? GetDef(ICommand cmd)
    {
        for (var t = cmd.GetType(); t != null && t != typeof(object); t = t.BaseType)
        {
            foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly))
            {
                if (f.FieldType.Name.EndsWith("Def", StringComparison.Ordinal) || f.FieldType.Name.EndsWith("CommandDef", StringComparison.Ordinal))
                {
                    return f.GetValue(cmd);
                }
            }
        }

        return null;
    }

    public static uint GetU(object def, string prop)
    {
        var p = def.GetType().GetProperty(prop);
        if (p == null)
        {
            return 0;
        }

        var v = p.GetValue(def);
        try
        {
            return v == null ? 0 : Convert.ToUInt32(v);
        }
        catch
        {
            return 0;
        }
    }
}
