using System;
using System.Collections.Generic;
using System.Linq;
using GameServer.StaticDB.Records.apt;
using GameServer.Systems.Aptitude;
using CommandType = GameServer.Systems.Aptitude.CommandType;

#nullable enable

namespace PIN.Tests.Audit;

/// <summary>
/// AUDIT pass 9: reverse aptitude index. For a status effect, finds the abilities whose graphs can apply it, following
/// ImpactApplyEffect / ImpactToggleEffect upwards through effect phases, sub-chains (LogicAndChain, ConditionalBranch …)
/// and Call. Used by the reconstruction tests to name the content that uses a server-only command.
/// </summary>
public sealed class AptitudeReverseIndex
{
    private static readonly string[] ChainProps = ["Chain", "IfChain", "ThenChain", "ElseChain", "PreApplyChain", "AndChain", "NegateChain", "OrChain", "AChain", "BChain", "BodyChain", "ConditionChain"];

    private readonly Dictionary<uint, uint> _prev = new();
    private readonly Dictionary<uint, List<(char Kind, uint Id)>> _owners = new(); // 'A' ability root, 'E' effect phase, 'C' calling command
    private readonly Dictionary<uint, List<uint>> _effectAppliers = new();
    private readonly Dictionary<uint, List<uint>> _abilityCallers = new();

    public AptitudeReverseIndex()
    {
        _ = AuditSdb.Raw;
        var baseDefs = AuditSdb.SdbDict<BaseCommandDef>("_baseCommandDef");
        foreach (var b in baseDefs.Values.Where(b => b.Next != 0))
        {
            _prev.TryAdd(b.Next, b.Id);
        }

        foreach (var a in AuditSdb.SdbDict<AbilityData>("_abilityData").Values)
        {
            Own(a.Chain, 'A', a.Id);
        }

        foreach (var e in AuditSdb.SdbDict<StatusEffectData>("_statusEffectData").Values)
        {
            Own(e.ApplyChain, 'E', e.Id);
            Own(e.RemoveChain, 'E', e.Id);
            Own(e.UpdateChain, 'E', e.Id);
            Own(e.DurationChain, 'E', e.Id);
        }

        var shard = new PIN.Tests.TestHelpers.FakeShard();
        foreach (var b in baseDefs.Values)
        {
            object? def;
            try
            {
                var cmd = shard.Abilities.Factory.LoadCommand(b.Id, b.Subtype);
                def = cmd == null ? null : AptitudeGraphWalker.GetDef(cmd);
            }
            catch (Exception)
            {
                continue;
            }

            if (def == null)
            {
                continue;
            }

            var type = ((CommandType)b.Subtype).ToString();
            foreach (var p in def.GetType().GetProperties())
            {
                if (p.GetValue(def) is not uint u || u == 0)
                {
                    continue;
                }

                if (ChainProps.Contains(p.Name))
                {
                    Own(u, 'C', b.Id);
                }
                else if (p.Name == "EffectId" && (type.Contains("ApplyEffect") || type.Contains("ToggleEffect")))
                {
                    Add(_effectAppliers, u, b.Id);
                }
                else if (p.Name == "AbilityId" && type is "Call" or "RemoteAbilityCall")
                {
                    Add(_abilityCallers, u, b.Id);
                }
            }
        }
    }

    private static void Add(Dictionary<uint, List<uint>> d, uint key, uint v)
    {
        if (!d.TryGetValue(key, out var l))
        {
            d[key] = l = new List<uint>();
        }

        l.Add(v);
    }

    private void Own(uint chain, char kind, uint id)
    {
        if (chain == 0)
        {
            return;
        }

        if (!_owners.TryGetValue(chain, out var l))
        {
            _owners[chain] = l = new List<(char, uint)>();
        }

        l.Add((kind, id));
    }

    public uint Head(uint cmd)
    {
        int guard = 0;
        while (_prev.TryGetValue(cmd, out var p) && guard++ < 500)
        {
            cmd = p;
        }

        return cmd;
    }

    /// <summary>Abilities (with the path length) whose graph can reach an application of <paramref name="effectId"/>.</summary>
    public Dictionary<uint, int> RootAbilities(uint effectId, int maxDepth = 10)
    {
        var result = new Dictionary<uint, int>();
        var seenEffects = new HashSet<uint> { effectId };
        var seenChains = new HashSet<uint>();
        var queue = new Queue<(uint Cmd, int Depth)>();
        foreach (var c in _effectAppliers.GetValueOrDefault(effectId) ?? new List<uint>())
        {
            queue.Enqueue((c, 1));
        }

        while (queue.Count > 0)
        {
            var (cmd, depth) = queue.Dequeue();
            var head = Head(cmd);
            if (depth > maxDepth || !seenChains.Add(head))
            {
                continue;
            }

            foreach (var (kind, id) in _owners.GetValueOrDefault(head) ?? new List<(char, uint)>())
            {
                switch (kind)
                {
                    case 'A':
                        if (result.TryAdd(id, depth))
                        {
                            foreach (var caller in _abilityCallers.GetValueOrDefault(id) ?? new List<uint>())
                            {
                                queue.Enqueue((caller, depth + 1));
                            }
                        }

                        break;
                    case 'E':
                        if (seenEffects.Add(id))
                        {
                            foreach (var c in _effectAppliers.GetValueOrDefault(id) ?? new List<uint>())
                            {
                                queue.Enqueue((c, depth + 1));
                            }
                        }

                        break;
                    default:
                        queue.Enqueue((id, depth));
                        break;
                }
            }
        }

        return result;
    }
}
