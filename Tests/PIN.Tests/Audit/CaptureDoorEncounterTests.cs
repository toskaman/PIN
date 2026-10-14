using System;
using System.IO;
using System.Linq;
using System.Text;
using Aero.Gen;
using Aero.Protocol;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>Every message addressed to the encounters that own the retail shutter doors (…2C00, …1F00, …2000).</summary>
public class CaptureDoorEncounterTests
{
    [Fact]
    public void Extract_Door_Encounter_Traffic()
    {
        var path = Path.Combine(CaptureDecodeTests.CaptureDir, "2016-11-15 - Gameplay.pcapng.gz");
        if (!File.Exists(path))
        {
            return;
        }

        ulong[] enc = [0x4658244FD8002C00UL, 0x4658244FD8001F00UL, 0x4658244FD8002000UL];
        var sb = new StringBuilder("# Traffic of the encounters owning shutter doors\n\n```\n");
        double t0 = 0;
        foreach (var d in CaptureDecoder.Decode(path, GssVersion.V74, MatrixVersion.V32))
        {
            t0 = t0 == 0 ? d.Time : t0;
            var e = d.EntityId & ~0xFFUL;
            bool hit = enc.Contains(e);
            if (!hit && d.Raw != null)
            {
                foreach (var id in enc)
                {
                    var b = BitConverter.GetBytes(id).Skip(1).Take(7).ToArray();
                    if (d.Raw.AsSpan(Math.Min(9, d.Raw.Length)).IndexOf(b) >= 0)
                    {
                        hit = true;
                        break;
                    }
                }
            }

            if (!hit)
            {
                continue;
            }

            string body = "?";
            try
            {
                if (d.Message != null && CaptureDecoder.TryUnpack(d.Message, d.Raw.AsSpan(d.Channel == 1 ? 1 : 9)))
                {
                    body = CaptureDecoder.Dump(d.Message);
                }
            }
            catch
            {
            }

            sb.Append($"{d.Time - t0,8:F2} {(d.FromServer ? "S>C" : "C>S")} tc{d.Typecode} mid{d.MessageId} {d.EntityId:X16} {d.Name}\n    {body.Replace("\n", " ").Substring(0, Math.Min(body.Length, 600))}\n    raw={Convert.ToHexString(d.Raw, 0, Math.Min(d.Raw.Length, 200))}\n");
        }

        sb.Append("```\n");
        File.WriteAllText(Path.Combine(CaptureDecodeTests.CaptureDir, "..", "..", "research", "captures", "2016-11-15", "DOOR_ENCOUNTERS.md"), sb.ToString());
    }
}
