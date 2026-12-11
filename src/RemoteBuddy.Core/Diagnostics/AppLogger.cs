// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Collections.Concurrent;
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
///
/// 写入路径是异步的：调用线程只做格式化 + 入队，落盘交给一条后台线程批量做。
/// 这样做的原因很实在——每行 <c>File.AppendAllText</c> 实测 0.345 ms（open/seek/write/close），
/// 而纯拼串只要 0.0022 ms。旧实现把这一百多倍的差价连同「一把全进程共用的锁」
/// 一起摊给了音频线程、ETW 线程和 UI 线程。批量落盘后这笔开销整体消失。
/// </summary>
public static class AppLogger
{
    /// <summary>一批最多合并多少行再落盘。控制单次写入的时长。</summary>
    private const int BatchLineLimit = 500;

    /// <summary>一次排空最多处理多少行。避免持续高频写入时长时间占着锁。</summary>
    private const int MaxLinesPerDrain = 5000;

    /// <summary>没有新行时，最多拖这么久落一次盘。</summary>
    private static readonly TimeSpan FlushInterval = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// 保护「文件句柄 + 轮转 + 近期行 + 字节计数」。
    /// <strong>Info / Debug 的调用线程不碰这把锁</strong>，这才是异步的意义；
    /// Warn / Error 与 <see cref="Flush"/> 会拿它，那是刻意选的同步通道。
    /// </summary>
    private static readonly object _lock = new();

    private static readonly ConcurrentQueue<string> _pending = new();

    /// <summary>
    /// 唤醒写线程。用 <see cref="ManualResetEventSlim"/> 而不是 <c>AutoResetEvent</c>：
    /// 已置位时再 Set 只是改写一个字段（实测 0.003 us），后者每次都要进内核（0.16 us）。
    /// 日志是每秒上百次的高频路径，这点差价乘以行数就是实打实的。
    /// </summary>
    private static readonly ManualResetEventSlim _wake = new(false);

    private static Thread? _writer;
    private static volatile bool _writerRunning;

    public const int DiagnosticLogLineLimit = 300;
    private static readonly Queue<string> _recentLines = new(DiagnosticLogLineLimit);
    private static string _logDirectory = string.Empty;
    private static string _logFilePath = string.Empty;
    private static long _maxFileSizeBytes = 5 * 1024 * 1024; // 5 MB
    private static int _maxArchiveCount = 3;
    private static DateTime _lastRotationFailureTime = DateTime.MinValue;
    private static bool _logFileReady;
    private static long _logBytesWritten;
    private static volatile bool _isEnabled = true;
    private static bool _isInitialized = false;

