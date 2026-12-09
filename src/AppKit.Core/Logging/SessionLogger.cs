using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using AppKit.Core.Storage;

namespace AppKit.Core.Logging;

/// <summary>
/// Options controlling a <see cref="SessionLogger"/> instance: log directory, debug gating,
/// optional custom/fallback sinks, and clock injection for deterministic testing.
/// </summary>
public sealed record SessionLoggerOptions
{
    /// <summary>Directory where lazy <c>&lt;yyyyMMdd-HHmmss-utc&gt;.jsonl</c> files are created.</summary>
    public string? LogsDirectory { get; init; }

    /// <summary>Optional custom primary sink (e.g. elevated child handoff file or in-memory test sink).</summary>
    public ILogSink? Sink { get; init; }

    /// <summary>Optional fallback sink used if writing to the primary sink throws.</summary>
    public ILogSink? FallbackSink { get; init; }

    /// <summary>Whether <see cref="LogLevel.Debug"/> entries are emitted (defaults to <c>false</c>).</summary>
    public bool DebugEnabled { get; init; }

    /// <summary>Optional error stream for best-effort failure reporting (defaults to <see cref="Console.Error"/>).</summary>
    public TextWriter? ErrorOutput { get; init; }

    /// <summary>Optional clock for deterministic timestamps in tests.</summary>
    public TimeProvider? TimeProvider { get; init; }

    /// <summary>
    /// Checks an app's debug environment variable (e.g. <c>&lt;APPNAME&gt;_DEBUG=1</c>).
    /// </summary>
    public static bool IsDebugEnabledFromEnvironment(string envVarName)
    {
        var raw = Environment.GetEnvironmentVariable(envVarName);
        return string.Equals(raw?.Trim(), "1", StringComparison.Ordinal) ||
               string.Equals(raw?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Append-only UTF-8 JSON Lines session logger running on a single dedicated background thread.
/// Lazily claims <c>&lt;yyyyMMdd-HHmmss-utc&gt;.jsonl</c> via <see cref="FileMode.CreateNew"/> with
/// sequential collision suffixes (<c>-2</c>, <c>-3</c>, ...) and POSIX <c>0600</c> mode, masks credentials on every event, and
/// supports pre-open startup buffering plus raw JSONL import (for elevated child processes).
/// </summary>
public sealed class SessionLogger : IAppLogger, IDisposable
{
    private static readonly UTF8Encoding s_utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly JsonSerializerOptions s_lineOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };

    private static readonly JsonSerializerOptions s_dataOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly ILogSink _primarySink;
    private readonly ILogSink? _fallbackSink;
    private readonly bool _ownsPrimarySink;
    private readonly bool _debugEnabled;
    private readonly TextWriter _errorOutput;
    private readonly TimeProvider _time;
    private readonly BlockingCollection<Action> _queue = new();
    private readonly Thread _worker;
    private readonly SessionFileSink? _fileSink;
    private volatile bool _closed;

    public SessionLogger(SessionLoggerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Sink is null && string.IsNullOrWhiteSpace(options.LogsDirectory))
        {
            throw new ArgumentException("Either Sink or LogsDirectory must be configured.", nameof(options));
        }

        _debugEnabled = options.DebugEnabled;
        _errorOutput = options.ErrorOutput ?? Console.Error;
        _time = options.TimeProvider ?? TimeProvider.System;
        _fallbackSink = options.FallbackSink;

        if (options.Sink is not null)
        {
            _primarySink = options.Sink;
            _ownsPrimarySink = false;
        }
        else
        {
            _fileSink = new SessionFileSink(options.LogsDirectory!, _time);
            _primarySink = _fileSink;
            _ownsPrimarySink = true;
        }

        _worker = new Thread(RunWorker)
        {
            IsBackground = true,
            Name = "AppKit.SessionLogger",
        };
        _worker.Start();
    }

    /// <summary>Opens a file-backed session logger writing lazily to <paramref name="logsDirectory"/>.</summary>
    public static SessionLogger Open(string logsDirectory, bool debugEnabled = false, TimeProvider? timeProvider = null) =>
        new(new SessionLoggerOptions
        {
            LogsDirectory = logsDirectory,
            DebugEnabled = debugEnabled,
            TimeProvider = timeProvider,
        });

    /// <summary>Absolute path of the session <c>.jsonl</c> file once lazily created, or <c>null</c> before first write.</summary>
    public string? SessionFilePath => _fileSink?.FilePath;

    public void Debug(string eventName, string message, object? data = null, Exception? error = null)
    {
        if (!_debugEnabled)
        {
            return;
        }

        Log(LogLevel.Debug, eventName, message, data, error);
    }

    public void Info(string eventName, string message, object? data = null, Exception? error = null) =>
        Log(LogLevel.Info, eventName, message, data, error);

    public void Warn(string eventName, string message, object? data = null, Exception? error = null) =>
        Log(LogLevel.Warn, eventName, message, data, error);

    public void Error(string eventName, string message, object? data = null, Exception? error = null) =>
        Log(LogLevel.Error, eventName, message, data, error);

    /// <summary>Enqueues an entry with an explicit timestamp (used when draining startup-held entries).</summary>
    public void Log(
        LogLevel level,
        string eventName,
        string message,
        object? data = null,
        Exception? error = null,
        DateTimeOffset? timestamp = null)
    {
        if (_closed || (level == LogLevel.Debug && !_debugEnabled))
        {
            return;
        }

        var instant = timestamp ?? _time.GetUtcNow();
        var line = FormatLine(instant, level, eventName, message, data, error);
        EnqueueLine(line);
    }

    /// <summary>
    /// Enqueues pre-serialized single-line JSONL entries (e.g. imported from an elevated child process),
    /// ensuring credential redaction is applied to each line before writing.
    /// </summary>
    public void ImportRawLines(IEnumerable<string> jsonLines)
    {
        ArgumentNullException.ThrowIfNull(jsonLines);
        if (_closed)
        {
            return;
        }

        foreach (var raw in jsonLines)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var cleaned = raw.Replace("\r", string.Empty, StringComparison.Ordinal)
                .Replace("\n", string.Empty, StringComparison.Ordinal);
            EnqueueLine(CredentialMask.Apply(cleaned));
        }
    }

