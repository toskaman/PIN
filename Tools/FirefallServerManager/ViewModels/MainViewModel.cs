using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FirefallServerManager.Models;
using FirefallServerManager.Services;

namespace FirefallServerManager.ViewModels;

public class MainViewModel : INotifyPropertyChanged
{
    private static readonly SolidColorBrush BrushOnline = new(Color.FromRgb(34, 197, 94));     // Emerald #22C55E
    private static readonly SolidColorBrush BrushPartial = new(Color.FromRgb(245, 158, 11));   // Amber #F59E0B
    private static readonly SolidColorBrush BrushStopped = new(Color.FromRgb(100, 116, 139));   // Slate #64748B

    static MainViewModel()
    {
        BrushOnline.Freeze();
        BrushPartial.Freeze();
        BrushStopped.Freeze();
    }

    private readonly ServerOrchestrator _orchestrator;
    private readonly DispatcherTimer _telemetryTimer;
    private readonly DispatcherTimer _logFlushTimer;
    private readonly ConcurrentQueue<LogEntry> _incomingLogQueue = new();
    private readonly List<LogEntry> _allLogsHistory = new();
    private readonly object _logsLock = new();

    private string _selectedTab = "ALL";
    private string _logFilterText = string.Empty;
    private bool _showInfo = true;
    private bool _showWarning = true;
    private bool _showError = true;
    private bool _showDebug = true;
    private bool _autoScroll = true;
    private string _consoleInput = string.Empty;
    private string _buildConfig = "Release";
    private int _healthCounter = 0;

    private string _playerSearchFilter = string.Empty;
    private bool _filterOnlineOnly;
    private PlayerModel? _selectedPlayer;

    public ObservableCollection<ServerModel> Servers => new(_orchestrator.Servers);
    public ObservableCollection<LogEntry> DisplayedLogs { get; } = new();
    public ObservableCollection<PlayerModel> Players => _orchestrator.Players;
    public ObservableCollection<PlayerModel> DisplayedPlayers { get; } = new();

    public ServerModel? WebHost => _orchestrator.Servers.FirstOrDefault(s => s.Id == "WebHostManager");
    public ServerModel? Matrix => _orchestrator.Servers.FirstOrDefault(s => s.Id == "MatrixServer");
    public ServerModel? Game => _orchestrator.Servers.FirstOrDefault(s => s.Id == "GameServer");

    public int OnlinePlayerCount => _orchestrator.OnlinePlayersCount;
    public string OnlinePlayerBadgeText => $"{OnlinePlayerCount} ONLINE";
    public string PlayersTabHeader => $"PLAYERS ({OnlinePlayerCount})";
    public int TotalCharactersCount => _orchestrator.Players.Count;
    public SolidColorBrush OnlinePlayerBrush => OnlinePlayerCount > 0 ? BrushOnline : BrushStopped;

    public ICommand StartAllCommand { get; }
    public ICommand StopAllCommand { get; }
    public ICommand RestartAllCommand { get; }
    public ICommand StartServerCommand { get; }
    public ICommand StopServerCommand { get; }
    public ICommand RestartServerCommand { get; }
    public ICommand LaunchClientCommand { get; }
    public ICommand ClearLogsCommand { get; }
    public ICommand CopyLogsCommand { get; }
    public ICommand SendInputCommand { get; }
    public ICommand OpenPinFolderCommand { get; }
    public ICommand OpenLogsFolderCommand { get; }

    public ICommand SwitchToPlayersTabCommand { get; }
    public ICommand RefreshPlayersCommand { get; }
    public ICommand CopyPlayerCoordsCommand { get; }
    public ICommand HealPlayerCommand { get; }
    public ICommand RespawnPlayerCommand { get; }
    public ICommand SelectPlayerCommand { get; }

