using System;
using System.Buffers.Binary;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using Aero.Gen;
using Aero.Gen.Attributes;
using Aero.Protocol;

namespace PIN.Tests.Audit;

/// <summary>
/// AUDIT: decoder for retail Firefall UDP captures (pcapng, optionally .gz) published by The Melding Wars
/// (github.com/themeldingwars/Documentation/Captures). Reproduces the PIN channel framing (socket id, 2-byte
/// sub-packet headers, sequence numbers, resend XOR, split reassembly) and decodes every GSS/Matrix message with the
/// Aero routing tables of the given protocol version. Used as retail evidence for server behaviour.
/// </summary>
public sealed class CaptureDecoder
{
    private static readonly byte[] Xor = [0xFF, 0xAA, 0xCC];

    public sealed record Frame(double Time, bool FromServer, int Channel, byte[] Body);

    public sealed record Decoded(double Time, bool FromServer, int Channel, byte Typecode, ulong EntityId, byte MessageId, string Name, IAero Message, byte[] Raw);

    public static IEnumerable<(double Ts, byte[] Src, int SrcPort, byte[] Dst, int DstPort, byte[] Payload)> ReadUdp(string path)
    {
        byte[] data;
        using (var fs = File.OpenRead(path))
        {
            Stream s = path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ? new GZipStream(fs, CompressionMode.Decompress) : fs;
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            data = ms.ToArray();
        }

        var linkTypes = new List<int>();
        int i = 0;
        while (i + 8 <= data.Length)
        {
            uint bt = BitConverter.ToUInt32(data, i);
            int bl = (int)BitConverter.ToUInt32(data, i + 4);
            if (bl <= 0)
            {
                yield break;
            }

            if (bt == 1)
            {
                linkTypes.Add(BitConverter.ToUInt16(data, i + 8));
            }
            else if (bt == 6)
            {
                int iface = (int)BitConverter.ToUInt32(data, i + 8);
                ulong ts = ((ulong)BitConverter.ToUInt32(data, i + 12) << 32) | BitConverter.ToUInt32(data, i + 16);
                int cap = (int)BitConverter.ToUInt32(data, i + 20);
                var pkt = new ReadOnlySpan<byte>(data, i + 28, cap);
                var udp = ParseUdp(pkt, linkTypes.Count > iface ? linkTypes[iface] : 1);
                if (udp != null)
                {
                    var u = udp.Value;
                    yield return (ts / 1e6, u.Src, u.SrcPort, u.Dst, u.DstPort, u.Payload);
                }
            }

            i += bl;
        }
    }

    private static (byte[] Src, int SrcPort, byte[] Dst, int DstPort, byte[] Payload)? ParseUdp(ReadOnlySpan<byte> pkt, int linkType)
    {
        int off = 0;
        if (linkType == 1)
        {
            if (pkt.Length < 14)
            {
                return null;
            }

            int et = BinaryPrimitives.ReadUInt16BigEndian(pkt[12..]);
            off = 14;
            if (et == 0x8100)
            {
                et = BinaryPrimitives.ReadUInt16BigEndian(pkt[16..]);
                off = 18;
            }

            if (et != 0x0800)
            {
                return null;
            }
        }

        var ip = pkt[off..];
        if (ip.Length < 20 || (ip[0] >> 4) != 4 || ip[9] != 17)
        {
            return null;
        }

        int ihl = (ip[0] & 15) * 4;
        int sp = BinaryPrimitives.ReadUInt16BigEndian(ip[ihl..]);
        int dp = BinaryPrimitives.ReadUInt16BigEndian(ip[(ihl + 2)..]);
        int ul = BinaryPrimitives.ReadUInt16BigEndian(ip[(ihl + 4)..]);
        int payloadLen = Math.Min(ul - 8, ip.Length - ihl - 8);
        if (payloadLen <= 0)
        {
            return null;
        }

        return (ip[12..16].ToArray(), sp, ip[16..20].ToArray(), dp, ip.Slice(ihl + 8, payloadLen).ToArray());
    }

