using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace FirefallServerManager.Models;

public class PlayerModel : INotifyPropertyChanged
{
    private static readonly SolidColorBrush BrushOnline = new(Color.FromRgb(34, 197, 94));      // Emerald #22C55E
    private static readonly SolidColorBrush BrushOnlineBg = new(Color.FromArgb(32, 34, 197, 94));
    private static readonly SolidColorBrush BrushOffline = new(Color.FromRgb(100, 116, 139));    // Slate #64748B
    private static readonly SolidColorBrush BrushOfflineBg = new(Color.FromArgb(24, 100, 116, 139));
    private static readonly SolidColorBrush BrushEmerald = new(Color.FromRgb(52, 211, 153));    // #34D399
    private static readonly SolidColorBrush BrushAmber = new(Color.FromRgb(251, 191, 36));      // #FBBF24
    private static readonly SolidColorBrush BrushRed = new(Color.FromRgb(248, 113, 113));       // #F87171
    private static readonly SolidColorBrush BrushMuted = new(Color.FromRgb(148, 163, 184));     // #94A3B8

    static PlayerModel()
    {
        BrushOnline.Freeze();
        BrushOnlineBg.Freeze();
        BrushOffline.Freeze();
        BrushOfflineBg.Freeze();
        BrushEmerald.Freeze();
        BrushAmber.Freeze();
        BrushRed.Freeze();
        BrushMuted.Freeze();
    }

    private ulong _characterGuid;
    private string _name = string.Empty;
    private string _uniqueName = string.Empty;
    private bool _isOnline;
    private int _pingMs = 1;
    private int _currentLevel = 1;
    private uint _experience;
    private long _eliteXp;
    private int _elitePoints;
    private int _frameSdbId = 76331;
    private uint _zoneId = 448;
    private float _posX = -380f;
    private float _posY = -428f;
    private float _posZ = 428.5f;
    private uint _currentHealth = 18807;
    private int _crystite = 10000;
    private int _redBeans = 100;
    private int _timePlayedSecs;
    private DateTime? _lastSeenAt;
    private uint _activeMissionId;
    private int _completedMissionsCount;
    private int _bagItemsCount;
    private int _resourcesCount;

    public ulong CharacterGuid
    {
        get => _characterGuid;
        set { if (_characterGuid != value) { _characterGuid = value; OnPropertyChanged(); OnPropertyChanged(nameof(GuidDisplay)); } }
    }

    public string Name
    {
        get => _name;
        set { if (_name != value) { _name = value; OnPropertyChanged(); } }
    }

    public string UniqueName
    {
        get => _uniqueName;
        set { if (_uniqueName != value) { _uniqueName = value; OnPropertyChanged(); OnPropertyChanged(nameof(UniqueNameTag)); } }
    }

    public string UniqueNameTag => !string.IsNullOrEmpty(_uniqueName) ? $"@{_uniqueName}" : $"@{_name.ToUpperInvariant()}";
    public string GuidDisplay => _characterGuid > 0 ? $"GUID: ...{_characterGuid % 1000000:D6}" : "GUID: N/A";

