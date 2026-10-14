using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.apt;
using GameServer.Systems.Aptitude;
using Xunit;
using CommandType = GameServer.Systems.Aptitude.CommandType;

namespace PIN.Tests.Audit;

/// <summary>
/// Parameter census over every BaseCommandDef of selected command types (research aid for implementing commands).
/// Output: research/audit/census/&lt;Type&gt;.txt
/// </summary>
[Collection("StaticDB")]
public class CommandParamCensusTests
{
    [Fact]
    public void Census()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        var types = new[]
        {
            CommandType.StatModifier, CommandType.SwitchWeapon, CommandType.RequireItemAttribute, CommandType.StatRequirement, CommandType.RequireHasItem,
            CommandType.LoadRegisterFromStat, CommandType.LoadRegisterFromNamedVar, CommandType.RequireEquippedItem, CommandType.TargetByDamageResponse,
            CommandType.NamedVariableAssign, CommandType.RequireInRange, CommandType.ApplyImpulse, CommandType.RegisterClientProximity, CommandType.SetTargetOffset,
            CommandType.MovementSlide, CommandType.RegisterMovementEffect, CommandType.RequireWeaponTemplate, CommandType.SlotAmmo, CommandType.RequireNotRespawned,
            CommandType.ConsumeEnergyOverTime, CommandType.RequireTookDamage, CommandType.AddPhysics, CommandType.RequireResource, CommandType.SetWeaponDamageType,
            CommandType.SetWeaponDamage, CommandType.SetProjectileTarget, CommandType.DetonateProjectiles, CommandType.AimRangeDuration, CommandType.RequireLineOfSight,
            CommandType.RopePull, CommandType.LoadRegisterFromBonus, CommandType.RequireHasUnlock, CommandType.RequireDamageType, CommandType.CopyInitiationPosition,
            CommandType.RequireDamageResponse, CommandType.RequireBackstab, CommandType.ClimbLedge, CommandType.ApplyAmmoRider, CommandType.MovementFacing,
            CommandType.RequireItemDurability, CommandType.LoadRegisterFromDamage, CommandType.RequireSinAcquired, CommandType.TargetClassType, CommandType.RequireInCombat,
            CommandType.EnergyToDamage, CommandType.RequireBulletHit, CommandType.RequireHeadshot, CommandType.ConsumeEnergy, CommandType.RequireEnergy,
            CommandType.InflictDamage, CommandType.HealDamage, CommandType.InstantActivation, CommandType.TimeCooldown, CommandType.ActivationDuration, CommandType.TimedActivation, CommandType.StagedActivation, CommandType.InflictCooldown, CommandType.ReduceCooldowns, CommandType.FireProjectile, CommandType.ForcePush, CommandType.TargetHostiles, CommandType.TargetFriendlies, CommandType.TargetPBAE, CommandType.TargetConeAE, CommandType.TargetSingle, CommandType.PassiveInitiation, CommandType.Revive, CommandType.RequireJumped, CommandType.DeployableCalldown, CommandType.CalldownVehicle, CommandType.ImpactApplyEffect, CommandType.RequireMovestate, CommandType.RequireCState, CommandType.TimeDuration, CommandType.UpdateWait, CommandType.UpdateYield,
        };

        _ = AuditSdb.Raw;
        var baseDefs = AuditSdb.SdbDict<BaseCommandDef>("_baseCommandDef");
        var shard = new PIN.Tests.TestHelpers.FakeShard();
        var dir = Path.Combine(AuditSdb.OutDir, "census");
        Directory.CreateDirectory(dir);
        foreach (var t in types)
        {
            var ids = baseDefs.Values.Where(b => b.Subtype == (uint)t).Select(b => b.Id).ToList();
            var combos = new Dictionary<string, int>();
            int fail = 0;
            foreach (var id in ids)
            {
                try
                {
                    string s;
                    var getter = typeof(SDBInterface).GetMethod($"Get{t}CommandDef") ?? typeof(CustomDBInterface).GetMethod($"Get{t}CommandDef");
                    var def = getter?.Invoke(null, [id]);
                    if (def != null)
                    {
                        var d = System.Text.Json.JsonSerializer.SerializeToElement(def, def.GetType());
                        s = string.Join(",", d.EnumerateObject().Where(o => o.Name != "Id" && o.Value.ToString() is not ("0" or "" or "0.0")).Select(o => $"{o.Name}={o.Value}"));
                    }
                    else
                    {
                        var cmd = shard.Abilities.Factory.LoadCommand(id, (uint)t);
                        s = ChainContextDumpTests.Describe(cmd, (uint)t);
                    }
                    s = System.Text.RegularExpressions.Regex.Replace(s, @"#\d+", string.Empty);
                    combos[s] = combos.GetValueOrDefault(s) + 1;
                }
                catch
                {
                    fail++;
                }
            }

            var sb = new StringBuilder();
            sb.AppendLine($"# {t}: {ids.Count} defs, {combos.Count} distinct param sets, {fail} failed to load");
            foreach (var kv in combos.OrderByDescending(kv => kv.Value).Take(80))
            {
                sb.AppendLine($"{kv.Value,6}  {kv.Key}");
            }

            File.WriteAllText(Path.Combine(dir, t + ".txt"), sb.ToString());
        }
    }
}