    static AppLogger()
    {
        // 队列里的行还没落盘就退出，等于白记。进程正常退出与未处理异常各补一次。
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Flush();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => Flush();
    }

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
                _pending.Clear();
            }
            turnedOn = enabled;
        }

        if (turnedOn)
        {
            Info("Diagnostic logging enabled by user", "AppLogger");

            // 这是用户按下的按钮，他随后一定会去看文件。立刻落盘，别让他看到空日志。
            Flush();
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

            // 换目录了：旧队列里的行属于旧目录，丢掉。
            _pending.Clear();
            _logFileReady = false;
            _logBytesWritten = 0;
        }
    }

    public static void ResetForTesting()
    {
        StopWriterThread();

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

    private static string FormatLine(LogLevel level, string message, string? component, Exception? ex)
    {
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
        string line = $"[{timestamp}] [{levelStr}] [T{threadId}] {compStr}{message}";

        if (ex != null)
        {
            line += Environment.NewLine + $"Exception: {ex.GetType().FullName}: {ex.Message}" +
                    Environment.NewLine + ex.StackTrace;
        }

        return line + Environment.NewLine;
    }

    private static void WriteEntry(LogLevel level, string message, string? component, Exception? ex)
    {
        if (!_isEnabled) return;
        if (level < MinimumLevel) return;
        if (IsMutedProtocolDetail(level, component)) return;
        EnsureInitialized();

        string line = FormatLine(level, message, component, ex);

        if (level >= LogLevel.Warn)
        {
            // 关键级别同步直写。走到这里往往是马上要出事的地方，
            // 排队的行可能再也落不了盘。顺带把已排队的普通行先冲掉，保住时间顺序。
            lock (_lock)
            {
                DrainPendingLocked();
                WriteBatchLocked([line]);
            }
        }
        else
        {
            _pending.Enqueue(line);
            EnsureWriterStarted();
            _wake.Set();
        }

#if DEBUG
        // 只有调试构建才往 Trace 里抄一份。Release 下这行实测 4.35 us/行 ——
        // 默认监听器会调 OutputDebugString，占调用方成本的八成，纯属花钱买噪声。
        Trace.WriteLine(line.TrimEnd());
#endif
    }

    /// <summary>
    /// 把队列里已排队的行立刻落盘。进程退出、诊断面板读日志、测试读回都靠它。
    /// 在调用线程上做，会短暂占用写锁 —— 只该在低频路径上调用。
    /// </summary>
    public static void Flush()
    {
        // 不能先看队列是否为空再决定要不要抢锁：写线程可能已经把行取走、正在落盘，
        // 此刻队列看着是空的，但文件还没写完。必须在锁内排空才算真的冲干净。
        // 单次排空有行数上限（防止长时间占锁），所以这里要一直抽到队列空。
        lock (_lock)
        {
            while (!_pending.IsEmpty)
            {
                DrainPendingLocked();
            }
        }
    }

    private static void EnsureWriterStarted()
    {
        if (_writer is not null) return;

        lock (_lock)
        {
            if (_writer is not null) return;

            _writerRunning = true;
            _writer = new Thread(WriterLoop)
            {
                IsBackground = true,
                Name = "AppLogger writer",
                Priority = ThreadPriority.BelowNormal
            };
            _writer.Start();
        }
    }

    private static void WriterLoop()
    {
        while (_writerRunning)
        {
            // 攒够一批或者到时间了再落盘。写盘期间不持有任何业务线程的锁。
            _wake.Wait(FlushInterval);
            _wake.Reset();
            if (!_writerRunning) break;

            // 堆积很多时要连着抽干，不能抽一批就回去等下一个 100 ms。
            do
            {
                try
                {
                    lock (_lock)
                    {
                        DrainPendingLocked();
                    }
                }
                catch (Exception ex)
                {
                    Trace.WriteLine($"[AppLogger] Drain error: {ex.Message}");
                    break;
                }
            }
            while (_writerRunning && !_pending.IsEmpty);
        }
    }

    private static void StopWriterThread()
    {
        Thread? thread = _writer;
        _writerRunning = false;
        _writer = null;

        if (thread is not null)
        {
            _wake.Set();
            thread.Join(TimeSpan.FromSeconds(3));
        }

        _pending.Clear();
    }

    /// <summary>调用方必须已持有 <see cref="_lock"/>。</summary>
    private static void DrainPendingLocked()
    {
        if (_pending.IsEmpty) return;

        var batch = new List<string>(BatchLineLimit);
        int drained = 0;

        while (drained < MaxLinesPerDrain && _pending.TryDequeue(out string? line))
        {
            batch.Add(line);
            drained++;

            if (batch.Count >= BatchLineLimit)
            {
                WriteBatchLocked(batch);
                batch = new List<string>(BatchLineLimit);
            }
        }

        if (batch.Count > 0)
        {
            WriteBatchLocked(batch);
        }
    }

    /// <summary>调用方必须已持有 <see cref="_lock"/>。</summary>
    private static void WriteBatchLocked(IReadOnlyList<string> lines)
    {
        if (lines.Count == 0) return;

        // 关闭日志后连内存里的近期行都不留，与旧行为一致。
        if (!_isEnabled) return;

        foreach (string line in lines)
        {
            RecordRecentLinesLocked(line);
        }

        // 合批之后仍然按行算体积：单批可能远超文件上限（例如一次粘贴式的大量写入），
        // 不能让「上限」因为合批而形同虚设。
        var chunk = new StringBuilder(BatchLineLimit * 96);
        int chunkBytes = 0;

        foreach (string line in lines)
        {
            int bytes = Encoding.UTF8.GetByteCount(line);

            if (chunkBytes > 0 && _logBytesWritten + chunkBytes + bytes > _maxFileSizeBytes)
            {
                WriteChunkLocked(chunk);
                chunk.Clear();
                chunkBytes = 0;
            }

            chunk.Append(line);
            chunkBytes += bytes;
        }

        if (chunkBytes > 0)
        {
            WriteChunkLocked(chunk);
        }
    }

    /// <summary>调用方必须已持有 <see cref="_lock"/>。</summary>
    private static void WriteChunkLocked(StringBuilder chunk)
    {
        if (chunk.Length == 0) return;

        try
        {
            EnsureLogFileReadyLocked();

            if (_logBytesWritten >= _maxFileSizeBytes &&
                DateTime.UtcNow - _lastRotationFailureTime > TimeSpan.FromMinutes(1))
            {
                RotateLogsLocked();
            }

            byte[] bytes = Encoding.UTF8.GetBytes(chunk.ToString());
            WriteBytesLocked(bytes);
            _logBytesWritten += bytes.Length;
        }
        catch (Exception ioEx)
        {
            Trace.WriteLine($"[AppLogger] Write error: {ioEx.Message}");
        }
    }

    /// <summary>
    /// 追加一段字节。句柄<strong>不常开</strong>：Windows 的文件共享是双向的，
    /// 常开的写句柄（FileAccess.Write）会把所有以 FileShare.Read 打开文件的人挡在外面——
    /// 记事本、诊断面板、单元测试全中招。改成每批开合一次，系统调用次数仍然是每批一次，
    /// 而不再像旧实现那样每行 open/write/close。
    /// </summary>
    private static void WriteBytesLocked(byte[] bytes)
    {
        using var stream = new FileStream(
            _logFilePath,
            FileMode.Append,
            FileAccess.Write,
            FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 64 * 1024,
            FileOptions.None);

        stream.Write(bytes, 0, bytes.Length);

        // 推到操作系统缓冲就够了：进程被强杀也不丢，又不必每批都等物理落盘。
        stream.Flush();
    }

    /// <summary>调用方必须已持有 <see cref="_lock"/>。</summary>
    private static void EnsureLogFileReadyLocked()
    {
        if (_logFileReady) return;

        Directory.CreateDirectory(_logDirectory);

        bool isNew = !File.Exists(_logFilePath) || new FileInfo(_logFilePath).Length == 0;
        if (isNew)
        {
            string header =
                $"=== Remote Buddy Diagnostic Log Started at {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC (PID: {Environment.ProcessId}) ===" +
                Environment.NewLine;
            WriteHeaderLocked(header);
        }
        else
        {
            _logBytesWritten = new FileInfo(_logFilePath).Length;
        }

        _logFileReady = true;
    }

    /// <summary>调用方必须已持有 <see cref="_lock"/>。会连同 UTF-8 BOM 一起写。</summary>
    private static void WriteHeaderLocked(string header)
    {
        byte[] preamble = Encoding.UTF8.GetPreamble();
        byte[] content = Encoding.UTF8.GetBytes(header);
        byte[] combined = new byte[preamble.Length + content.Length];

        Buffer.BlockCopy(preamble, 0, combined, 0, preamble.Length);
        Buffer.BlockCopy(content, 0, combined, preamble.Length, content.Length);

        WriteBytesLocked(combined);
        _logBytesWritten = combined.Length;
    }

    /// <summary>调用方必须已持有 <see cref="_lock"/>。</summary>
    private static void RotateLogsLocked()
    {
        try
        {
            // 轮转是把当前文件改名。这里没有常开的句柄，但万一上一步写失败留了残余，
            // 也要让下一次写入重新走一遍「文件就绪」。
            _logFileReady = false;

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

            string header =
                $"=== Remote Buddy Diagnostic Log Rotated at {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC ===" +
                Environment.NewLine;

            WriteHeaderLocked(header);
            _logFileReady = true;
        }
        catch (Exception ex)
        {
            _lastRotationFailureTime = DateTime.UtcNow;
            _logFileReady = false;
            Trace.WriteLine($"[AppLogger] Failed to rotate logs (suppressing retries for 1 min): {ex.Message}");
        }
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

    /// <summary>
    /// 读回当前日志文件的全部内容。
    ///
    /// 异步落盘之后，直接用 <c>File.ReadAllText</c> 读会偶发「文件被另一进程占用」——
    /// 因为写批次正在持有句柄。这里先在写锁内把队列冲掉、再在锁内读，
    /// 保证读到的是完整内容，不会撞上写到一半的文件。
    /// </summary>
    public static string ReadLogFileSnapshot()
    {
        EnsureInitialized();

        lock (_lock)
        {
            DrainPendingLocked();

            try
            {
                return File.Exists(_logFilePath) ? File.ReadAllText(_logFilePath, Encoding.UTF8) : string.Empty;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 外部程序独占了这个文件。退回内存里的近期行，总比抛给调用方强。
                return string.Join(Environment.NewLine, _recentLines);
            }
        }
    }

    public static IReadOnlyList<string> GetRecentLogLines(int maxLines = DiagnosticLogLineLimit)
    {
        if (maxLines <= 0) return [];
        EnsureInitialized();

        // 不先冲一次，读到的永远是 100 毫秒前的日志。
        Flush();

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
