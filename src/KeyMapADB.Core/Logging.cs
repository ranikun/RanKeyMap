namespace KeyMapADB.Core;

public enum LogLevel
{
    Debug,
    Info,
    Success,
    Warning,
    Error
}

public interface ILogSink
{
    void Log(LogLevel level, string message);
}

public sealed class NullLogSink : ILogSink
{
    public static readonly NullLogSink Instance = new();

    private NullLogSink()
    {
    }

    public void Log(LogLevel level, string message)
    {
    }
}

public sealed record LogEntry(DateTimeOffset Timestamp, LogLevel Level, string Message)
{
    public string TimeText => Timestamp.ToLocalTime().ToString("HH:mm:ss");

    public string LevelText => Level switch
    {
        LogLevel.Debug => "调试",
        LogLevel.Info => "信息",
        LogLevel.Success => "成功",
        LogLevel.Warning => "警告",
        LogLevel.Error => "错误",
        _ => "信息"
    };
}
