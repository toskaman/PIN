namespace FirefallServerManager.Models;

public enum ServerStatus
{
    Stopped,
    Starting,
    Online,
    Stopping,
    Crashed
}

public enum LogLevel
{
    Debug,
    Info,
    Warning,
    Error
}
