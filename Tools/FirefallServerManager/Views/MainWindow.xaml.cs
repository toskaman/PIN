using System;
using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FirefallServerManager.ViewModels;

namespace FirefallServerManager.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;

    public MainWindow()
    {
        InitializeComponent();

        // Discover PIN root
        var pinRoot = DiscoverPinRoot();
        PinRootText.Text = pinRoot;
        _vm = new MainViewModel(pinRoot);
        DataContext = _vm;

        try
        {
            var iconPath = Path.Combine(pinRoot, "firefall.ico");
            if (File.Exists(iconPath))
            {
                Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri(iconPath));
            }
        }
        catch {}

        Closing += (s, e) =>
        {
            var st = new System.Diagnostics.StackTrace(true);
            try
            {
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "why_closed.txt"), $"Closing invoked! Cancel={e.Cancel}\nStack:\n{st}\n");
                File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "server_manager_debug.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] MainWindow Closing event! Cancel={e.Cancel}\nStack:\n{st}\n");
            }
            catch {}
        };

        // Auto-scroll hook
        ((INotifyCollectionChanged)_vm.DisplayedLogs).CollectionChanged += OnLogsCollectionChanged;
    }

    private static string DiscoverPinRoot()
    {
        var current = AppDomain.CurrentDomain.BaseDirectory;
        var dir = new DirectoryInfo(current);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PIN.sln")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }

        return AppContext.BaseDirectory;
    }

    private void OnLogsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_vm.AutoScroll && e.Action == NotifyCollectionChangedAction.Add && LogListBox.Items.Count > 0)
        {
            Dispatcher.InvokeAsync(() =>
            {
                try
                {
                    if (_vm.AutoScroll && LogListBox.Items.Count > 0)
                    {
                        var count = LogListBox.Items.Count;
                        if (count > 0)
                        {
                            var last = LogListBox.Items[count - 1];
                            if (last != null)
                            {
                                LogListBox.ScrollIntoView(last);
                            }
                        }
                    }
                }
                catch {}
            }, System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    private void OnTabClick(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && rb.Tag is string tabTag)
        {
            _vm.SelectedTab = tabTag;
        }
    }

    private void OnConsoleInputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _vm.SendInputCommand.Execute(null);
        }
    }
}
