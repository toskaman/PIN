using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace FirefallServerManager.Models;

public class ServerModel : INotifyPropertyChanged
{
    private static readonly SolidColorBrush BrushOnline = new(Color.FromRgb(34, 197, 94));     // Emerald #22C55E
    private static readonly SolidColorBrush BrushStarting = new(Color.FromRgb(245, 158, 11));   // Amber #F59E0B
    private static readonly SolidColorBrush BrushStopped = new(Color.FromRgb(100, 116, 139));   // Slate #64748B
    private static readonly SolidColorBrush BrushStopping = new(Color.FromRgb(239, 68, 68));    // Red #EF4444
    private static readonly SolidColorBrush BrushCrashed = new(Color.FromRgb(220, 38, 38));     // Crimson #DC2626

    private static readonly SolidColorBrush BgOnline = new(Color.FromArgb(40, 34, 197, 94));
    private static readonly SolidColorBrush BgStarting = new(Color.FromArgb(40, 245, 158, 11));
    private static readonly SolidColorBrush BgStopped = new(Color.FromArgb(40, 100, 116, 139));
    private static readonly SolidColorBrush BgStopping = new(Color.FromArgb(40, 239, 68, 68));
    private static readonly SolidColorBrush BgCrashed = new(Color.FromArgb(40, 220, 38, 38));

    static ServerModel()
    {
        BrushOnline.Freeze();
        BrushStarting.Freeze();
        BrushStopped.Freeze();
        BrushStopping.Freeze();
        BrushCrashed.Freeze();
        BgOnline.Freeze();
        BgStarting.Freeze();
        BgStopped.Freeze();
        BgStopping.Freeze();
        BgCrashed.Freeze();
    }

    private ServerStatus _status = ServerStatus.Stopped;
    private int? _pid;
    private double _cpuPercent;
    private double _ramWorkingSetMB;
    private double _ramPeakMB;
    private DateTime? _startTime;
    private TimeSpan _uptime;
    private int _threadCount;
    private string _healthMessage = "Hors ligne";

    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public required string Subtitle { get; init; }
    public required string Tag { get; init; }
    public required string ExePath { get; set; }
    public required string WorkingDirectory { get; set; }
    public int DelayAfterStartSeconds { get; init; }
    public string ExpectedPorts { get; init; } = string.Empty;

    public ServerStatus Status
    {
        get => _status;
        set
        {
            if (_status != value)
            {
                _status = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(StatusBrush));
                OnPropertyChanged(nameof(StatusBadgeBackground));
                OnPropertyChanged(nameof(IsOnline));
                OnPropertyChanged(nameof(CanStart));
                OnPropertyChanged(nameof(CanStop));
                OnPropertyChanged(nameof(CanRestart));
            }
        }
    }

    public int? Pid
    {
        get => _pid;
        set { if (_pid != value) { _pid = value; OnPropertyChanged(); OnPropertyChanged(nameof(PidDisplay)); } }
    }

    public string PidDisplay => Pid.HasValue ? $"PID: {Pid.Value}" : "PID: ---";

    public double CpuPercent
    {
        get => _cpuPercent;
        set { if (Math.Abs(_cpuPercent - value) > 0.05) { _cpuPercent = value; OnPropertyChanged(); OnPropertyChanged(nameof(CpuPercentDisplay)); } }
    }

    public string CpuPercentDisplay => $"{CpuPercent:F1}%";

    public double RamWorkingSetMB
    {
        get => _ramWorkingSetMB;
        set { if (Math.Abs(_ramWorkingSetMB - value) > 0.1) { _ramWorkingSetMB = value; OnPropertyChanged(); OnPropertyChanged(nameof(RamDisplay)); } }
    }

    public double RamPeakMB
    {
        get => _ramPeakMB;
        set { if (Math.Abs(_ramPeakMB - value) > 0.1) { _ramPeakMB = value; OnPropertyChanged(); OnPropertyChanged(nameof(RamPeakDisplay)); } }
    }

    public string RamDisplay => RamWorkingSetMB >= 1024.0
        ? $"{RamWorkingSetMB / 1024.0:F2} GB"
        : $"{RamWorkingSetMB:F0} MB";

    public string RamPeakDisplay => RamPeakMB >= 1024.0
        ? $"Peak: {RamPeakMB / 1024.0:F2} GB"
        : $"Peak: {RamPeakMB:F0} MB";

    public DateTime? StartTime
    {
        get => _startTime;
        set { if (_startTime != value) { _startTime = value; OnPropertyChanged(); OnPropertyChanged(nameof(StartTimeDisplay)); } }
    }

    public string StartTimeDisplay => StartTime.HasValue ? StartTime.Value.ToString("MM/dd HH:mm:ss") : "---";

    public TimeSpan Uptime
    {
        get => _uptime;
        set { if (_uptime != value) { _uptime = value; OnPropertyChanged(); OnPropertyChanged(nameof(UptimeDisplay)); } }
    }

    public string UptimeDisplay
    {
        get
        {
            if (Status != ServerStatus.Online || !StartTime.HasValue) return "--:--:--";
            var days = (int)Uptime.TotalDays;
            return days > 0
                ? $"{days}d {Uptime.Hours:D2}:{Uptime.Minutes:D2}:{Uptime.Seconds:D2}"
                : $"{Uptime.Hours:D2}:{Uptime.Minutes:D2}:{Uptime.Seconds:D2}";
        }
    }

    public int ThreadCount
    {
        get => _threadCount;
        set { if (_threadCount != value) { _threadCount = value; OnPropertyChanged(); OnPropertyChanged(nameof(ThreadCountDisplay)); } }
    }

    public string ThreadCountDisplay => $"{ThreadCount} threads";

    public string HealthMessage
    {
        get => _healthMessage;
        set { if (_healthMessage != value) { _healthMessage = value; OnPropertyChanged(); } }
    }

    public string StatusText => Status switch
    {
        ServerStatus.Online => "ONLINE",
        ServerStatus.Starting => "STARTING...",
        ServerStatus.Stopping => "STOPPING...",
        ServerStatus.Crashed => "CRASHED",
        _ => "STOPPED"
    };

    public SolidColorBrush StatusBrush => Status switch
    {
        ServerStatus.Online => BrushOnline,
        ServerStatus.Starting => BrushStarting,
        ServerStatus.Stopping => BrushStopping,
        ServerStatus.Crashed => BrushCrashed,
        _ => BrushStopped
    };

    public SolidColorBrush StatusBadgeBackground => Status switch
    {
        ServerStatus.Online => BgOnline,
        ServerStatus.Starting => BgStarting,
        ServerStatus.Stopping => BgStopping,
        ServerStatus.Crashed => BgCrashed,
        _ => BgStopped
    };

    public bool IsOnline => Status == ServerStatus.Online;
    public bool CanStart => Status is ServerStatus.Stopped or ServerStatus.Crashed;
    public bool CanStop => Status is ServerStatus.Online or ServerStatus.Starting;
    public bool CanRestart => Status is ServerStatus.Online or ServerStatus.Starting;

    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