    public bool IsOnline
    {
        get => _isOnline;
        set
        {
            if (_isOnline != value)
            {
                _isOnline = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(StatusBrush));
                OnPropertyChanged(nameof(StatusBackground));
                OnPropertyChanged(nameof(PingDisplay));
                OnPropertyChanged(nameof(PingBrush));
            }
        }
    }

    public string StatusText => IsOnline ? "ONLINE" : "OFFLINE";
    public SolidColorBrush StatusBrush => IsOnline ? BrushOnline : BrushOffline;
    public SolidColorBrush StatusBackground => IsOnline ? BrushOnlineBg : BrushOfflineBg;

    public int PingMs
    {
        get => _pingMs;
        set
        {
            if (_pingMs != value)
            {
                _pingMs = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(PingDisplay));
                OnPropertyChanged(nameof(PingBrush));
            }
        }
    }

    public string PingDisplay => IsOnline ? (_pingMs <= 1 ? "< 1 ms" : $"{_pingMs} ms") : "--";
    public SolidColorBrush PingBrush => IsOnline ? (_pingMs <= 20 ? BrushEmerald : _pingMs < 100 ? BrushAmber : BrushRed) : BrushMuted;

    public int CurrentLevel
    {
        get => _currentLevel;
        set
        {
            if (_currentLevel != value)
            {
                _currentLevel = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(LevelDisplay));
                OnPropertyChanged(nameof(XpProgressPercent));
            }
        }
    }

    public string LevelDisplay => $"Lv. {_currentLevel}";

    public uint Experience
    {
        get => _experience;
        set
        {
            if (_experience != value)
            {
                _experience = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ExperienceDisplay));
                OnPropertyChanged(nameof(XpProgressPercent));
            }
        }
    }

    public string ExperienceDisplay => $"{_experience:N0} XP";

    public double XpProgressPercent
    {
        get
        {
            if (_currentLevel >= 45) return 100.0;
            uint needed = (uint)(_currentLevel * 2500);
            return Math.Min(100.0, Math.Max(0.0, (double)_experience / needed * 100.0));
        }
        set { }
    }

    public long EliteXp
    {
        get => _eliteXp;
        set { if (_eliteXp != value) { _eliteXp = value; OnPropertyChanged(); OnPropertyChanged(nameof(EliteDisplay)); } }
    }

    public int ElitePoints
    {
        get => _elitePoints;
        set { if (_elitePoints != value) { _elitePoints = value; OnPropertyChanged(); OnPropertyChanged(nameof(EliteDisplay)); } }
    }

    public string EliteDisplay => _currentLevel >= 40 || _elitePoints > 0
        ? $"Elite: {_elitePoints} pts ({_eliteXp:N0} XP)"
        : string.Empty;

    public int FrameSdbId
    {
        get => _frameSdbId;
        set
        {
            if (_frameSdbId != value)
            {
                _frameSdbId = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(FrameName));
                OnPropertyChanged(nameof(FrameArchetype));
                OnPropertyChanged(nameof(FrameDisplay));
            }
        }
    }

    public string FrameName => ResolveBattleframe(_frameSdbId).Name;
    public string FrameArchetype => ResolveBattleframe(_frameSdbId).Archetype;
    public string FrameDisplay => $"{FrameName} [{FrameArchetype}]";

    public uint ZoneId
    {
        get => _zoneId;
        set
        {
            if (_zoneId != value)
            {
                _zoneId = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ZoneName));
                OnPropertyChanged(nameof(LocationSummary));
            }
        }
    }

    public string ZoneName => ResolveZoneName(_zoneId);

    public float PosX
    {
        get => _posX;
        set { if (Math.Abs(_posX - value) > 0.01f) { _posX = value; OnPropertyChanged(); OnPropertyChanged(nameof(CoordinatesDisplay)); OnPropertyChanged(nameof(NearestLandmark)); OnPropertyChanged(nameof(LocationSummary)); } }
    }

    public float PosY
    {
        get => _posY;
        set { if (Math.Abs(_posY - value) > 0.01f) { _posY = value; OnPropertyChanged(); OnPropertyChanged(nameof(CoordinatesDisplay)); OnPropertyChanged(nameof(NearestLandmark)); OnPropertyChanged(nameof(LocationSummary)); } }
    }

    public float PosZ
    {
        get => _posZ;
        set { if (Math.Abs(_posZ - value) > 0.01f) { _posZ = value; OnPropertyChanged(); OnPropertyChanged(nameof(CoordinatesDisplay)); OnPropertyChanged(nameof(NearestLandmark)); OnPropertyChanged(nameof(LocationSummary)); } }
    }

    public string CoordinatesDisplay => $"X: {_posX:F1}  Y: {_posY:F1}  Z: {_posZ:F1}";
    public string NearestLandmark => ResolveNearestLandmark(_posX, _posY, _posZ);
    public string LocationSummary => $"{ZoneName} • {NearestLandmark}";

    public uint CurrentHealth
    {
        get => _currentHealth;
        set
        {
            if (_currentHealth != value)
            {
                _currentHealth = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HealthDisplay));
            }
        }
    }

    public string HealthDisplay => _currentHealth > 0 ? $"{_currentHealth:N0} HP" : "Nominal";

    public int Crystite
    {
        get => _crystite;
        set
        {
            if (_crystite != value)
            {
                _crystite = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CrystiteDisplay));
            }
        }
    }

    public string CrystiteDisplay => $"{_crystite:N0} CY";

    public int RedBeans
    {
        get => _redBeans;
        set
        {
            if (_redBeans != value)
            {
                _redBeans = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(RedBeansDisplay));
            }
        }
    }

    public string RedBeansDisplay => $"{_redBeans:N0} RB";

    public int TimePlayedSecs
    {
        get => _timePlayedSecs;
        set
        {
            if (_timePlayedSecs != value)
            {
                _timePlayedSecs = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TimePlayedDisplay));
            }
        }
    }

    public string TimePlayedDisplay => FormatPlaytime(_timePlayedSecs);

    public DateTime? LastSeenAt
    {
        get => _lastSeenAt;
        set
        {
            if (_lastSeenAt != value)
            {
                _lastSeenAt = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(LastSeenDisplay));
            }
        }
    }

    public string LastSeenDisplay => FormatLastSeen(_lastSeenAt);

    public uint ActiveMissionId
    {
        get => _activeMissionId;
        set
        {
            if (_activeMissionId != value)
            {
                _activeMissionId = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ActiveMissionName));
            }
        }
    }

    public string ActiveMissionName => ResolveMissionName(_activeMissionId);

    public int CompletedMissionsCount
    {
        get => _completedMissionsCount;
        set
        {
            if (_completedMissionsCount != value)
            {
                _completedMissionsCount = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(MissionsDisplay));
            }
        }
    }

    public string MissionsDisplay => _completedMissionsCount > 0
        ? $"{_completedMissionsCount} completed"
        : "0 completed";

    public int BagItemsCount
    {
        get => _bagItemsCount;
        set { if (_bagItemsCount != value) { _bagItemsCount = value; OnPropertyChanged(); } }
    }

    public int ResourcesCount
    {
        get => _resourcesCount;
        set { if (_resourcesCount != value) { _resourcesCount = value; OnPropertyChanged(); } }
    }

    public static string FormatPlaytime(int seconds)
    {
        if (seconds <= 0) return "0m";
        var ts = TimeSpan.FromSeconds(seconds);
        if (ts.TotalDays >= 1) return $"{(int)ts.TotalDays}d {ts.Hours}h";
        if (ts.TotalHours >= 1) return $"{(int)ts.TotalHours}h {ts.Minutes}m";
        return $"{ts.Minutes}m";
    }

    public static string FormatLastSeen(DateTime? lastSeen)
    {
        if (!lastSeen.HasValue) return "Unknown";
        var diff = DateTime.UtcNow - lastSeen.Value.ToUniversalTime();
        if (diff.TotalMinutes < 1) return "Just now";
        if (diff.TotalMinutes < 60) return $"{(int)diff.TotalMinutes}m ago";
        if (diff.TotalHours < 24) return $"{(int)diff.TotalHours}h ago";
        return lastSeen.Value.ToString("yyyy-MM-dd HH:mm");
    }

    public static (string Name, string Archetype) ResolveBattleframe(int sdbId) => sdbId switch
    {
        75772 => ("Accord Dreadnaught", "Dreadnaught"),
        76164 => ("Accord Assault", "Assault"),
        75774 => ("Accord Biotech", "Biotech"),
        75775 => ("Accord Engineer", "Engineer"),
        75773 => ("Accord Recon", "Recon"),
        76133 => ("Firecat", "Assault"),
        76132 => ("Tigerclaw", "Assault"),
        76337 => ("Electron", "Engineer"),
        76338 => ("Bastion", "Engineer"),
        76331 => ("Mammoth", "Dreadnaught"),
        76332 => ("Rhino", "Dreadnaught"),
        76335 => ("Dragonfly", "Biotech"),
        76336 => ("Recluse", "Biotech"),
        76333 => ("Nighthawk", "Recon"),
        76334 => ("Raptor", "Recon"),
        82359 => ("Graviton", "Dreadnaught"),
        82360 => ("Arsenal", "Dreadnaught"),
        82394 => ("Archangel", "Recon"),
        124356 => ("Beach Party", "Social"),
        77733 => ("BattleLab Trainee", "Training"),
        _ => ($"Chassis #{sdbId}", "Standard")
    };

    public static string ResolveZoneName(uint zoneId) => zoneId switch
    {
        448 => "Copacabana Beta",
        838 => "Broken Peninsula",
        400 => "Sertao",
        401 => "Devil's Tusk",
        1155 => "Titan Basin",
        1156 => "Caldewar",
        _ => $"Zone {zoneId}"
    };

    public static string ResolveMissionName(uint missionId) => missionId switch
    {
        469 => "SIN Uplink: Copacabana",
        636 => "SIN Uplink Repaired",
        475 => "Cliff-side Cave Expedition",
        470 => "Copacabana Patrol",
        471 => "Copacabana Recon",
        472 => "Combat Test / ARES Assignment",
        473 => "Assist Accord Thumper",
        425 => "Outpost Defense",
        _ => missionId > 0 ? $"Mission #{missionId}" : "None"
    };

    private static readonly (string Name, float X, float Y, float Z)[] Landmarks =
    [
        ("Copacabana SIN Tower", -312.55f, -416.05f, 417.76f),
        ("Copacabana Lower Plaza East", -304.80f, -416.40f, 417.20f),
        ("Copacabana Lower Plaza South", -340.00f, -445.80f, 417.80f),
        ("Copacabana Lower Plaza West", -350.00f, -415.00f, 418.00f),
        ("Copacabana Mid-Ramp Lower", -386.40f, -430.00f, 428.40f),
        ("Copacabana Mid-Ramp Upper", -405.90f, -416.40f, 433.60f),
        ("Copacabana Garage Terrace", -421.70f, -395.30f, 449.40f),
        ("Copacabana Garage Interior", -432.20f, -389.60f, 449.40f),
        ("Copacabana South Upper Terrace", -415.80f, -462.00f, 450.10f),
        ("Copacabana West Upper Overlook", -458.10f, -419.90f, 459.20f),
        ("Copacabana North Pathway", -414.30f, -350.90f, 444.80f),
        ("Copacabana Medical Clinic", -457.90f, -329.70f, 463.00f),
        ("Copacabana North Slope to Plaza", -388.40f, -362.40f, 439.30f),
        ("Copacabana East Road to Landing Pad", -280.00f, -370.00f, 445.00f),
        ("Copacabana Drop Pod Landing Pad", -240.70f, -322.70f, 471.80f),
        ("Copacabana East Gate", -200.00f, -298.10f, 462.20f),
        ("Copacabana Outskirts East", -60.00f, -100.00f, 470.00f),
        ("Copacabana Plains Road", 60.00f, 80.00f, 480.00f),
        ("Copacabana Plains Brontodon Camp", 219.07f, -278.64f, 430.0f),
        ("Copacabana Shoreline", -270.0f, -520.0f, 395.0f)
    ];

    public static string ResolveNearestLandmark(float x, float y, float z)
    {
        var bestName = "Copacabana";
        var bestDist = float.MaxValue;

        foreach (var lm in Landmarks)
        {
            var dx = lm.X - x;
            var dy = lm.Y - y;
            var dz = lm.Z - z;
            var dist = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (dist < bestDist)
            {
                bestDist = dist;
                bestName = lm.Name;
            }
        }

        if (bestDist <= 45f) return bestName;
        if (bestDist <= 120f) return $"{bestName} ({bestDist:F0}m)";
        return $"Copacabana Wilds ({bestDist:F0}m to {bestName})";
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