    /// <summary>Drains pending startup-held entries into this logger in their original order.</summary>
    public void DrainHeld(StartupLogHold hold)
    {
        ArgumentNullException.ThrowIfNull(hold);
        foreach (var entry in hold.TakeAll())
        {
            Log(entry.Level, entry.EventName, entry.Message, entry.Data, entry.Error, entry.Timestamp);
        }
    }

    /// <summary>
    /// Waits up to <paramref name="timeout"/> for all previously enqueued entries to reach the sink.
    /// Never deadlocks if called from the worker thread itself.
    /// </summary>
    public void Flush(TimeSpan timeout)
    {
        if (_closed || Thread.CurrentThread == _worker)
        {
            return;
        }

        var barrier = new ManualResetEventSlim(false);
        try
        {
            _queue.Add(() =>
            {
                try
                {
                    _primarySink.Flush();
                }
                catch
                {
                    // Best-effort flush.
                }
                finally
                {
                    barrier.Set();
                }
            });
        }
        catch (InvalidOperationException)
        {
            barrier.Dispose();
            return;
        }

        if (barrier.Wait(timeout))
        {
            barrier.Dispose();
        }
        // If timed out, leave barrier undisposed so the worker can still call Set() safely.
    }

    /// <summary>Stops accepting new events and waits up to <paramref name="drainTimeout"/> for the worker to drain.</summary>
    public void Close(TimeSpan drainTimeout)
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        _queue.CompleteAdding();

