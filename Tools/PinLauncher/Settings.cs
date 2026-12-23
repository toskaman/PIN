using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PinLauncher
{
    /// <summary>key=value file. Server defaults: embedded defaults.ini, overridden by PinLauncher.ini next to the exe.
    /// Per-user choices: %LOCALAPPDATA%\PIN Launcher\settings.ini.</summary>
    internal sealed class Settings
    {
        private readonly Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly string path;

        private Settings(string path)
        {
            this.path = path;
        }

        public static string UserDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PIN Launcher");

        public static Settings LoadUser()
        {
            var s = new Settings(Path.Combine(UserDir, "settings.ini"));
            s.Parse(File.Exists(s.path) ? File.ReadAllText(s.path, Encoding.UTF8) : "");
            return s;
        }

        public static Settings LoadDefaults()
        {
            var s = new Settings(null);
            using (var r = Assembly.GetExecutingAssembly().GetManifestResourceStream("defaults.ini"))
            {
                if (r != null)
                {
                    using (var sr = new StreamReader(r, Encoding.UTF8)) s.Parse(sr.ReadToEnd());
                }
            }

            var external = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "PinLauncher.ini");
            if (File.Exists(external)) s.Parse(File.ReadAllText(external, Encoding.UTF8));
            return s;
        }

        public string Get(string key, string fallback = "") =>
            values.TryGetValue(key, out var v) && v.Length > 0 ? v : fallback;

        public void Set(string key, string value) => values[key] = value ?? "";

        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, string.Join("\r\n", values.Select(kv => kv.Key + "=" + kv.Value)) + "\r\n", new UTF8Encoding(false));
        }

        private void Parse(string text)
        {
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#") || line.StartsWith("[")) continue;
                var i = line.IndexOf('=');
                if (i <= 0) continue;
                values[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim().Trim('"');
            }
        }
    }

    internal static class GameLocator
    {
        public static string Find()
        {
            foreach (var c in Candidates())
            {
                try
                {
                    if (PatchEngine.LooksLikeGame(c)) return Path.GetFullPath(c);
                }
                catch (ArgumentException)
                {
                }
            }

            return "";
        }

        private static IEnumerable<string> Candidates()
        {
            var libraries = new List<string>();
            foreach (var steam in SteamRoots())
            {
                libraries.Add(steam);
                var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
                if (!File.Exists(vdf)) continue;
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                {
                    libraries.Add(m.Groups[1].Value.Replace("\\\\", "\\"));
                }
            }

            foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
            {
                libraries.Add(Path.Combine(drive.Name, "SteamLibrary"));
                libraries.Add(Path.Combine(drive.Name, "Steam"));
            }

            foreach (var lib in libraries.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                yield return Path.Combine(lib, "steamapps", "common", "Firefall");
            }

            var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            yield return Path.Combine(pf86, "Red 5 Studios", "Firefall");
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Red 5 Studios", "Firefall");
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
            {
                yield return Path.Combine(drive.Name, "Firefall");
                yield return Path.Combine(drive.Name, "Games", "Firefall");
            }
        }

        private static IEnumerable<string> SteamRoots()
        {
            var list = new List<string>();
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                {
                    if (k?.GetValue("SteamPath") is string p) list.Add(p.Replace('/', '\\'));
                }

                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam"))
                {
                    if (k?.GetValue("InstallPath") is string p) list.Add(p);
                }
            }
            catch (Exception)
            {
                // registry not readable: fall back to the usual folders
            }

            list.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));
            return list.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase);
        }
    }
}