    public MainViewModel(string pinRoot)
    {
        _orchestrator = new ServerOrchestrator(pinRoot);
        _orchestrator.LogReceived += OnLogReceived;
        _orchestrator.PlayersUpdated += OnPlayersUpdated;

        StartAllCommand = new AsyncRelayCommand(() => _orchestrator.StartAllAsync());
        StopAllCommand = new AsyncRelayCommand(() => _orchestrator.StopAllAsync());
        RestartAllCommand = new AsyncRelayCommand(() => _orchestrator.RestartAllAsync());

        StartServerCommand = new AsyncRelayCommand(async param =>
        {
            if (param is string serverId) await _orchestrator.StartServerAsync(serverId);
        });

        StopServerCommand = new AsyncRelayCommand(async param =>
        {
            if (param is string serverId) await _orchestrator.StopServerAsync(serverId);
        });

        RestartServerCommand = new AsyncRelayCommand(async param =>
        {
            if (param is string serverId) await _orchestrator.RestartServerAsync(serverId);
        });

        LaunchClientCommand = new RelayCommand(() => _orchestrator.LaunchFirefallClient());
        ClearLogsCommand = new RelayCommand(ClearLogs);
        CopyLogsCommand = new RelayCommand(CopyLogs);
        SendInputCommand = new RelayCommand(SendConsoleInput);
        OpenPinFolderCommand = new RelayCommand(() =>
        {
            try { Process.Start(new ProcessStartInfo { FileName = pinRoot, UseShellExecute = true }); } catch {}
        });
        OpenLogsFolderCommand = new RelayCommand(() => _orchestrator.OpenLogsFolder());

        SwitchToPlayersTabCommand = new RelayCommand(() => SelectedTab = "PLAYERS");
        RefreshPlayersCommand = new AsyncRelayCommand(() => _orchestrator.RefreshPlayerTelemetryAsync());
        CopyPlayerCoordsCommand = new RelayCommand(param =>
        {
            var p = param as PlayerModel ?? SelectedPlayer;
            if (p != null)
            {
                try { Clipboard.SetText($"/teleport {p.PosX:F1} {p.PosY:F1} {p.PosZ:F1}"); } catch {}
            }
        });

        HealPlayerCommand = new RelayCommand(() => _orchestrator.SendAdminCommand("healme"));
        RespawnPlayerCommand = new RelayCommand(() => _orchestrator.SendAdminCommand("respawn"));
        SelectPlayerCommand = new RelayCommand(param =>
        {
            if (param is PlayerModel p) SelectedPlayer = p;
        });

        // Telemetry loop every 500ms
        _telemetryTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _telemetryTimer.Tick += OnTelemetryTick;
        _telemetryTimer.Start();

        // High-speed batch log flusher every 75ms
        _logFlushTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(75) };
        _logFlushTimer.Tick += OnLogFlushTick;
        _logFlushTimer.Start();

