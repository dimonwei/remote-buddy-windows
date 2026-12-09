// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Diagnostics;
using System.Text;

namespace RemoteBuddy.Core.Diagnostics;

public enum LogLevel
{
    Debug,
    Info,
    Warn,
    Error
}

/// <summary>
/// Thread-safe local diagnostic file logger for Remote Buddy.
/// Records system operations, connections, button mappings, and errors for troubleshooting.
/// Strictly enforces privacy: NEVER logs audio waveforms, user speech transcripts, or private text.
/// </summary>
public static class AppLogger
{
    private static readonly object _lock = new();
    public const int DiagnosticLogLineLimit = 300;
    private static readonly Queue<string> _recentLines = new(DiagnosticLogLineLimit);
    private static string _logDirectory = string.Empty;
    private static string _logFilePath = string.Empty;
    private static long _maxFileSizeBytes = 5 * 1024 * 1024; // 5 MB
    private static int _maxArchiveCount = 3;
    private static DateTime _lastRotationFailureTime = DateTime.MinValue;
    // 这里记一份自己估算的文件字节数，避免每写一行都去 stat 两次文件系统。
    // 遥控器事件密集时日志是几十行每秒，这两个系统调用占了大头。
    private static bool _logFileReady;
    private static long _logBytesWritten;
    private static volatile bool _isEnabled = true;
    private static bool _isInitialized = false;

    /// <summary>
    /// Overrides the default log directory when <see cref="Initialize"/> is called without a custom path.
    /// Preserved across <see cref="ResetForTesting"/> so unit tests stay isolated from real user logs.
    /// </summary>
    public static string? DefaultLogDirectoryOverride { get; set; }

    /// <summary>
    /// 关掉时不再写蓝牙与 ETW 的协议级明细：这些对排障有用、对日常无用，
    /// 一天能刷上万行。只压 Info 及以下，Warn / Error 一律保留。
    /// </summary>
    public static bool QuietProtocolLogs { get; set; }

    /// <summary>产生协议级明细的两个组件，见 docs/architecture.md。</summary>
    private static readonly string[] ProtocolDetailComponents = ["BluetoothManager", "ChromecastEtwReceiver"];

    private static bool IsMutedProtocolDetail(LogLevel level, string? component)
        => QuietProtocolLogs
           && level <= LogLevel.Info
           && component is not null
           && Array.IndexOf(ProtocolDetailComponents, component) >= 0;

#if DEBUG
    public static LogLevel MinimumLevel { get; set; } = LogLevel.Debug;
#else
    public static LogLevel MinimumLevel { get; set; } = LogLevel.Info;
#endif

    public static string LogDirectory
    {
        get
        {
            EnsureInitialized();
            return _logDirectory;
        }
    }

    public static string CurrentLogFilePath
    {
        get
        {
            EnsureInitialized();
            return _logFilePath;
        }
    }

    public static bool IsEnabled
    {
        get => _isEnabled;
        set => _isEnabled = value;
    }

    public static void SetEnabled(bool enabled)
    {
        bool turnedOn;
        lock (_lock)
        {
            if (_isEnabled == enabled)
            {
                return;
            }
            _isEnabled = enabled;
            if (!enabled)
            {
                _recentLines.Clear();
            }
            turnedOn = enabled;
        }

        if (turnedOn)
        {
            Info("Diagnostic logging enabled by user", "AppLogger");
        }
    }

