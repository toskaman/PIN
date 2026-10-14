using System;
using System.Windows.Media;

namespace FirefallServerManager.Models;

public class LogEntry
{
    private static readonly SolidColorBrush BrushWeb = new(Color.FromRgb(6, 182, 212));    // Cyan #06B6D4
    private static readonly SolidColorBrush BrushMatrix = new(Color.FromRgb(129, 140, 248)); // Indigo #818CF8
    private static readonly SolidColorBrush BrushGame = new(Color.FromRgb(251, 146, 60));   // Amber/Orange #FB923C
    private static readonly SolidColorBrush BrushSystem = new(Color.FromRgb(148, 163, 184)); // Slate #94A3B8

    private static readonly SolidColorBrush BrushDebug = new(Color.FromRgb(100, 116, 139));  // Slate-500
    private static readonly SolidColorBrush BrushInfo = new(Color.FromRgb(226, 232, 240));   // Slate-200
    private static readonly SolidColorBrush BrushWarning = new(Color.FromRgb(251, 191, 36)); // Amber-400
    private static readonly SolidColorBrush BrushError = new(Color.FromRgb(248, 113, 113));  // Red-400

    static LogEntry()
    {
        BrushWeb.Freeze();
        BrushMatrix.Freeze();
        BrushGame.Freeze();
        BrushSystem.Freeze();
        BrushDebug.Freeze();
        BrushInfo.Freeze();
        BrushWarning.Freeze();
        BrushError.Freeze();
    }

    public DateTime Timestamp { get; init; } = DateTime.Now;
    public string ServerId { get; init; } = string.Empty;
    public string ServerTag { get; init; } = "SYS";
    public LogLevel Level { get; init; } = LogLevel.Info;
    public string Message { get; init; } = string.Empty;

    public string TimestampFormatted => Timestamp.ToString("HH:mm:ss.fff");

    public SolidColorBrush TagBrush => ServerTag switch
    {
        "WEB" => BrushWeb,
        "MTX" => BrushMatrix,
        "GME" => BrushGame,
        _ => BrushSystem
    };

    public SolidColorBrush MessageBrush => Level switch
    {
        LogLevel.Error => BrushError,
        LogLevel.Warning => BrushWarning,
        LogLevel.Debug => BrushDebug,
        _ => BrushInfo
    };

    public string FullFormattedText => $"[{TimestampFormatted}] [{ServerTag}] [{Level.ToString().ToUpperInvariant()}] {Message}";
}
