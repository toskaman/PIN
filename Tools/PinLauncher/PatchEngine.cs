using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace PinLauncher
{
    /// <summary>One file shipped by the PIN client patch.</summary>
    internal sealed class PayloadFile
    {
        public string Rel = "";          // relative path, '/' separated
        public byte[] Data = new byte[0];
        public string Sha = "";
        public bool IsConfig;            // firefall.ini: rendered with the server address
    }

    /// <summary>The PIN client patch: embedded in the exe (payload.zip) or a "payload" folder next to it.</summary>
    internal sealed class Payload
    {
        public string Version = "dev";
        public string Source = "";
        public readonly List<PayloadFile> GameFiles = new List<PayloadFile>();
        public readonly List<PayloadFile> AddonFiles = new List<PayloadFile>();   // Rel = "<Addon>/<file>"

        public static Payload Load()
        {
            var p = new Payload();
            var external = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "payload");
            if (Directory.Exists(Path.Combine(external, "game")))
            {
                p.Source = external;
                foreach (var f in Directory.GetFiles(external, "*", SearchOption.AllDirectories))
                {
                    p.Add(f.Substring(external.Length + 1).Replace('\\', '/'), File.ReadAllBytes(f));
                }
            }
            else
            {
                var asm = Assembly.GetExecutingAssembly();
                using (var s = asm.GetManifestResourceStream("payload.zip"))
                {
                    if (s == null)
                    {
                        throw new InvalidOperationException("This launcher has no patch embedded (payload.zip missing). Build it with Build-ClientPackage.ps1.");
                    }

                    p.Source = "embedded";
                    using (var zip = new ZipArchive(s, ZipArchiveMode.Read))
                    {
                        foreach (var e in zip.Entries)
                        {
                            if (e.FullName.EndsWith("/")) continue;
                            using (var es = e.Open())
                            using (var ms = new MemoryStream())
                            {
                                es.CopyTo(ms);
                                p.Add(e.FullName.Replace('\\', '/'), ms.ToArray());
                            }
                        }
                    }
                }
            }

            if (p.GameFiles.Count == 0) throw new InvalidOperationException("The embedded patch is empty.");
            return p;
        }

        private void Add(string rel, byte[] data)
        {
            if (rel == "version.txt")
            {
                Version = Encoding.UTF8.GetString(data).Trim();
                return;
            }

            if (rel.StartsWith("game/", StringComparison.Ordinal))
            {
                var r = rel.Substring(5);
                if (string.Equals(r, PatchEngine.ExeRel, StringComparison.OrdinalIgnoreCase)) return; // the exe is byte-patched in place
                GameFiles.Add(new PayloadFile
                {
                    Rel = r,
                    Data = data,
                    Sha = Hash.Of(data),
                    IsConfig = string.Equals(Path.GetFileName(r), "firefall.ini", StringComparison.OrdinalIgnoreCase),
                });
            }
            else if (rel.StartsWith("addons/", StringComparison.Ordinal))
            {
                AddonFiles.Add(new PayloadFile { Rel = rel.Substring(7), Data = data, Sha = Hash.Of(data) });
            }
        }
    }

    internal static class Hash
    {
        public static string Of(byte[] data)
        {
            using (var sha = SHA256.Create()) return Hex(sha.ComputeHash(data));
        }

        public static string OfFile(string path)
        {
            if (!File.Exists(path)) return "";
            using (var sha = SHA256.Create())
            using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20))
            {
                return Hex(sha.ComputeHash(s));
            }
        }

        private static string Hex(byte[] b) => BitConverter.ToString(b).Replace("-", "");
    }

    /// <summary>Record of what the patch replaced. Stored in &lt;Firefall&gt;\_PIN_Backup\manifest.tsv.</summary>
    internal sealed class Manifest
    {
        public sealed class Entry
        {
            public string Kind = "";        // game | addon
            public string Rel = "";
            public bool Existed;            // the file existed before the first patch
            public string OriginalSha = ""; // empty + Existed => original unknown (patched before the launcher existed)
            public string InstalledSha = "";
        }

        public string State = "new";        // installing | installed | restored
        public string PayloadVersion = "";
        public string Host = "";
        public string AddonsRoot = "";
        public readonly List<Entry> Entries = new List<Entry>();

        public Entry Find(string kind, string rel) =>
            Entries.FirstOrDefault(e => e.Kind == kind && string.Equals(e.Rel, rel, StringComparison.OrdinalIgnoreCase));

        public static Manifest Load(string path)
        {
            if (!File.Exists(path)) return null;
            var m = new Manifest();
            foreach (var line in File.ReadAllLines(path, Encoding.UTF8))
            {
                if (line.Length == 0) continue;
                if (line.StartsWith("#"))
                {
                    var kv = line.Substring(1).Split(new[] { '=' }, 2);
                    if (kv.Length != 2) continue;
                    switch (kv[0])
                    {
                        case "state": m.State = kv[1]; break;
                        case "payload": m.PayloadVersion = kv[1]; break;
                        case "host": m.Host = kv[1]; break;
                        case "addons": m.AddonsRoot = kv[1]; break;
                    }

                    continue;
                }

                var c = line.Split('\t');
                if (c.Length < 5) continue;
                m.Entries.Add(new Entry { Kind = c[0], Rel = c[1], Existed = c[2] == "1", OriginalSha = c[3], InstalledSha = c[4] });
            }

            return m;
        }

        public void Save(string path)
        {
            var sb = new StringBuilder();
            sb.Append("#PIN-LAUNCHER-MANIFEST=1\n");
            sb.Append("#state=").Append(State).Append('\n');
            sb.Append("#payload=").Append(PayloadVersion).Append('\n');
            sb.Append("#host=").Append(Host).Append('\n');
            sb.Append("#addons=").Append(AddonsRoot).Append('\n');
            foreach (var e in Entries)
            {
                sb.Append(e.Kind).Append('\t').Append(e.Rel).Append('\t').Append(e.Existed ? "1" : "0").Append('\t')
                  .Append(e.OriginalSha).Append('\t').Append(e.InstalledSha).Append('\n');
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path));
            FileOps.WriteAtomic(path, new UTF8Encoding(false).GetBytes(sb.ToString()));
        }
    }

    internal static class FileOps
    {
        public static void WriteAtomic(string target, byte[] data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            var tmp = target + ".pin-tmp";
            File.WriteAllBytes(tmp, data);
            if (File.Exists(target))
            {
                File.SetAttributes(target, FileAttributes.Normal);
                File.Replace(tmp, target, null);
            }
            else
            {
                File.Move(tmp, target);
            }
        }

        public static void CopyAtomic(string source, string target) => WriteAtomic(target, File.ReadAllBytes(source));

        public static void DeleteAndPrune(string file, string stopAt)
        {
            if (File.Exists(file))
            {
                File.SetAttributes(file, FileAttributes.Normal);
                File.Delete(file);
            }

            var stop = Path.GetFullPath(stopAt).TrimEnd('\\', '/');
            var dir = Path.GetDirectoryName(Path.GetFullPath(file));
            while (dir != null && dir.Length > stop.Length && dir.StartsWith(stop, StringComparison.OrdinalIgnoreCase)
                   && Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
            {
                Directory.Delete(dir);
                dir = Path.GetDirectoryName(dir);
            }
        }

        public static string Native(string rel) => rel.Replace('/', Path.DirectorySeparatorChar);
    }

    /// <summary>Reversible in-place byte patch of FirefallClient.exe (prod-1962, Steam build).</summary>
    internal static class ExePatcher
    {
        public const string OriginalSha = "B04C7CB98868FD0DD09FBB1BFE10C879F88748CB89142A977B33AEBBE3DCD10A";
        public const string PatchedSha = "9EB5EAE9A2ED14D16B8C92D5BCD65C716CBF021C5F9635DBBD8FCB1FFC2627E9";
        public const long ExpectedLength = 40197848;

        // offset, original byte, patched byte
        private static readonly int[,] Bytes =
        {
            { 0x002BB8D5, 0x60, 0x70 }, // SteamAPI init bypass
            { 0x002BB8D6, 0x40, 0x41 },
            { 0x002EAD58, 0x74, 0x90 }, // RedHanded check 1
            { 0x002EAD59, 0x13, 0x90 },
            { 0x002FB508, 0x32, 0xB0 }, // RedHanded check 2
            { 0x002FB509, 0xC0, 0x01 },
            { 0x0030682D, 0x74, 0xEB }, // Matrix host redirection check
            { 0x0188072E, 0x33, 0x53 }, // Operator endpoint string
        };

        public static void Apply(string exe, bool patch)
        {
            var from = patch ? OriginalSha : PatchedSha;
            var to = patch ? PatchedSha : OriginalSha;
            var data = File.ReadAllBytes(exe);
            if (Hash.Of(data) != from) throw new InvalidOperationException("FirefallClient.exe is not in the expected state (" + (patch ? "original" : "patched") + ").");
            for (int i = 0; i < Bytes.GetLength(0); i++)
            {
                int off = Bytes[i, 0];
                if (data[off] != (byte)Bytes[i, patch ? 1 : 2]) throw new InvalidOperationException("Unexpected byte at 0x" + off.ToString("X"));
                data[off] = (byte)Bytes[i, patch ? 2 : 1];
            }

            if (Hash.Of(data) != to) throw new InvalidOperationException("The patched executable does not match the expected SHA-256.");
            FileOps.WriteAtomic(exe, data);
            if (Hash.OfFile(exe) != to) throw new IOException("FirefallClient.exe could not be verified after writing.");
        }
    }

    internal enum GameState { NotFound, UnknownVersion, Original, LegacyPatched, Installed, UpdateAvailable, Damaged, Busy }

    internal sealed class StatusReport
    {
        public GameState State;
        public string Title = "";
        public string Text = "";
        public List<string> Details = new List<string>();
    }

    internal sealed class PatchEngine
    {
        public const string ExeRel = "system/bin/FirefallClient.exe";
        public const string BackupFolder = "_PIN_Backup";
        public const string ConfigMarker = "; Managed by PIN Launcher";
        private static readonly Regex LoopbackHost = new Regex(@"(?<![\w.])(localhost|127\.0\.0\.1)(?![\w.])", RegexOptions.Compiled);
        private static readonly Regex ValidHost = new Regex(@"^[A-Za-z0-9]([A-Za-z0-9.\-]*[A-Za-z0-9])?$", RegexOptions.Compiled);

        private readonly Action<string> log;

        /// <summary>Optional progress callback, 0..1, raised from the worker thread.</summary>
        public Action<double> Progress { get; set; }

        public PatchEngine(Payload payload, string gameDir, string addonsRoot, Action<string> log)
        {
            Payload = payload;
            GameDir = Path.GetFullPath(gameDir);
            AddonsRoot = addonsRoot;
            this.log = log ?? (_ => { });
        }

        public Payload Payload { get; }

        public string GameDir { get; }

        public string AddonsRoot { get; }

        public string BackupDir => Path.Combine(GameDir, BackupFolder);

        private string ManifestPath => Path.Combine(BackupDir, "manifest.tsv");

        private string Exe => Path.Combine(GameDir, FileOps.Native(ExeRel));

        public static bool IsValidHost(string host) => !string.IsNullOrWhiteSpace(host) && ValidHost.IsMatch(host.Trim());

        public static bool LooksLikeGame(string dir) =>
            !string.IsNullOrWhiteSpace(dir) && File.Exists(Path.Combine(dir, "system", "bin", "FirefallClient.exe"));

        public Manifest LoadManifest() => Manifest.Load(ManifestPath);

        // ------------------------------------------------------------------ status

        public StatusReport Status()
        {
            var r = new StatusReport();
            if (!LooksLikeGame(GameDir))
            {
                r.State = GameState.NotFound;
                r.Title = "Game folder not found";
                r.Text = "Choose the Firefall folder, the one that contains system\\bin\\FirefallClient.exe.";
                return r;
            }

            var exeSha = Hash.OfFile(Exe);
            var m = LoadManifest();
            if (exeSha != ExePatcher.OriginalSha && exeSha != ExePatcher.PatchedSha)
            {
                r.State = GameState.UnknownVersion;
                r.Title = "Unsupported game version";
                r.Text = "This FirefallClient.exe is not the prod-1962 (1.7.0.0) client. Nothing will be changed.";
                r.Details.Add("SHA-256: " + exeSha);
                return r;
            }

            if (m == null || m.State == "restored")
            {
                if (exeSha == ExePatcher.OriginalSha)
                {
                    r.State = GameState.Original;
                    r.Title = "Ready to install";
                    r.Text = m == null ? "Original game files. Play installs the patch and keeps a backup." : "Original files restored. Play installs the patch again.";
                }
                else
                {
                    r.State = GameState.LegacyPatched;
                    r.Title = "Patched by the old installer";
                    r.Text = "Play takes this install over. Files patched before the launcher have no known original.";
                }

                return r;
            }

            int ok = 0, total = 0;
            foreach (var pf in Payload.GameFiles)
            {
                total++;
                if (FileIsOurs(Path.Combine(GameDir, FileOps.Native(pf.Rel)), pf, null)) ok++;
                else r.Details.Add("changed: " + pf.Rel);
            }

            foreach (var pf in Payload.AddonFiles)
            {
                total++;
                if (FileIsOurs(Path.Combine(AddonsRoot, FileOps.Native(pf.Rel)), pf, null)) ok++;
                else r.Details.Add("addon changed: " + pf.Rel);
            }

            if (exeSha != ExePatcher.PatchedSha) r.Details.Add("FirefallClient.exe: not patched");

            if (ok == total && exeSha == ExePatcher.PatchedSha && m.State == "installed")
            {
                r.State = GameState.Installed;
                r.Title = "Ready to play";
                r.Text = "Patch " + Payload.Version + " installed.";
            }
            else if (m.State == "installed" && m.PayloadVersion != Payload.Version)
            {
                r.State = GameState.UpdateAvailable;
                r.Title = "Patch update available";
                r.Text = "Play updates the patch from " + m.PayloadVersion + " to " + Payload.Version + ".";
            }
            else
            {
                r.State = GameState.Damaged;
                r.Title = "Repair needed";
                r.Text = exeSha == ExePatcher.OriginalSha && ok == 0
                    ? "Patch files were replaced, probably by a Steam update or file check. Play repairs them."
                    : ok + " of " + total + " patch files are intact. Play repairs the rest.";
            }

            return r;
        }

        private static bool FileIsOurs(string path, PayloadFile pf, Manifest.Entry e)
        {
            if (!File.Exists(path)) return false;
            if (pf.IsConfig) return IsManagedConfig(path);
            var sha = Hash.OfFile(path);
            return sha == pf.Sha || (e != null && e.InstalledSha.Length > 0 && sha == e.InstalledSha);
        }

        private static bool IsManagedConfig(string path)
        {
            try
            {
                using (var r = new StreamReader(path, Encoding.UTF8)) return (r.ReadLine() ?? "").StartsWith(ConfigMarker, StringComparison.Ordinal);
            }
            catch (IOException)
            {
                return false;
            }
        }

        public static byte[] RenderConfig(PayloadFile pf, string host)
        {
            var text = Encoding.UTF8.GetString(pf.Data).TrimStart('﻿');
            text = LoopbackHost.Replace(text, host.Trim());
            var nl = text.Contains("\r\n") ? "\r\n" : "\n";
            return new UTF8Encoding(false).GetBytes(ConfigMarker + " (server: " + host.Trim() + ") - restore originals from the launcher" + nl + text);
        }

        // ------------------------------------------------------------------ install

        public void Install(string host)
        {
            if (!IsValidHost(host)) throw new ArgumentException("Invalid server address: " + host);
            if (!LooksLikeGame(GameDir)) throw new InvalidOperationException("Invalid Firefall folder: " + GameDir);
            var exeSha = Hash.OfFile(Exe);
            if (exeSha != ExePatcher.OriginalSha && exeSha != ExePatcher.PatchedSha)
            {
                throw new InvalidOperationException("FirefallClient.exe is not the prod-1962 client (SHA-256 " + exeSha + "). Nothing was changed.");
            }

            var m = LoadManifest() ?? new Manifest();
            if (m.AddonsRoot.Length > 0 && !string.Equals(m.AddonsRoot, AddonsRoot, StringComparison.OrdinalIgnoreCase) && m.State != "restored")
            {
                log("Previous addons folder: " + m.AddonsRoot + " (addons removed from it).");
                RestoreEntries(m, m.Entries.Where(e => e.Kind == "addon").ToList(), m.AddonsRoot);
            }

            m.AddonsRoot = AddonsRoot;
            var origDir = Path.Combine(BackupDir, "originals");
            var addonBk = Path.Combine(BackupDir, "addons");
            int backedUp = 0;

            // Phase 1: back up everything that will change. Nothing in the game is modified yet.
            log("Backing up original files");
            var plan = Plan().ToList();
            int step = 0;
            foreach (var pair in plan)
            {
                Report(0.45 * step++ / plan.Count);
                var pf = pair.Item2;
                var kind = pair.Item1;
                var root = kind == "game" ? GameDir : AddonsRoot;
                var bkRoot = kind == "game" ? origDir : addonBk;
                var target = Path.Combine(root, FileOps.Native(pf.Rel));
                var e = m.Find(kind, pf.Rel);
                if (File.Exists(target))
                {
                    if (FileIsOurs(target, pf, e) && m.State != "restored")
                    {
                        if (e == null)
                        {
                            // Patched before the launcher managed this install: the original is not available.
                            m.Entries.Add(new Manifest.Entry { Kind = kind, Rel = pf.Rel, Existed = true });
                            log("  original unknown (patched before the launcher): " + pf.Rel);
                        }

                        continue;
                    }

                    var cur = Hash.OfFile(target);
                    if (e != null && e.Existed && e.OriginalSha == cur && File.Exists(Path.Combine(bkRoot, FileOps.Native(pf.Rel))))
                    {
                        continue; // same original already saved
                    }

                    FileOps.CopyAtomic(target, Path.Combine(bkRoot, FileOps.Native(pf.Rel)));
                    if (Hash.OfFile(Path.Combine(bkRoot, FileOps.Native(pf.Rel))) != cur) throw new IOException("Backup could not be verified: " + pf.Rel);
                    if (e == null) m.Entries.Add(e = new Manifest.Entry { Kind = kind, Rel = pf.Rel });
                    e.Existed = true;
                    e.OriginalSha = cur;
                    backedUp++;
                }
                else if (e == null)
                {
                    m.Entries.Add(new Manifest.Entry { Kind = kind, Rel = pf.Rel, Existed = false });
                }
            }

            // Files installed by an older patch version and no longer shipped: put the original back.
            var shipped = new HashSet<string>(Plan().Select(p => p.Item1 + "|" + p.Item2.Rel.ToLowerInvariant()));
            var obsolete = m.Entries.Where(e => !shipped.Contains(e.Kind + "|" + e.Rel.ToLowerInvariant())).ToList();
            if (obsolete.Count > 0 && m.State == "installed")
            {
                log("Removing " + obsolete.Count + " file(s) no longer part of the patch");
                RestoreEntries(m, obsolete, AddonsRoot);
                foreach (var e in obsolete) m.Entries.Remove(e);
            }

            m.State = "installing";
            m.Save(ManifestPath);
            log(backedUp + " original file(s) backed up to " + BackupDir);

            // Phase 2: write the patch.
            log("Copying patch files");
            int written = 0;
            step = 0;
            foreach (var pair in plan)
            {
                Report(0.45 + 0.45 * step++ / plan.Count);
                var pf = pair.Item2;
                var root = pair.Item1 == "game" ? GameDir : AddonsRoot;
                var target = Path.Combine(root, FileOps.Native(pf.Rel));
                var data = pf.IsConfig ? RenderConfig(pf, host) : pf.Data;
                if (!File.Exists(target) || Hash.OfFile(target) != Hash.Of(data))
                {
                    FileOps.WriteAtomic(target, data);
                    written++;
                }

                m.Find(pair.Item1, pf.Rel).InstalledSha = Hash.Of(data);
            }

            log(written + " file(s) written.");
            if (Hash.OfFile(Exe) == ExePatcher.OriginalSha)
            {
                log("Patching FirefallClient.exe (8 bytes)");
                ExePatcher.Apply(Exe, true);
            }

            Report(1.0);
            m.State = "installed";
            m.PayloadVersion = Payload.Version;
            m.Host = host.Trim();
            m.Save(ManifestPath);
            CleanIconCache();
            log("Patch installed.");
        }

        private void Report(double value) => Progress?.Invoke(Math.Max(0, Math.Min(1, value)));

        private IEnumerable<Tuple<string, PayloadFile>> Plan() =>
            Payload.GameFiles.Select(f => Tuple.Create("game", f)).Concat(Payload.AddonFiles.Select(f => Tuple.Create("addon", f)));

        /// <summary>Rewrites the two firefall.ini when the server address changed.</summary>
        public void ApplyHost(string host)
        {
            if (!IsValidHost(host)) throw new ArgumentException("Invalid server address: " + host);
            var m = LoadManifest();
            if (m == null || m.State != "installed") throw new InvalidOperationException("The patch is not installed.");
            foreach (var pf in Payload.GameFiles.Where(f => f.IsConfig))
            {
                var data = RenderConfig(pf, host);
                FileOps.WriteAtomic(Path.Combine(GameDir, FileOps.Native(pf.Rel)), data);
                var e = m.Find("game", pf.Rel);
                if (e != null) e.InstalledSha = Hash.Of(data);
            }

            m.Host = host.Trim();
            m.Save(ManifestPath);
        }

        // ------------------------------------------------------------------ restore

        /// <summary>Puts every original file back. Returns the files whose original is unknown.</summary>
        public List<string> Restore()
        {
            if (!LooksLikeGame(GameDir)) throw new InvalidOperationException("Invalid Firefall folder: " + GameDir);
            var m = LoadManifest();
            var exeSha = Hash.OfFile(Exe);
            if (m == null)
            {
                if (exeSha == ExePatcher.PatchedSha)
                {
                    log("No launcher backup: only FirefallClient.exe can be restored.");
                    ExePatcher.Apply(Exe, false);
                    return new List<string> { "(other files: no launcher backup)" };
                }

                throw new InvalidOperationException("No PIN backup in this folder: the game was not patched by the launcher.");
            }

            log("Restoring original files");
            var unknown = RestoreEntries(m, m.Entries.ToList(), m.AddonsRoot.Length > 0 ? m.AddonsRoot : AddonsRoot);
            if (Hash.OfFile(Exe) == ExePatcher.PatchedSha)
            {
                log("Restoring FirefallClient.exe");
                ExePatcher.Apply(Exe, false);
            }

            if (Hash.OfFile(Exe) != ExePatcher.OriginalSha) throw new IOException("FirefallClient.exe did not get its original SHA-256 back.");
            m.State = "restored";
            m.Save(ManifestPath);
            log(unknown.Count == 0 ? "Original game restored." : "Original game restored; " + unknown.Count + " file(s) have no known original.");
            return unknown;
        }

        private List<string> RestoreEntries(Manifest m, List<Manifest.Entry> entries, string addonsRoot)
        {
            var unknown = new List<string>();
            int step = 0;
            foreach (var e in entries)
            {
                Report(0.9 * step++ / Math.Max(1, entries.Count));
                var root = e.Kind == "game" ? GameDir : addonsRoot;
                var bk = Path.Combine(BackupDir, e.Kind == "game" ? "originals" : "addons", FileOps.Native(e.Rel));
                var target = Path.Combine(root, FileOps.Native(e.Rel));
                if (!e.Existed)
                {
                    if (File.Exists(target))
                    {
                        FileOps.DeleteAndPrune(target, root);
                        log("  removed: " + e.Rel);
                    }

                    continue;
                }

                if (e.OriginalSha.Length == 0)
                {
                    unknown.Add(e.Rel);
                    log("  original unknown, left in place: " + e.Rel);
                    continue;
                }

                if (File.Exists(target) && Hash.OfFile(target) == e.OriginalSha) continue;
                if (!File.Exists(bk) || Hash.OfFile(bk) != e.OriginalSha) throw new IOException("Backup missing or altered: " + bk);
                FileOps.CopyAtomic(bk, target);
                if (Hash.OfFile(target) != e.OriginalSha) throw new IOException("Restore could not be verified: " + e.Rel);
                log("  restored: " + e.Rel);
            }

            return unknown;
        }

        // ------------------------------------------------------------------ misc

        public static void CleanIconCache()
        {
            var cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Red 5 Studios", "Firefall", "cache", "web-icons");
            if (!Directory.Exists(cache)) return;
            foreach (var f in Directory.GetFiles(cache, "*.png"))
            {
                try
                {
                    var head = new byte[8];
                    int n;
                    using (var s = File.OpenRead(f)) n = s.Read(head, 0, 8);
                    if (n > 0 && (n < 8 || head[0] != 137)) File.Delete(f);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }

        public static string DefaultAddonsRoot() =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Firefall", "Addons");
    }
}
