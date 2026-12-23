using System;
using System.IO;
using System.Linq;
using System.Text;

namespace PinLauncher
{
    internal static class Program
    {
        private static readonly object LogLock = new object();

        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Any(a => a == "--status" || a == "--install" || a == "--restore" || a == "--set-host"))
            {
                return Cli(args);
            }

            System.Windows.Forms.Application.EnableVisualStyles();   // native folder picker look
            var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnMainWindowClose };
            var window = new MainWindow();
            var shot = args.FirstOrDefault(a => a.StartsWith("--screenshot="));
            if (shot != null)
            {
                var view = args.Where(a => a.StartsWith("--view=")).Select(a => a.Substring(7)).FirstOrDefault() ?? "main";
                app.ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown;
                window.RenderPreview(shot.Substring(13), view);
                return app.Run();
            }

            return app.Run(window);
        }

        /// <summary>Headless mode used by tests and support:
        /// PinLauncher.exe --status|--install|--restore|--set-host --game=DIR [--host=ADDR] [--addons=DIR] [--out=FILE]</summary>
        private static int Cli(string[] args)
        {
            string Arg(string name) => args.Where(a => a.StartsWith("--" + name + "=")).Select(a => a.Substring(name.Length + 3)).FirstOrDefault();
            var output = new StringBuilder();
            void Out(string s)
            {
                output.AppendLine(s);
                FileLog(s);
            }

            int code = 0;
            PatchEngine eng = null;
            try
            {
                var payload = Payload.Load();
                var game = Arg("game") ?? Settings.LoadUser().Get("GamePath", GameLocator.Find());
                var addons = Arg("addons") ?? PatchEngine.DefaultAddonsRoot();
                var host = Arg("host") ?? Settings.LoadDefaults().Get("DefaultServer", "127.0.0.1");
                eng = new PatchEngine(payload, game, addons, Out);
                Out("payload=" + payload.Version + " files=" + payload.GameFiles.Count + "+" + payload.AddonFiles.Count + " game=" + eng.GameDir);
                if (args.Contains("--install")) eng.Install(host);
                if (args.Contains("--set-host")) eng.ApplyHost(host);
                if (args.Contains("--restore"))
                {
                    var unknown = eng.Restore();
                    Out("unknown_originals=" + unknown.Count);
                }
            }
            catch (Exception ex)
            {
                Out("ERROR: " + ex.GetType().Name + ": " + ex.Message);
                code = 1;
            }

            if (eng != null)
            {
                try
                {
                    var st = eng.Status();
                    Out("STATE=" + st.State);
                    Out(st.Text);
                    foreach (var d in st.Details) Out("  " + d);
                }
                catch (Exception ex)
                {
                    Out("ERROR: status: " + ex.Message);
                    code = 1;
                }
            }

            var outFile = Arg("out");
            if (outFile != null) File.WriteAllText(outFile, output.ToString(), new UTF8Encoding(false));
            return code;
        }

        public static void FileLog(string line)
        {
            try
            {
                lock (LogLock)
                {
                    Directory.CreateDirectory(Settings.UserDir);
                    var path = Path.Combine(Settings.UserDir, "launcher.log");
                    if (File.Exists(path) && new FileInfo(path).Length > 2 * 1024 * 1024) File.Delete(path);
                    File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd ") + line + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch (Exception)
            {
            }
        }
    }
}
