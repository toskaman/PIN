using System;
using System.IO;
using System.Text;
using Aero.Gen;
using Aero.Protocol;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>Recording player's confirmed positions around the retail shutter-door opening at ~2019.7s.</summary>
public class CaptureDoorPathTests
{
    [Fact]
    public void Extract_Player_Path_Around_Door()
    {
        var path = Path.Combine(CaptureDecodeTests.CaptureDir, "2016-11-15 - Gameplay.pcapng.gz");
        if (!File.Exists(path))
        {
            return;
        }

        var sb = new StringBuilder("# Player path around the retail shutter door opening (door FF00000000058200 at -26.9, 27.97, 548.2)\n\n```\n");
        double t0 = 0;
        double last = 0;
        foreach (var d in CaptureDecoder.Decode(path, GssVersion.V74, MatrixVersion.V32))
        {
            t0 = t0 == 0 ? d.Time : t0;
            var t = d.Time - t0;
            if (t < 2005 || t > 2080 || !d.FromServer || !d.Name.EndsWith("ConfirmedPoseUpdate") || t - last < 0.25)
            {
                continue;
            }

            if (CaptureDecoder.TryUnpack(d.Message, d.Raw.AsSpan(9)))
            {
                last = t;
                var s = CaptureDecoder.Dump(d.Message);
                var i = s.IndexOf("Pos", StringComparison.Ordinal);
                sb.Append($"{t,8:F2} {(i >= 0 ? s.Substring(i, Math.Min(120, s.Length - i)) : s.Substring(0, Math.Min(200, s.Length)))}\n");
            }
        }

        sb.Append("```\n");
        File.WriteAllText(Path.Combine(CaptureDecodeTests.CaptureDir, "..", "..", "research", "captures", "2016-11-15", "DOOR_PATH.md"), sb.ToString());
    }
}
