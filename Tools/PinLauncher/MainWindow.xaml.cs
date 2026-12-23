using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WinForms = System.Windows.Forms;

namespace PinLauncher
{
    public partial class MainWindow : Window
    {
        private static readonly Color Crystite = Color.FromRgb(0x5E, 0xF0, 0xE0);
        private static readonly Color Flare = Color.FromRgb(0xFF, 0xB5, 0x47);
        private static readonly Color Danger = Color.FromRgb(0xFF, 0x7A, 0x7A);
        private static readonly Color Faint = Color.FromRgb(0x6E, 0x66, 0x90);

        private readonly Settings user = Settings.LoadUser();
        private readonly Settings defaults = Settings.LoadDefaults();
        private readonly List<string> log = new List<string>();
        private readonly DispatcherTimer serverTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        private readonly DispatcherTimer toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.2) };
        private readonly bool motion = SystemParameters.ClientAreaAnimation;
        private Payload payload;
        private GameState state = GameState.Busy;
        private bool busy;
        private bool serverOnline;
        private string busyVerb = "";
        private TaskCompletionSource<bool> dialog;

        public MainWindow()
        {
            InitializeComponent();
            var name = defaults.Get("ServerName", "PIN");
            Title = name + " Launcher";
            WindowLabel.Text = name + " Launcher";
            Wordmark.Text = name;
            Tagline.Text = defaults.Get("ServerTagline", "Pirate Intelligence Network");
            Lede.Text = defaults.Get("ServerLede", "Firefall 1.7 is back online on a community server.");
            Wordmark.Foreground = BuildMeldingBrush();
            if (motion) DriftStorm();

            SourceInitialized += (s, e) => RoundCorners();
            Loaded += async (s, e) => await InitAsync();
            serverTimer.Tick += async (s, e) =>
            {
                if (!busy && Overlay.Visibility != Visibility.Visible) await CheckServerAsync(false);
            };
            toastTimer.Tick += (s, e) => HideToast();
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape && Overlay.Visibility == Visibility.Visible) CloseDialog(false);
            };
        }

        private string Host => HostBox.Text.Trim();

        private string GameDir => GameBox.Text.Trim();

        // ------------------------------------------------------------------ look

        /// <summary>The wordmark is a window onto the Melding: violet, rift magenta and crystite drifting inside the letters.</summary>
        private Brush BuildMeldingBrush()
        {
            var group = new DrawingGroup();
            var rect = new RectangleGeometry(new Rect(0, 0, 1, 1));
            group.Children.Add(new GeometryDrawing(new LinearGradientBrush(Color.FromRgb(0xF6, 0xF2, 0xFF), Color.FromRgb(0xC9, 0xB6, 0xFF), 90), null, rect));
            group.Children.Add(new GeometryDrawing(Blob(Color.FromArgb(0xE0, 0x9B, 0x5C, 0xFF), new Point(0.2, 0.9), new Point(0.75, 0.75), 0.55, 11), null, rect));
            group.Children.Add(new GeometryDrawing(Blob(Color.FromArgb(0xC8, 0xFF, 0x4F, 0xA3), new Point(0.85, 0.2), new Point(0.35, 0.95), 0.45, 14), null, rect));
            group.Children.Add(new GeometryDrawing(Blob(Color.FromArgb(0xB0, 0x5E, 0xF0, 0xE0), new Point(0.05, 0.1), new Point(0.6, 0.15), 0.4, 9), null, rect));
            return new DrawingBrush(group) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, 1, 1) };
        }

        private Brush Blob(Color c, Point from, Point to, double radius, double seconds)
        {
            var b = new RadialGradientBrush
            {
                Center = from,
                GradientOrigin = from,
                RadiusX = radius,
                RadiusY = radius * 1.4,
                GradientStops = { new GradientStop(c, 0), new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1) },
            };
            if (motion)
            {
                var a = new PointAnimation(from, to, TimeSpan.FromSeconds(seconds)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
                b.BeginAnimation(RadialGradientBrush.CenterProperty, a);
                b.BeginAnimation(RadialGradientBrush.GradientOriginProperty, a);
            }

            return b;
        }

        private void DriftStorm()
        {
            void Drift(UIElement e, double dx, double dy, double seconds)
            {
                var t = (TranslateTransform)e.RenderTransform;
                var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
                t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, dx, TimeSpan.FromSeconds(seconds)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease });
                t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, dy, TimeSpan.FromSeconds(seconds * 1.3)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease });
            }

            Drift(StormA, -70, 30, 26);
            Drift(StormB, 60, -40, 21);
            Drift(StormC, 80, -20, 30);
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        private void RoundCorners()
        {
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                int round = 2;   // DWMWCP_ROUND, Windows 11
                DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));
                int dark = 1;    // dark title/frame for system UI
                DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
            }
            catch (Exception)
            {
                // Windows 10: square corners
            }
        }

        // ------------------------------------------------------------------ startup

        private async Task InitAsync()
        {
            try
            {
                payload = Payload.Load();
                VersionText.Text = "Patch " + ShortVersion(payload.Version);
                Log("Launcher " + typeof(MainWindow).Assembly.GetName().Version + ", patch " + payload.Version + " (" + (payload.GameFiles.Count + payload.AddonFiles.Count) + " files)");
            }
            catch (Exception ex)
            {
                Log("Error: " + ex.Message);
                VersionText.Text = "No patch embedded";
            }

            HostBox.Text = user.Get("ServerHost", defaults.Get("DefaultServer", "127.0.0.1"));
            CloseOnLaunch.IsChecked = user.Get("CloseOnLaunch", "0") == "1";
            var game = user.Get("GamePath");
            if (!PatchEngine.LooksLikeGame(game))
            {
                game = await Task.Run(() => GameLocator.Find());
                if (game.Length > 0) Log("Found Firefall in " + game);
            }

            SetGamePath(game);
            await Task.WhenAll(RefreshAsync(), CheckServerAsync(false));
            serverTimer.Start();
        }

        /// <summary>Long paths show their end (the part that tells folders apart), full path in the tooltip.</summary>
        private void SetGamePath(string path)
        {
            GameBox.Text = path;
            GameBox.ToolTip = string.IsNullOrEmpty(path) ? "The folder that contains system\\bin\\FirefallClient.exe" : path;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                GameBox.CaretIndex = GameBox.Text.Length;
                GameBox.ScrollToHorizontalOffset(double.MaxValue);
            }), DispatcherPriority.Loaded);
        }

        private static string ShortVersion(string v)
        {
            var dash = v.IndexOf('-');
            return dash > 0 ? v.Substring(0, dash) : v;
        }

        private PatchEngine Engine() => new PatchEngine(payload, GameDir, PatchEngine.DefaultAddonsRoot(), Log);

        // ------------------------------------------------------------------ state

        private async Task RefreshAsync()
        {
            if (payload == null)
            {
                SetGame(GameState.NotFound, "Patch missing", "This launcher was built without the patch. Download it again from the server's page.");
                return;
            }

            if (busy) return;
            var dir = GameDir;
            var eng = Engine();   // built on the UI thread: it reads the text boxes
            StatusReport r;
            try
            {
                r = await Task.Run(() => eng.Status());
            }
            catch (Exception ex)
            {
                r = new StatusReport { State = GameState.NotFound, Title = "Game folder not found", Text = ex.Message };
            }

            if (dir != GameDir) return;
            if (r.Title != GameTitle.Text) Log(r.Title + ". " + r.Text);
            SetGame(r.State, r.Title, r.Text);
            foreach (var d in r.Details.Take(8)) Log("  " + d);
            if (r.State != GameState.NotFound)
            {
                user.Set("GamePath", dir);
                SaveUser();
            }
        }

        private void SetGame(GameState s, string title, string detail)
        {
            state = s;
            GameTitle.Text = title;
            GameDetail.Text = detail;
            GameDot.Fill = new SolidColorBrush(s == GameState.Installed ? Crystite : s == GameState.NotFound || s == GameState.UnknownVersion ? Danger : Flare);
            PlayLabel.Text =
                s == GameState.NotFound ? "Find game" :
                s == GameState.UnknownVersion ? "Unsupported" :
                s == GameState.Installed ? "Play" :
                s == GameState.UpdateAvailable ? "Update and play" :
                s == GameState.Damaged ? "Repair and play" :
                "Install and play";
            PlayGlyph.Visibility = s == GameState.Installed ? Visibility.Visible : Visibility.Collapsed;
            PlayHint.Text =
                s == GameState.Installed ? "Connects to " + (Host.Length > 0 ? Host : "the server") + "." :
                s == GameState.NotFound ? "Point the launcher at your Firefall folder." :
                s == GameState.UnknownVersion ? "This launcher only patches the Firefall 1.7 (prod-1962) client." :
                "Your original files are backed up first. You can restore them at any time.";
            UpdateControls();
        }

        private void UpdateControls()
        {
            var gameOk = state != GameState.NotFound && state != GameState.UnknownVersion && state != GameState.Busy;
            PlayButton.IsEnabled = !busy && state != GameState.UnknownVersion && state != GameState.Busy;
            RepairButton.IsEnabled = !busy && payload != null && gameOk && state != GameState.Original;
            RestoreButton.IsEnabled = !busy && gameOk && state != GameState.Original;
            BackupButton.IsEnabled = !busy && Directory.Exists(Path.Combine(GameDir, PatchEngine.BackupFolder));
            GameBox.IsEnabled = HostBox.IsEnabled = !busy;
        }

        private async Task<bool> CheckServerAsync(bool announce)
        {
            if (!PatchEngine.IsValidHost(Host))
            {
                SetServer(false, "Server address missing", "Enter the address you were given, like play.example.org.", Danger);
                return false;
            }

            var host = Host;
            if (announce) SetServer(false, "Checking the server", host, Faint);
            var ms = await Task.Run(() => Ping(host, 4400, 3000));
            if (host != Host) return ms >= 0;
            if (announce || ms >= 0 != serverOnline) Log(ms >= 0 ? "Server " + host + " online, " + ms + " ms" : "Server " + host + " unreachable on port 4400");
            if (ms >= 0) SetServer(true, "Server online", host + ", " + ms + " ms", Crystite);
            else SetServer(false, "Server unreachable", host + " does not answer on port 4400.", Danger);
            return ms >= 0;
        }

        private void SetServer(bool online, string title, string detail, Color dot)
        {
            ServerTitle.Text = title;
            ServerDetail.Text = detail;
            ServerDot.Fill = new SolidColorBrush(dot);
            if (online == serverOnline) return;
            serverOnline = online;
            var scale = (ScaleTransform)ServerPulse.RenderTransform;
            if (online && motion)
            {
                var d = TimeSpan.FromSeconds(2.2);
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 2.8, d) { RepeatBehavior = RepeatBehavior.Forever });
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, 2.8, d) { RepeatBehavior = RepeatBehavior.Forever });
                ServerPulse.BeginAnimation(OpacityProperty, new DoubleAnimation(0.55, 0, d) { RepeatBehavior = RepeatBehavior.Forever });
            }
            else
            {
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                ServerPulse.BeginAnimation(OpacityProperty, null);
                ServerPulse.Opacity = 0;
            }
        }

        private static int Ping(string host, int port, int timeoutMs)
        {
            try
            {
                var sw = Stopwatch.StartNew();
                using (var c = new TcpClient())
                {
                    var t = c.ConnectAsync(host, port);
                    return t.Wait(timeoutMs) && c.Connected ? (int)Math.Max(1, sw.ElapsedMilliseconds) : -1;
                }
            }
            catch (Exception)
            {
                return -1;
            }
        }

        // ------------------------------------------------------------------ work

        private static bool GameRunning() => Process.GetProcessesByName("FirefallClient").Length > 0;

        private void SetBusy(bool on, string verb)
        {
            busy = on;
            busyVerb = verb;
            PlayButton.Tag = on ? "busy" : null;
            PlayLabelPanel.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            PlayPercent.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (on)
            {
                SetProgress(0);
                PlayHint.Text = "Backing up your files first. Keep the launcher open.";
            }
            else
            {
                PlayProgress.BeginAnimation(WidthProperty, null);
                PlayProgress.Width = 0;
            }
            UpdateControls();
        }

        private void SetProgress(double v)
        {
            PlayPercent.Text = busyVerb + " " + (int)Math.Round(v * 100) + "%";
            var target = Math.Max(0, (PlayButton.ActualWidth - 2) * v);
            if (motion) PlayProgress.BeginAnimation(WidthProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(180)));
            else PlayProgress.Width = target;
        }

        private async Task<bool> RunAsync(string verb, Action<PatchEngine> action, bool needsHost)
        {
            if (needsHost && !PatchEngine.IsValidHost(Host))
            {
                await ShowDialogAsync("Server address missing", "Enter the server address before installing the patch.", "OK", null);
                HostBox.Focus();
                return false;
            }

            if (GameRunning())
            {
                await ShowDialogAsync("Firefall is running", "Close the game first. Its files can't be changed while it runs.", "OK", null);
                return false;
            }

            SetBusy(true, verb);
            Log("== " + verb);
            var eng = Engine();
            eng.Progress = v => Dispatcher.BeginInvoke(new Action(() => SetProgress(v)));
            var ok = false;
            try
            {
                await Task.Run(() => action(eng));
                user.Set("ServerHost", Host);
                SaveUser();
                ok = true;
            }
            catch (UnauthorizedAccessException ex)
            {
                Log("Error: access denied (" + ex.Message + ")");
                SetBusy(false, "");
                if (await ShowDialogAsync("Windows blocked the change", "The launcher can't write to the Firefall folder. Restart it as administrator to continue.", "Restart as administrator", "Cancel"))
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName) { Verb = "runas", UseShellExecute = true });
                        Close();
                    }
                    catch (Exception)
                    {
                        // elevation declined
                    }
                }
            }
            catch (Exception ex)
            {
                Log("Error: " + ex.Message);
                SetBusy(false, "");
                await ShowDialogAsync(verb + " failed", ex.Message + "\n\nNothing else was changed. Details are in the activity log.", "OK", null);
            }
            finally
            {
                if (busy) SetBusy(false, "");
            }

            await RefreshAsync();
            return ok;
        }

        // ------------------------------------------------------------------ actions

        private async void OnPlay(object sender, RoutedEventArgs e)
        {
            if (busy) return;
            if (state == GameState.NotFound)
            {
                Browse();
                await RefreshAsync();
                return;
            }

            if (GameRunning())
            {
                Toast("Firefall is already running", Flare);
                return;
            }

            if (state != GameState.Installed)
            {
                if (!await RunAsync("Installing", eng => eng.Install(Host), true) || state != GameState.Installed) return;
                Toast("Patch installed", Crystite);
            }

            var m = Engine().LoadManifest();
            if (m != null && !string.Equals(m.Host, Host, StringComparison.OrdinalIgnoreCase))
            {
                if (!await RunAsync("Switching server", eng => eng.ApplyHost(Host), true)) return;
            }

            if (!await CheckServerAsync(true)
                && !await ShowDialogAsync("Server unreachable", Host + " does not answer on port 4400. It may be offline or the address may be wrong.", "Play anyway", "Cancel"))
            {
                return;
            }

            try
            {
                PatchEngine.CleanIconCache();
                var exe = Path.Combine(GameDir, "system", "bin", "FirefallClient.exe");
                Process.Start(new ProcessStartInfo(exe, "--host=" + Host) { WorkingDirectory = GameDir, UseShellExecute = false });
                Log("Started Firefall on " + Host);
                user.Set("ServerHost", Host);
                user.Set("CloseOnLaunch", CloseOnLaunch.IsChecked == true ? "1" : "0");
                SaveUser();
                if (CloseOnLaunch.IsChecked == true) Close();
                else Toast("Firefall started", Crystite);
            }
            catch (Exception ex)
            {
                Log("Error: " + ex.Message);
                await ShowDialogAsync("Firefall didn't start", ex.Message, "OK", null);
            }
        }

        private async void OnRepair(object sender, RoutedEventArgs e)
        {
            if (await RunAsync("Repairing", eng => eng.Install(Host), true)) Toast("Patch repaired", Crystite);
        }

        private async void OnRestore(object sender, RoutedEventArgs e)
        {
            if (!await ShowDialogAsync(
                    "Restore the original game?",
                    "Every file the patch replaced goes back to its original version, and the PIN addons are removed. Firefall won't connect to " + (Host.Length > 0 ? Host : "the server") + " until you install the patch again.",
                    "Restore",
                    "Cancel",
                    destructive: true))
            {
                return;
            }

            List<string> unknown = null;
            if (!await RunAsync("Restoring", eng => unknown = eng.Restore(), false)) return;
            Toast("Original game restored", Crystite);
            if (unknown != null && unknown.Count > 0)
            {
                await ShowDialogAsync(
                    unknown.Count + " files kept",
                    "These files were changed before you used this launcher, so their originals aren't known. To get them back, use Steam: Firefall > Properties > Installed files > Verify integrity.",
                    "OK",
                    null);
            }
        }

        private void OnOpenBackups(object sender, RoutedEventArgs e)
        {
            var dir = Path.Combine(GameDir, PatchEngine.BackupFolder);
            if (Directory.Exists(dir)) Process.Start("explorer.exe", "\"" + dir + "\"");
        }

        private async void OnBrowse(object sender, RoutedEventArgs e)
        {
            Browse();
            await RefreshAsync();
        }

        private void Browse()
        {
            using (var d = new WinForms.FolderBrowserDialog { Description = "Choose your Firefall folder (the one that contains \"system\")", ShowNewFolderButton = false })
            {
                if (Directory.Exists(GameDir)) d.SelectedPath = GameDir;
                if (d.ShowDialog() != WinForms.DialogResult.OK) return;
                var path = d.SelectedPath;
                for (int i = 0; i < 3 && !PatchEngine.LooksLikeGame(path) && Path.GetDirectoryName(path) != null; i++)
                {
                    var up = Path.GetDirectoryName(path);
                    if (PatchEngine.LooksLikeGame(up))
                    {
                        path = up;
                        break;
                    }

                    path = up;
                }

                SetGamePath(PatchEngine.LooksLikeGame(path) ? path : d.SelectedPath);
            }
        }

        private async void OnDetect(object sender, RoutedEventArgs e)
        {
            var found = await Task.Run(() => GameLocator.Find());
            if (found.Length == 0)
            {
                Toast("Firefall wasn't found. Choose the folder instead.", Flare);
                return;
            }

            SetGamePath(found);
            Toast("Found Firefall", Crystite);
            await RefreshAsync();
        }

        private async void OnGameBoxLeave(object sender, KeyboardFocusChangedEventArgs e) => await RefreshAsync();

        private async void OnTestServer(object sender, RoutedEventArgs e) => await CheckServerAsync(true);

        private async void OnHostKey(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            await CheckServerAsync(true);
        }

        private void OnPrivacy(object sender, RoutedEventArgs e) => OpenServerPage("/legal/privacy");

        private void OnTerms(object sender, RoutedEventArgs e) => OpenServerPage("/legal/terms");

        private void OpenServerPage(string path)
        {
            if (!PatchEngine.IsValidHost(Host)) return;
            try
            {
                Process.Start("http://" + Host + ":4402" + path);
            }
            catch (Exception ex)
            {
                Log("Error: " + ex.Message);
            }
        }

        private async void OnShowLog(object sender, RoutedEventArgs e)
        {
            LogText.Text = log.Count == 0 ? "Nothing yet." : string.Join("\n", log);
            LogFrame.Visibility = Visibility.Visible;
            DialogCard.Width = 660;
            var copy = await ShowDialogAsync("Activity log", "A copy is kept in %LOCALAPPDATA%\\PIN Launcher\\launcher.log.", "Close", "Copy");
            LogFrame.Visibility = Visibility.Collapsed;
            DialogCard.Width = 460;
            if (!copy)
            {
                try
                {
                    Clipboard.SetText(LogText.Text);
                    Toast("Log copied", Crystite);
                }
                catch (Exception)
                {
                }
            }
        }

        // ------------------------------------------------------------------ dialog and toast

        private Task<bool> ShowDialogAsync(string title, string message, string primary, string secondary, bool destructive = false)
        {
            dialog?.TrySetResult(false);
            dialog = new TaskCompletionSource<bool>();
            DialogTitle.Text = title;
            DialogMessage.Text = message;
            DialogPrimary.Content = primary;
            DialogPrimary.Style = (Style)FindResource(destructive ? "Destructive" : "Primary");
            DialogSecondary.Content = secondary ?? "";
            DialogSecondary.Visibility = secondary == null ? Visibility.Collapsed : Visibility.Visible;
            Overlay.Visibility = Visibility.Visible;
            var d = TimeSpan.FromMilliseconds(motion ? 160 : 1);
            Overlay.BeginAnimation(OpacityProperty, new DoubleAnimation(1, d));
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            DialogScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.96, 1, d) { EasingFunction = ease });
            DialogScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.96, 1, d) { EasingFunction = ease });
            (secondary != null && destructive ? DialogSecondary : DialogPrimary).Focus();
            return dialog.Task;
        }

        private void CloseDialog(bool result)
        {
            var anim = new DoubleAnimation(0, TimeSpan.FromMilliseconds(motion ? 120 : 1));
            anim.Completed += (s, e) =>
            {
                if (Overlay.Opacity < 0.01) Overlay.Visibility = Visibility.Collapsed;
            };
            Overlay.BeginAnimation(OpacityProperty, anim);
            dialog?.TrySetResult(result);
        }

        private void OnDialogPrimary(object sender, RoutedEventArgs e) => CloseDialog(true);

        private void OnDialogSecondary(object sender, RoutedEventArgs e) => CloseDialog(false);

        private void OnScrimClick(object sender, MouseButtonEventArgs e) => CloseDialog(false);

        private void Toast(string text, Color dot)
        {
            ToastText.Text = text;
            ToastDot.Fill = new SolidColorBrush(dot);
            var d = TimeSpan.FromMilliseconds(motion ? 180 : 1);
            ToastCard.BeginAnimation(OpacityProperty, new DoubleAnimation(1, d));
            ToastShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, d) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            toastTimer.Stop();
            toastTimer.Start();
        }

        private void HideToast()
        {
            toastTimer.Stop();
            var d = TimeSpan.FromMilliseconds(motion ? 220 : 1);
            ToastCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, d));
            ToastShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, d));
        }

        // ------------------------------------------------------------------ chrome

        private void OnDragWindow(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        }

        private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

        private void OnClose(object sender, RoutedEventArgs e) => Close();

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (busy)
            {
                e.Cancel = true;
                Toast("Wait for the current step to finish", Flare);
                return;
            }

            user.Set("CloseOnLaunch", CloseOnLaunch.IsChecked == true ? "1" : "0");
            if (PatchEngine.IsValidHost(Host)) user.Set("ServerHost", Host);
            SaveUser();
            base.OnClosing(e);
        }

        private void SaveUser()
        {
            try
            {
                user.Save();
            }
            catch (Exception)
            {
            }
        }

        private void Log(string msg)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action<string>(Log), msg);
                return;
            }

            var line = DateTime.Now.ToString("HH:mm:ss") + "  " + msg;
            log.Add(line);
            if (log.Count > 500) log.RemoveAt(0);
            Program.FileLog(line);
        }

        // ------------------------------------------------------------------ off-screen preview

        /// <summary>Renders the window into a PNG without showing it on the desktop. view: main | busy | dialog | log.</summary>
        internal void RenderPreview(string png, string view)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = -20000;
            Top = -20000;
            ShowInTaskbar = false;
            ShowActivated = false;
            Show();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                Sky.Freeze(0.42);
                if (view == "busy")
                {
                    SetBusy(true, "Installing");
                    PlayProgress.BeginAnimation(WidthProperty, null);
                    PlayPercent.Text = "Installing 62%";
                    PlayProgress.Width = (PlayButton.ActualWidth - 2) * 0.62;
                }
                else if (view == "dialog")
                {
                    OnRestore(this, null);
                }
                else if (view == "log")
                {
                    OnShowLog(this, null);
                }
                else if (view == "toast")
                {
                    Toast("Patch installed", Crystite);
                }

                var settle = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.8) };
                settle.Tick += (s2, e2) =>
                {
                    settle.Stop();
                    Root.UpdateLayout();
                    const double scale = 1.5;
                    var rtb = new RenderTargetBitmap((int)(Root.ActualWidth * scale), (int)(Root.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                    rtb.Render(Root);
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(rtb));
                    using (var f = File.Create(png)) enc.Save(f);
                    dialog?.TrySetResult(false);
                    Application.Current.Shutdown();
                };
                settle.Start();
            };
            timer.Start();
        }
    }
}