        // Initial discovery
        _orchestrator.DiscoverExistingProcesses();
        UpdateAggregates();
    }

    public string SelectedTab
    {
        get => _selectedTab;
        set
        {
            if (_selectedTab != value)
            {
                _selectedTab = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsPlayersTabSelected));
                OnPropertyChanged(nameof(IsAllTabSelected));
                OnPropertyChanged(nameof(IsWebHostTabSelected));
                OnPropertyChanged(nameof(IsMatrixTabSelected));
                OnPropertyChanged(nameof(IsGameTabSelected));
                OnPropertyChanged(nameof(IsConsoleTabSelected));
                RebuildDisplayedLogs();
            }
        }
    }

    public bool IsPlayersTabSelected
    {
        get => _selectedTab == "PLAYERS";
        set
        {
            if (value && _selectedTab != "PLAYERS")
            {
                SelectedTab = "PLAYERS";
            }
        }
    }

    public bool IsAllTabSelected
    {
        get => _selectedTab == "ALL";
        set
        {
            if (value && _selectedTab != "ALL")
            {
                SelectedTab = "ALL";
            }
        }
    }

    public bool IsWebHostTabSelected
    {
        get => _selectedTab == "WebHostManager";
        set
        {
            if (value && _selectedTab != "WebHostManager")
            {
                SelectedTab = "WebHostManager";
            }
        }
    }

    public bool IsMatrixTabSelected
    {
        get => _selectedTab == "MatrixServer";
        set
        {
            if (value && _selectedTab != "MatrixServer")
            {
                SelectedTab = "MatrixServer";
            }
        }
    }

    public bool IsGameTabSelected
    {
        get => _selectedTab == "GameServer";
        set
        {
            if (value && _selectedTab != "GameServer")
            {
                SelectedTab = "GameServer";
            }
        }
    }

    public bool IsConsoleTabSelected => _selectedTab != "PLAYERS";

    public PlayerModel? SelectedPlayer
    {
        get => _selectedPlayer;
        set
        {
            if (_selectedPlayer != value)
            {
                _selectedPlayer = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasSelectedPlayer));
            }
        }
    }

    public bool HasSelectedPlayer => _selectedPlayer != null;

    public string PlayerSearchFilter
    {
        get => _playerSearchFilter;
        set
        {
            if (_playerSearchFilter != value)
            {
                _playerSearchFilter = value;
                OnPropertyChanged();
                RebuildDisplayedPlayers();
            }
        }
    }

    public bool FilterOnlineOnly
    {
        get => _filterOnlineOnly;
        set
        {
            if (_filterOnlineOnly != value)
            {
                _filterOnlineOnly = value;
                OnPropertyChanged();
                RebuildDisplayedPlayers();
            }
        }
    }

    public string LogFilterText
    {
        get => _logFilterText;
        set
        {
            if (_logFilterText != value)
            {
                _logFilterText = value;
                OnPropertyChanged();
                RebuildDisplayedLogs();
            }
        }
    }

    public bool ShowInfo
    {
        get => _showInfo;
        set
        {
            if (_showInfo != value)
            {
                _showInfo = value;
                OnPropertyChanged();
                RebuildDisplayedLogs();
            }
        }
    }

    public bool ShowWarning
    {
        get => _showWarning;
        set
        {
            if (_showWarning != value)
            {
                _showWarning = value;
                OnPropertyChanged();
                RebuildDisplayedLogs();
            }
        }
    }

    public bool ShowError
    {
        get => _showError;
        set
        {
            if (_showError != value)
            {
                _showError = value;
                OnPropertyChanged();
                RebuildDisplayedLogs();
            }
        }
    }

    public bool ShowDebug
    {
        get => _showDebug;
        set
        {
            if (_showDebug != value)
            {
                _showDebug = value;
                OnPropertyChanged();
                RebuildDisplayedLogs();
            }
        }
    }

    public bool AutoScroll
    {
        get => _autoScroll;
        set
        {
            if (_autoScroll != value)
            {
                _autoScroll = value;
                OnPropertyChanged();
            }
        }
    }

    public string ConsoleInput
    {
        get => _consoleInput;
        set
        {
            if (_consoleInput != value)
            {
                _consoleInput = value;
                OnPropertyChanged();
            }
        }
    }

    public string BuildConfig
    {
        get => _buildConfig;
        set
        {
            if (_buildConfig != value)
            {
                _buildConfig = value;
                OnPropertyChanged();
                _orchestrator.RefreshServerPaths(_buildConfig);
            }
        }
    }

    // Aggregates
    public double TotalRamMB => _orchestrator.Servers.Sum(s => s.RamWorkingSetMB);

    public string TotalRamDisplay => TotalRamMB >= 1024.0
        ? $"{TotalRamMB / 1024.0:F2} GB"
        : $"{TotalRamMB:F0} MB";

    public double TotalCpuPercent => _orchestrator.Servers.Sum(s => s.CpuPercent);

    public string TotalCpuDisplay => $"{TotalCpuPercent:F1}%";

    public int OnlineCount => _orchestrator.Servers.Count(s => s.IsOnline);

    public string StackStatusText => OnlineCount switch
    {
        3 => "3/3 ONLINE (NOMINAL)",
        0 => "ALL STOPPED",
        _ => $"{OnlineCount}/3 PARTIAL"
    };

    public SolidColorBrush StackStatusBrush => OnlineCount switch
    {
        3 => BrushOnline,
        0 => BrushStopped,
        _ => BrushPartial
    };

    public string StackUptimeDisplay
    {
        get
        {
            var earliest = _orchestrator.Servers
                .Where(s => s.IsOnline && s.StartTime.HasValue)
                .Select(s => s.StartTime!.Value)
                .DefaultIfEmpty(DateTime.MinValue)
                .Min();

            if (earliest == DateTime.MinValue) return "--:--:--";
            var diff = DateTime.Now - earliest;
            var days = (int)diff.TotalDays;
            return days > 0
                ? $"{days}d {diff.Hours:D2}:{diff.Minutes:D2}:{diff.Seconds:D2}"
                : $"{diff.Hours:D2}:{diff.Minutes:D2}:{diff.Seconds:D2}";
        }
    }

    private void OnLogReceived(LogEntry entry)
    {
        _incomingLogQueue.Enqueue(entry);
    }

    private void OnTelemetryTick(object? sender, EventArgs e)
    {
        _orchestrator.UpdateTelemetry();
        UpdateAggregates();

        _healthCounter++;
        if (_healthCounter >= 6) // Check health every 3s
        {
            _healthCounter = 0;
            _ = _orchestrator.CheckHealthAsync();
        }
    }

    private void UpdateAggregates()
    {
        OnPropertyChanged(nameof(TotalRamDisplay));
        OnPropertyChanged(nameof(TotalCpuDisplay));
        OnPropertyChanged(nameof(OnlineCount));
        OnPropertyChanged(nameof(StackStatusText));
        OnPropertyChanged(nameof(StackStatusBrush));
        OnPropertyChanged(nameof(StackUptimeDisplay));
        OnPropertyChanged(nameof(WebHost));
        OnPropertyChanged(nameof(Matrix));
        OnPropertyChanged(nameof(Game));
        OnPropertyChanged(nameof(OnlinePlayerCount));
        OnPropertyChanged(nameof(OnlinePlayerBadgeText));
        OnPropertyChanged(nameof(PlayersTabHeader));
        OnPropertyChanged(nameof(TotalCharactersCount));
        OnPropertyChanged(nameof(OnlinePlayerBrush));
    }

    private void OnPlayersUpdated()
    {
        RebuildDisplayedPlayers();
        OnPropertyChanged(nameof(OnlinePlayerCount));
        OnPropertyChanged(nameof(OnlinePlayerBadgeText));
        OnPropertyChanged(nameof(PlayersTabHeader));
        OnPropertyChanged(nameof(TotalCharactersCount));
        OnPropertyChanged(nameof(OnlinePlayerBrush));
    }

    public void RebuildDisplayedPlayers()
    {
        var query = _orchestrator.Players.AsEnumerable();

        if (FilterOnlineOnly)
        {
            query = query.Where(p => p.IsOnline);
        }

        if (!string.IsNullOrWhiteSpace(PlayerSearchFilter))
        {
            query = query.Where(p =>
                p.Name.Contains(PlayerSearchFilter, StringComparison.OrdinalIgnoreCase) ||
                p.UniqueName.Contains(PlayerSearchFilter, StringComparison.OrdinalIgnoreCase) ||
                p.FrameName.Contains(PlayerSearchFilter, StringComparison.OrdinalIgnoreCase) ||
                p.NearestLandmark.Contains(PlayerSearchFilter, StringComparison.OrdinalIgnoreCase));
        }

        var list = query.ToList();

        // In-place sync to preserve UI selection and eliminate ListBox thrashing
        for (int i = DisplayedPlayers.Count - 1; i >= 0; i--)
        {
            if (!list.Contains(DisplayedPlayers[i]))
            {
                DisplayedPlayers.RemoveAt(i);
            }
        }

        for (int i = 0; i < list.Count; i++)
        {
            var item = list[i];
            var currentIndex = DisplayedPlayers.IndexOf(item);
            if (currentIndex < 0)
            {
                if (i <= DisplayedPlayers.Count)
                    DisplayedPlayers.Insert(i, item);
                else
                    DisplayedPlayers.Add(item);
            }
            else if (currentIndex != i && i < DisplayedPlayers.Count)
            {
                DisplayedPlayers.Move(currentIndex, i);
            }
        }

        if (SelectedPlayer == null || !DisplayedPlayers.Contains(SelectedPlayer))
        {
            SelectedPlayer = DisplayedPlayers.FirstOrDefault();
        }
    }

    private void OnLogFlushTick(object? sender, EventArgs e)
    {
        if (_incomingLogQueue.IsEmpty) return;

        var newEntries = new List<LogEntry>();
        while (_incomingLogQueue.TryDequeue(out var entry))
        {
            newEntries.Add(entry);
        }

        if (newEntries.Count == 0) return;

        lock (_logsLock)
        {
            _allLogsHistory.AddRange(newEntries);
            if (_allLogsHistory.Count > 10000)
            {
                _allLogsHistory.RemoveRange(0, _allLogsHistory.Count - 8000);
            }
        }

        foreach (var entry in newEntries)
        {
            if (MatchesFilter(entry))
            {
                DisplayedLogs.Add(entry);
            }
        }

        while (DisplayedLogs.Count > 4000)
        {
            DisplayedLogs.RemoveAt(0);
        }
    }

    private bool MatchesFilter(LogEntry entry)
    {
        if (SelectedTab != "ALL" && !string.Equals(entry.ServerId, SelectedTab, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (entry.Level == LogLevel.Info && !ShowInfo) return false;
        if (entry.Level == LogLevel.Warning && !ShowWarning) return false;
        if (entry.Level == LogLevel.Error && !ShowError) return false;
        if (entry.Level == LogLevel.Debug && !ShowDebug) return false;

        if (!string.IsNullOrWhiteSpace(LogFilterText))
        {
            if (!entry.Message.Contains(LogFilterText, StringComparison.OrdinalIgnoreCase) &&
                !entry.ServerTag.Contains(LogFilterText, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private void RebuildDisplayedLogs()
    {
        DisplayedLogs.Clear();
        lock (_logsLock)
        {
            var filtered = _allLogsHistory.Where(MatchesFilter).TakeLast(4000);
            foreach (var item in filtered)
            {
                DisplayedLogs.Add(item);
            }
        }
    }

    private void ClearLogs()
    {
        lock (_logsLock)
        {
            _allLogsHistory.Clear();
        }
        DisplayedLogs.Clear();
    }

    private void CopyLogs()
    {
        try
        {
            var sb = new StringBuilder();
            foreach (var log in DisplayedLogs)
            {
                sb.AppendLine(log.FullFormattedText);
            }
            Clipboard.SetText(sb.ToString());
        }
        catch {}
    }

    private void SendConsoleInput()
    {
        if (string.IsNullOrWhiteSpace(ConsoleInput)) return;

        var targetServer = SelectedTab == "ALL" ? "GameServer" : SelectedTab;
        _orchestrator.SendInputToServer(targetServer, ConsoleInput.Trim());
        ConsoleInput = string.Empty;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