    public static void Initialize(
        string? customLogDirectory = null,
        long? maxSizeBytes = null,
        int? maxArchives = null,
        bool? isEnabled = null)
    {
        lock (_lock)
        {
            if (isEnabled.HasValue)
            {
                _isEnabled = isEnabled.Value;
            }

            if (_isInitialized && customLogDirectory == null && maxSizeBytes == null && maxArchives == null)
            {
                return;
            }

            if (maxSizeBytes.HasValue && maxSizeBytes.Value > 1024)
            {
                _maxFileSizeBytes = maxSizeBytes.Value;
            }

            if (maxArchives.HasValue && maxArchives.Value >= 0)
            {
                _maxArchiveCount = maxArchives.Value;
            }

            if (!string.IsNullOrEmpty(customLogDirectory))
            {
                _logDirectory = customLogDirectory;
            }
            else if (!string.IsNullOrEmpty(DefaultLogDirectoryOverride))
            {
                _logDirectory = DefaultLogDirectoryOverride;
            }
            else
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                _logDirectory = Path.Combine(appData, "RemoteBuddy", "logs");
            }

            _logFilePath = Path.Combine(_logDirectory, "app.log");
            _isInitialized = true;
            _lastRotationFailureTime = DateTime.MinValue;
            _logFileReady = false;
            _logBytesWritten = 0;
        }
    }

    public static void ResetForTesting()
    {
        lock (_lock)
        {
            _isInitialized = false;
            _logDirectory = string.Empty;
            _logFilePath = string.Empty;
            _maxFileSizeBytes = 5 * 1024 * 1024;
            _maxArchiveCount = 3;
            _lastRotationFailureTime = DateTime.MinValue;
            _logFileReady = false;
            _logBytesWritten = 0;
            _isEnabled = true;
            _recentLines.Clear();
        }
    }

    private static void EnsureInitialized()
    {
        if (!_isInitialized)
        {
            Initialize();
        }
    }

    public static void Debug(string message, string? component = null)
    {
        WriteEntry(LogLevel.Debug, message, component, null);
    }

    public static void Info(string message, string? component = null)
    {
        WriteEntry(LogLevel.Info, message, component, null);
    }

    public static void Warn(string message, string? component = null)
    {
        WriteEntry(LogLevel.Warn, message, component, null);
    }

    public static void Error(string message, Exception? ex = null, string? component = null)
    {
        WriteEntry(LogLevel.Error, message, component, ex);
    }

    public static void Log(LogLevel level, string message, string? component = null, Exception? ex = null)
    {
        WriteEntry(level, message, component, ex);
    }

    private static void WriteEntry(LogLevel level, string message, string? component, Exception? ex)
    {
        if (!_isEnabled) return;
        if (level < MinimumLevel) return;
        if (IsMutedProtocolDetail(level, component)) return;
        EnsureInitialized();

        string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
        string threadId = Environment.CurrentManagedThreadId.ToString("D2");
        string levelStr = level switch
        {
            LogLevel.Debug => "DEBUG",
            LogLevel.Info => "INFO ",
            LogLevel.Warn => "WARN ",
            LogLevel.Error => "ERROR",
            _ => "INFO "
        };

        string compStr = string.IsNullOrEmpty(component) ? "" : $"[{component}] ";
        string logLine = $"[{timestamp}] [{levelStr}] [T{threadId}] {compStr}{message}";

        if (ex != null)
        {
            logLine += Environment.NewLine + $"Exception: {ex.GetType().FullName}: {ex.Message}" +
                       Environment.NewLine + ex.StackTrace;
        }

        lock (_lock)
        {
            if (!_isEnabled) return;
            RecordRecentLinesLocked(logLine);
            try
            {
                EnsureLogFileReadyLocked();
                if (_logBytesWritten >= _maxFileSizeBytes &&
                    DateTime.UtcNow - _lastRotationFailureTime > TimeSpan.FromMinutes(1))
                {
                    RotateLogs();
                }

                string payload = logLine + Environment.NewLine;
                File.AppendAllText(_logFilePath, payload, Encoding.UTF8);
                _logBytesWritten += Encoding.UTF8.GetByteCount(payload);
            }
            catch (Exception ioEx)
            {
                Trace.WriteLine($"[AppLogger] Write error: {ioEx.Message}");
            }
        }

        Trace.WriteLine(logLine);
    }

    private static void EnsureLogFileReadyLocked()
    {
        // 文件状态查一次就够了。之后靠 _logBytesWritten 自己累加，
        // 不再每行都 File.Exists + FileInfo（两个系统调用）。
        if (_logFileReady) return;

        Directory.CreateDirectory(_logDirectory);
        if (!File.Exists(_logFilePath) || new FileInfo(_logFilePath).Length == 0)
        {
            string header = $"=== Remote Buddy Diagnostic Log Started at {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC (PID: {Environment.ProcessId}) ===" + Environment.NewLine;
            File.AppendAllText(_logFilePath, header, Encoding.UTF8);
        }

        _logBytesWritten = File.Exists(_logFilePath) ? new FileInfo(_logFilePath).Length : 0;
        _logFileReady = true;
    }

    private static void RotateLogs()
    {
        try
        {
            if (_maxArchiveCount > 0)
            {
                string oldestArchive = Path.Combine(_logDirectory, $"app.{_maxArchiveCount}.log");
                if (File.Exists(oldestArchive))
                {
                    File.Delete(oldestArchive);
                }

                for (int i = _maxArchiveCount - 1; i >= 1; i--)
                {
                    string source = Path.Combine(_logDirectory, $"app.{i}.log");
                    string target = Path.Combine(_logDirectory, $"app.{i + 1}.log");
                    if (File.Exists(source))
                    {
                        File.Move(source, target, overwrite: true);
                    }
                }

                if (File.Exists(_logFilePath))
                {
                    string firstArchive = Path.Combine(_logDirectory, "app.1.log");
                    File.Move(_logFilePath, firstArchive, overwrite: true);
                }
            }
            else
            {
                if (File.Exists(_logFilePath))
                {
                    File.Delete(_logFilePath);
                }
            }

            string header = $"=== Remote Buddy Diagnostic Log Rotated at {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC ===" + Environment.NewLine;
            File.AppendAllText(_logFilePath, header, Encoding.UTF8);
            _logBytesWritten = Encoding.UTF8.GetByteCount(header);
            _logFileReady = true;
        }
        catch (Exception ex)
        {
            _lastRotationFailureTime = DateTime.UtcNow;
            Trace.WriteLine($"[AppLogger] Failed to rotate logs (suppressing retries for 1 min): {ex.Message}");
        }
    }

    public static void Flush()
    {
        // File.AppendAllText immediately flushes to disk under lock
    }

    private static void RecordRecentLinesLocked(string entry)
    {
        foreach (string rawLine in entry.Split(["\r\n", "\n"], StringSplitOptions.None))
        {
            if (_recentLines.Count >= DiagnosticLogLineLimit)
            {
                _recentLines.Dequeue();
            }
            _recentLines.Enqueue(rawLine);
        }
    }

    public static IReadOnlyList<string> GetRecentLogLines(int maxLines = DiagnosticLogLineLimit)
    {
        if (maxLines <= 0) return [];
        EnsureInitialized();

        lock (_lock)
        {
            if (!_isEnabled) return [];

            var result = new List<string>();
            for (int index = 0; index <= _maxArchiveCount && result.Count < maxLines; index++)
            {
                string path = index == 0 ? _logFilePath : Path.Combine(_logDirectory, $"app.{index}.log");
                if (!File.Exists(path)) continue;
                try
                {
                    var tail = new Queue<string>();
                    int remaining = maxLines - result.Count;
                    foreach (var line in File.ReadLines(path, Encoding.UTF8))
                    {
                        if (tail.Count == remaining) tail.Dequeue();
                        tail.Enqueue(line);
                    }
                    result.InsertRange(0, tail);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // An unreadable current file can still have a useful in-memory tail.
                    if (index == 0) result.AddRange(_recentLines.TakeLast(maxLines));
                }
            }
            return result.Count == 0 ? _recentLines.TakeLast(maxLines).ToArray() : result;
        }
    }

    public static bool OpenLogFolder()
    {
        EnsureInitialized();
        if (!Directory.Exists(_logDirectory))
        {
            if (!_isEnabled)
            {
                return false;
            }
            try
            {
                Directory.CreateDirectory(_logDirectory);
            }
            catch (Exception ex)
            {
                Error("Failed to create logs folder", ex, "AppLogger");
                return false;
            }
        }

        try
        {
            if (OperatingSystem.IsWindows())
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{_logDirectory}\"",
                    UseShellExecute = true
                };
                Process.Start(psi);
            }
            else if (OperatingSystem.IsMacOS())
            {
                Process.Start("open", $"\"{_logDirectory}\"");
            }
            return true;
        }
        catch (Exception ex)
        {
            Error("Failed to launch file explorer for logs folder", ex, "AppLogger");
            return false;
        }
    }
}
