using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aero.Gen;
using Aero.Protocol;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>All deployables (type, owner encounter, position, orientation) in the 2016-11-15 capture, grouped by owner.</summary>
[Collection("StaticDB")]
public class CaptureDoorEncounterDeployablesTests
{
    [Fact]
    public void Extract_Deployables_By_Owner()
    {
        var path = Path.Combine(CaptureDecodeTests.CaptureDir, "2016-11-15 - Gameplay.pcapng.gz");
        if (!File.Exists(path) || !AuditSdb.Available)
        {
            return;
        }

        var deployables = AuditSdb.Load<GameServer.StaticDB.Records.dbcharacter.Deployable>("dbcharacter::Deployable").ToDictionary(d => d.Id);
        var seen = new Dictionary<ulong, string>();
        var owners = new Dictionary<ulong, ulong>();
        foreach (var d in CaptureDecoder.Decode(path, GssVersion.V74, MatrixVersion.V32))
        {
            if (!d.FromServer || !d.Name.EndsWith("Deployable.View.ObserverView") || d.MessageId is not (3 or 4))
            {
                continue;
            }

            var v = CaptureDecoder.NewView(d.Typecode);
            if (v == null || !CaptureDecoder.TryUnpack(v, d.Raw.AsSpan(9)))
            {
                continue;
            }

            object F(string n) => v.GetType().GetProperty(n + "Prop")?.GetValue(v);
            var id = d.EntityId & ~0xFFUL;
            if (seen.ContainsKey(id))
            {
                continue;
            }

            var type = Convert.ToUInt32(F("Type") ?? 0u);
            var owner = F("OwningEntity") is AeroMessages.Common.EntityId oe ? oe.Backing & ~0xFFUL : 0;
            owners[id] = owner;
            var name = deployables.TryGetValue(type, out var dd) ? AuditSdb.Text(dd.LocalizedNameId) : "?";
            seen[id] = $"{id:X16} type {type} '{name}' pos {F("Position")} rot {F("Orientation")} aimpos {F("AimPosition")} aimdir {F("AimDirection")}";
        }

        var sb = new StringBuilder("# Retail deployables grouped by owning encounter (2016-11-15)\n\n");
        foreach (var g in owners.GroupBy(kv => kv.Value).OrderBy(g => g.Key))
        {
            sb.Append($"## owner {g.Key:X16}\n\n");
            foreach (var kv in g)
            {
                sb.Append($"- {seen[kv.Key]}\n");
            }

            sb.Append('\n');
        }

        File.WriteAllText(Path.Combine(CaptureDecodeTests.CaptureDir, "..", "..", "research", "captures", "2016-11-15", "DEPLOYABLES_BY_OWNER.md"), sb.ToString());
    }
}
