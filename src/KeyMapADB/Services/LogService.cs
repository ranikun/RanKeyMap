using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Threading;
using KeyMapADB.Core;

namespace KeyMapADB.Services;

/// <summary>Thread-safe in-memory log plus an append-only daily text file.</summary>
public sealed class LogService : ObservableObject, ILogSink, IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly object _fileLock = new();
    private readonly string _logDirectory;
    private StreamWriter? _writer;
    private DateOnly _writerDate;
    private bool _verbose;
    private bool _disposed;

    public LogService(Dispatcher dispatcher, string baseDirectory)
    {
        _dispatcher = dispatcher;
        _logDirectory = Path.Combine(baseDirectory, "logs");
        Directory.CreateDirectory(_logDirectory);
        LogDirectory = _logDirectory;
        OpenWriter(DateOnly.FromDateTime(DateTime.Now));
    }

    public ObservableCollection<LogEntry> Entries { get; } = new();
    public string LogDirectory { get; }
    public int MaxEntries { get; set; } = 1500;

    public bool Verbose
    {
        get => _verbose;
        set => SetProperty(ref _verbose, value);
    }

    public void Log(LogLevel level, string message)
    {
        if (level == LogLevel.Debug && !Verbose)
        {
            return;
        }

        var entry = new LogEntry(DateTimeOffset.Now, level, message);
        if (_dispatcher.CheckAccess())
        {
            Add(entry);
        }
        else
        {
            _dispatcher.BeginInvoke(() => Add(entry), DispatcherPriority.Background);
        }

        WriteFile(entry);
    }

    private void Add(LogEntry entry)
    {
        Entries.Add(entry);
        while (Entries.Count > MaxEntries)
        {
            Entries.RemoveAt(0);
        }
    }

    private void WriteFile(LogEntry entry)
    {
        lock (_fileLock)
        {
            if (_disposed)
            {
                return;
            }

            var today = DateOnly.FromDateTime(DateTime.Now);
            if (_writer is null || today != _writerDate)
            {
                OpenWriter(today);
            }

            try
            {
                _writer?.WriteLine($"{entry.Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{entry.LevelText}] {entry.Message}");
            }
            catch
            {
                // Logging must never break the app.
            }
        }
    }

    private void OpenWriter(DateOnly date)
    {
        try
        {
            _writer?.Dispose();
            var path = Path.Combine(_logDirectory, $"app-{date:yyyyMMdd}.log");
            _writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
            {
                AutoFlush = true
            };
            _writerDate = date;
        }
        catch
        {
            _writer = null;
        }
    }

    public void Clear()
    {
        Entries.Clear();
        Log(LogLevel.Info, "日志视图已清空（磁盘日志保留）。");
    }

    public void Dispose()
    {
        lock (_fileLock)
        {
            _disposed = true;
            _writer?.Dispose();
            _writer = null;
        }
    }
}