        var joined = Thread.CurrentThread == _worker || _worker.Join(drainTimeout);
        if (joined)
        {
            try
            {
                _primarySink.Flush();
                if (_ownsPrimarySink)
                {
                    _primarySink.Dispose();
                }
            }
            catch
            {
                // Best-effort shutdown.
            }

            _queue.Dispose();
        }
    }

    public void Dispose() => Close(TimeSpan.FromSeconds(2));

    internal static string FormatLine(
        DateTimeOffset timestamp,
        LogLevel level,
        string eventName,
        string message,
        object? data,
        Exception? error)
    {
        try
        {
            var root = new JsonObject
            {
                ["time"] = TimestampConventions.IsoMillis(timestamp),
                ["level"] = LevelString(level),
                ["event"] = eventName,
                ["message"] = CredentialMask.Apply(message),
            };

            if (data is not null)
            {
                var dataNode = SerializeData(data);
                if (dataNode is not null)
                {
                    root["data"] = dataNode;
                }
            }

            if (error is not null)
            {
                root["error"] = ErrorDiagnostic.ToJsonObject(error);
            }

            return root.ToJsonString(s_lineOptions);
        }
        catch (Exception ex)
        {
            try
            {
                var fallback = new JsonObject
                {
                    ["time"] = TimestampConventions.IsoMillis(timestamp),
                    ["level"] = "warn",
                    ["event"] = "log.serialize_failed",
                    ["message"] = "Log entry data could not be serialized",
                    ["data"] = new JsonObject
                    {
                        ["originalEvent"] = eventName,
                        ["originalMessage"] = CredentialMask.Apply(message),
                        ["serializationError"] = CredentialMask.Apply(ex.Message),
                    },
                };

                if (error is not null)
                {
                    fallback["error"] = ErrorDiagnostic.ToJsonObject(error);
                }

                return fallback.ToJsonString(s_lineOptions);
            }
            catch
            {
                return $"{{\"time\":\"{TimestampConventions.IsoMillis(timestamp)}\",\"level\":\"warn\",\"event\":\"log.serialize_failed\",\"message\":\"Log entry could not be serialized\"}}";
            }
        }
    }

    private static JsonObject? SerializeData(object data)
    {
        var node = data switch
        {
            JsonNode existing => existing.DeepClone(),
            _ => JsonSerializer.SerializeToNode(data, data.GetType(), s_dataOptions),
        };

        if (node is null)
        {
            return null;
        }

        var masked = CredentialMask.Apply(node);
        if (masked is JsonObject obj)
        {
            return obj.Count > 0 ? obj : null;
        }

        return new JsonObject { ["value"] = masked };
    }

    private static string LevelString(LogLevel level) => level switch
    {
        LogLevel.Debug => "debug",
        LogLevel.Info => "info",
        LogLevel.Warn => "warn",
        LogLevel.Error => "error",
        _ => "info",
    };

    private void EnqueueLine(string line)
    {
        try
        {
            _queue.Add(() => WriteLineBestEffort(line));
        }
        catch (InvalidOperationException)
        {
            // Queue completed or disposed during shutdown.
        }
    }

    private void WriteLineBestEffort(string line)
    {
        try
        {
            _primarySink.WriteLine(line);
            return;
        }
        catch (Exception primaryError)
        {
            if (_fallbackSink is not null)
            {
                try
                {
                    _fallbackSink.WriteLine(line);
                    return;
                }
                catch
                {
                    // Fall through to stderr reporting.
                }
            }

            try
            {
                _errorOutput.WriteLine($"AppKit.SessionLogger write failed: {CredentialMask.Apply(primaryError.Message)}");
                _errorOutput.WriteLine(line);
            }
            catch
            {
                // Logging is strictly best-effort and never throws.
            }
        }
    }

    private void RunWorker()
    {
        try
        {
            foreach (var work in _queue.GetConsumingEnumerable())
            {
                work();
            }
        }
        catch
        {
            // Never crash the process from the background log worker.
        }
    }

    private sealed class SessionFileSink(string logsDirectory, TimeProvider time) : ILogSink
    {
        private const int MaxSequentialCollisionAttempts = 10_000;
        private const string LowercaseAlphanumeric = "abcdefghijklmnopqrstuvwxyz0123456789";
        private volatile string? _filePath;

        public string? FilePath => _filePath;

        public void WriteLine(string jsonLine)
        {
            var path = _filePath ?? ClaimSessionFile();
            File.AppendAllText(path, jsonLine + "\n", s_utf8NoBom);
        }

        public void Flush()
        {
            // Each append opens, writes, and closes the file handle directly.
        }

        public void Dispose()
        {
        }

        private string ClaimSessionFile()
        {
            if (!Directory.Exists(logsDirectory))
            {
                if (OperatingSystem.IsWindows())
                {
                    Directory.CreateDirectory(logsDirectory);
                }
                else
                {
                    Directory.CreateDirectory(
                        logsDirectory,
                        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }
            }

            var stamp = TimestampConventions.FileStamp(time.GetUtcNow());

            for (var suffix = 1; suffix <= MaxSequentialCollisionAttempts; suffix++)
            {
                var name = suffix == 1
                    ? $"{stamp}.jsonl"
                    : $"{stamp}-{suffix}.jsonl";
                var candidate = Path.Combine(logsDirectory, name);

                try
                {
                    CreateOwnerOnlyFile(candidate, FileMode.CreateNew);
                    _filePath = candidate;
                    return candidate;
                }
                catch (IOException) when (File.Exists(candidate))
                {
                    // Concurrent launch in the same second; retry with next sequential suffix.
                }
            }

            var fallbackSuffix = RandomNumberGenerator.GetString(LowercaseAlphanumeric, 8);
            var fallback = Path.Combine(logsDirectory, $"{stamp}-{fallbackSuffix}.jsonl");
            CreateOwnerOnlyFile(fallback, FileMode.OpenOrCreate);
            _filePath = fallback;
            return fallback;
        }

        private static void CreateOwnerOnlyFile(string path, FileMode mode)
        {
            var options = new FileStreamOptions
            {
                Mode = mode,
                Access = FileAccess.Write,
                Share = FileShare.Read,
            };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            using var stream = new FileStream(path, options);
        }
    }
}