    /// <summary>Channel framing, identical to PIN's NetworkClient/Channel receive path, for both directions.</summary>
    public static IEnumerable<Frame> ReadFrames(string path, int matrixPort = 25000)
    {
        byte[] server = null;
        var split = new Dictionary<(bool, int), SortedDictionary<ushort, byte[]>>();
        var seen = new Dictionary<(bool, int), HashSet<ushort>>();

        foreach (var (ts, src, sp, dst, dp, payload) in ReadUdp(path))
        {
            if (sp == matrixPort || dp == matrixPort)
            {
                if (sp == matrixPort)
                {
                    server = src;
                }

                continue;
            }

            if (server == null || payload.Length < 6)
            {
                continue;
            }

            bool fromServer = src.SequenceEqual(server);
            int idx = 4;
            while (idx + 2 <= payload.Length)
            {
                ushort h = BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(idx));
                int ch = h >> 14, rc = (h >> 12) & 3, len = h & 0x7ff;
                bool isSplit = ((h >> 11) & 1) == 1;
                if (len < 2 || idx + len > payload.Length)
                {
                    break;
                }

                var body = payload.AsSpan(idx + 2, len - 2).ToArray();
                idx += len;

                ushort seq = 0;
                if (ch is 1 or 2 or 3)
                {
                    if (body.Length < 2)
                    {
                        continue;
                    }

                    seq = BinaryPrimitives.ReadUInt16BigEndian(body);
                    body = body[2..];
                }

                if (rc > 0)
                {
                    for (int b = 0; b < body.Length; b++)
                    {
                        body[b] ^= Xor[rc - 1];
                    }
                }

                var key = (fromServer, ch);
                if (!split.TryGetValue(key, out var parts))
                {
                    split[key] = parts = new SortedDictionary<ushort, byte[]>();
                }

                if (!seen.TryGetValue(key, out var seenSet))
                {
                    seen[key] = seenSet = new HashSet<ushort>();
                }

                if (isSplit)
                {
                    parts[seq] = body;
                    continue;
                }

                if (parts.Count > 0)
                {
                    parts[seq] = body;
                    body = parts.Values.SelectMany(p => p).ToArray();
                    parts.Clear();
                }

                if (ch is 1 or 2)
                {
                    if (!seenSet.Add(seq))
                    {
                        continue;
                    }

                    if (seenSet.Count > 4096)
                    {
                        seenSet.Remove(unchecked((ushort)(seq - 4096)));
                    }
                }

                yield return new Frame(ts, fromServer, ch, body);
            }
        }
    }

    public static IEnumerable<Decoded> Decode(string path, GssVersion gss, MatrixVersion matrix)
    {
        AeroRouting.CurrentGssVersion = gss;
        AeroRouting.CurrentMatrixVersion = matrix;
        foreach (var f in ReadFrames(path))
        {
            if (f.Channel == 1 && f.Body.Length >= 1)
            {
                byte mid = f.Body[0];
                var src = f.FromServer ? AeroMessageIdAttribute.MsgSrc.Message : AeroMessageIdAttribute.MsgSrc.Command;
                IAero msg = SafeGet(AeroMessageIdAttribute.MsgType.Matrix, src, mid, 0);
                string name = msg?.GetType().Name ?? $"matrix-{mid}";
                if (msg != null && !TryUnpack(msg, f.Body.AsSpan(1)))
                {
                    name += "!";
                }

                yield return new Decoded(f.Time, f.FromServer, f.Channel, 0, 0, mid, name, msg, f.Body);
            }
            else if (f.Channel is 2 or 3 && f.Body.Length >= 9)
            {
                byte tc = f.Body[0];
                var eb = new byte[8];
                Array.Copy(f.Body, 1, eb, 0, 7);
                ulong entity = BitConverter.ToUInt64(eb) << 8;
                byte mid = f.Body[8];
                var src = f.FromServer ? AeroMessageIdAttribute.MsgSrc.Message : AeroMessageIdAttribute.MsgSrc.Command;
                IAero msg = SafeGet(AeroMessageIdAttribute.MsgType.GSS, src, mid, tc);
                string name = msg?.GetType().FullName?.Replace("AeroMessages.GSS.", string.Empty) ?? $"tc{tc}-mid{mid}";
                yield return new Decoded(f.Time, f.FromServer, f.Channel, tc, entity, mid, name, msg, f.Body);
            }
        }
    }

    /// <summary>View typecode (for keyframes/updates, msgid 1..3) → a fresh view instance, or null.</summary>
    public static IAero NewView(byte typecode)
    {
        return SafeGet(AeroMessageIdAttribute.MsgType.GSS, AeroMessageIdAttribute.MsgSrc.Message, 0, typecode);
    }

    private static IAero SafeGet(AeroMessageIdAttribute.MsgType type, AeroMessageIdAttribute.MsgSrc src, byte mid, byte tc)
    {
        try
        {
            return AeroRouting.GetNewMessageHandler(type, src, mid, tc);
        }
        catch
        {
            return null;
        }
    }

    public static bool TryUnpack(IAero msg, ReadOnlySpan<byte> data)
    {
        try
        {
            msg.Unpack(data);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string Dump(object o, int depth = 0)
    {
        if (o == null)
        {
            return "null";
        }

        var t = o.GetType();
        if (t.IsPrimitive || o is string || t.IsEnum || o is decimal)
        {
            return Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture);
        }

        if (depth > 4)
        {
            return "…";
        }

        if (o is byte[] bytes)
        {
            return bytes.Length > 48 ? Convert.ToHexString(bytes, 0, 48) + "…(" + bytes.Length + ")" : Convert.ToHexString(bytes);
        }

        if (o is IEnumerable en && o is not string)
        {
            var items = new List<string>();
            int n = 0;
            foreach (var it in en)
            {
                if (n++ >= 24)
                {
                    items.Add("…");
                    break;
                }

                items.Add(Dump(it, depth + 1));
            }

            return "[" + string.Join(",", items) + "]";
        }

        var fields = t.GetFields(BindingFlags.Public | BindingFlags.Instance)
            .Where(f => f.Name is not ("DiagLogs" or "ReadLogs"));
        var sb = new StringBuilder("{");
        bool first = true;
        foreach (var f in fields)
        {
            if (!first)
            {
                sb.Append(',');
            }

            first = false;
            object v;
            try
            {
                v = f.GetValue(o);
            }
            catch
            {
                v = "?";
            }

            sb.Append(f.Name).Append('=').Append(Dump(v, depth + 1));
        }

        if (first)
        {
            // structs such as HalfFloat / EntityId expose properties or override ToString
            return o.ToString();
        }

        return sb.Append('}').ToString();
    }
}
