using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using DimoxLauncher.Models;

namespace DimoxLauncher.Services;

public interface IAppLogger
{
    event Action<LogEntry>? EntryLogged;
    string CurrentLogFile { get; }
    string LogsDirectory { get; }
    IReadOnlyList<LogEntry> RecentEntries { get; }
    void Debug(string message, string source = "App");
    void Info(string message, string source = "App");
    void Warning(string message, string source = "App");
    void Error(string message, Exception? exception = null, string source = "App");
    Task<string> ExportLogsAsync(string destinationDirectory, CancellationToken cancellationToken = default);
}

public sealed record LogEntry(DateTime TimestampUtc, LogSeverity Severity, string Source, string Message, string? Exception);

public sealed class FileLogger : IAppLogger, IDisposable
{
    private readonly object _writeLock = new();
    private readonly ConcurrentQueue<LogEntry> _recent = new();
    private readonly StreamWriter? _writer;
    private bool _disposed;

    public FileLogger(AppPaths paths)
    {
        LogsDirectory = paths.LogsDirectory;
        Directory.CreateDirectory(LogsDirectory);
        var fileName = $"launcher-{DateTime.Now:yyyy-MM-dd}.log";
        CurrentLogFile = Path.Combine(LogsDirectory, fileName);
        try
        {
            _writer = new StreamWriter(new FileStream(CurrentLogFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false))
            {
                AutoFlush = true
            };
        }
        catch
        {
            // The launcher must still be able to start when the log file is locked.
            _writer = null;
        }

        Info($"DimoxLauncher started. Data directory: {paths.DataDirectory}", "Startup");
        Info($"Runtime: {Environment.Version} | OS: {Environment.OSVersion} | Architecture: {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture}", "Startup");
    }

    public event Action<LogEntry>? EntryLogged;
    public string CurrentLogFile { get; }
    public string LogsDirectory { get; }
    public IReadOnlyList<LogEntry> RecentEntries => _recent.ToArray();

    public void Debug(string message, string source = "App") => Write(LogSeverity.Debug, message, null, source);
    public void Info(string message, string source = "App") => Write(LogSeverity.Info, message, null, source);
    public void Warning(string message, string source = "App") => Write(LogSeverity.Warning, message, null, source);
    public void Error(string message, Exception? exception = null, string source = "App") => Write(LogSeverity.Error, message, exception, source);

    private void Write(LogSeverity severity, string message, Exception? exception, string source)
    {
        var entry = new LogEntry(DateTime.UtcNow, severity, source, message, exception?.ToString());
        _recent.Enqueue(entry);
        while (_recent.Count > 3000)
            _recent.TryDequeue(out _);

        var line = $"[{entry.TimestampUtc:yyyy-MM-dd HH:mm:ss.fff}] [{severity.ToString().ToUpperInvariant(),-7}] [{source}] {message}";
        if (exception is not null)
            line += Environment.NewLine + exception;

        lock (_writeLock)
        {
            try { _writer?.WriteLine(line); } catch { /* logging must never crash the app */ }
        }

        try { EntryLogged?.Invoke(entry); } catch { }
    }

    public async Task<string> ExportLogsAsync(string destinationDirectory, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(destinationDirectory);
        var destination = Path.Combine(destinationDirectory, $"DimoxLauncher-logs-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
        await Task.Run(() =>
        {
            using var archive = ZipFile.Open(destination, ZipArchiveMode.Create);
            foreach (var file in Directory.EnumerateFiles(LogsDirectory, "*.log"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                archive.CreateEntryFromFile(file, Path.GetFileName(file));
            }

            foreach (var file in Directory.EnumerateFiles(LogsDirectory, "*.txt"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                archive.CreateEntryFromFile(file, Path.GetFileName(file));
            }
        }, cancellationToken);
        Info($"Logs exported to {destination}", "Logs");
        return destination;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (_writeLock)
        {
            _writer?.Dispose();
        }
    }
}