/// <summary>
/// Buffers early startup log events before the session log file is opened, so they can be
/// drained into <see cref="SessionLogger"/> with their original timestamps or flushed to
/// <see cref="Console.Error"/> if startup aborts.
/// </summary>
public sealed class StartupLogHold(TimeProvider? timeProvider = null)
{
    public sealed record HeldEntry(
        DateTimeOffset Timestamp,
        LogLevel Level,
        string EventName,
        string Message,
        object? Data,
        Exception? Error);

    private readonly Lock _gate = new();
    private readonly List<HeldEntry> _entries = [];
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    public void Add(LogLevel level, string eventName, string message, object? data = null, Exception? error = null)
    {
        lock (_gate)
        {
            _entries.Add(new HeldEntry(_time.GetUtcNow(), level, eventName, message, data, error));
        }
    }

    public IReadOnlyList<HeldEntry> TakeAll()
    {
        lock (_gate)
        {
            var copy = _entries.ToArray();
            _entries.Clear();
            return copy;
        }
    }

    /// <summary>
    /// Flushes buffered entries as JSON Lines to <paramref name="writer"/> (defaults to <see cref="Console.Error"/>),
    /// skipping <see cref="LogLevel.Debug"/> entries unless <paramref name="includeDebug"/> is <c>true</c>.
    /// </summary>
    public void FlushTo(TextWriter? writer = null, bool includeDebug = false)
    {
        var output = writer ?? Console.Error;
        foreach (var entry in TakeAll())
        {
            if (entry.Level == LogLevel.Debug && !includeDebug)
            {
                continue;
            }

            output.WriteLine(SessionLogger.FormatLine(
                entry.Timestamp,
                entry.Level,
                entry.EventName,
                entry.Message,
                entry.Data,
                entry.Error));
        }
    }
}

/// <summary>Simple <see cref="ILogSink"/> writing JSON Lines to any <see cref="TextWriter"/>.</summary>
public sealed class TextWriterLogSink(TextWriter writer, bool leaveOpen = true) : ILogSink
{
    private readonly TextWriter _writer = writer ?? throw new ArgumentNullException(nameof(writer));

    public void WriteLine(string jsonLine) => _writer.WriteLine(jsonLine);
    public void Flush() => _writer.Flush();

    public void Dispose()
    {
        if (!leaveOpen)
        {
            _writer.Dispose();
        }
    }
}
