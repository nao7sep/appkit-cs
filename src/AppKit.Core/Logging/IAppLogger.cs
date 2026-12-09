namespace AppKit.Core.Logging;

/// <summary>Structured log severity levels matching the universal JSON Lines envelope.</summary>
public enum LogLevel
{
    Debug,
    Info,
    Warn,
    Error,
}

/// <summary>Structured diagnostic log interface used across domain and UI layers.</summary>
public interface IAppLogger
{
    void Debug(string eventName, string message, object? data = null, Exception? error = null);
    void Info(string eventName, string message, object? data = null, Exception? error = null);
    void Warn(string eventName, string message, object? data = null, Exception? error = null);
    void Error(string eventName, string message, object? data = null, Exception? error = null);
    void Flush(TimeSpan timeout);
}

/// <summary>
/// Pluggable output sink receiving serialized single-line UTF-8 JSON Lines entries
/// (for session files, elevated child handoff files, stdout, or test capture).
/// </summary>
public interface ILogSink : IDisposable
{
    void WriteLine(string jsonLine);
    void Flush();
}
