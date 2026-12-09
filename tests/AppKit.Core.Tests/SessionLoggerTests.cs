using System.Text.Json;
using AppKit.Core.Logging;
using Xunit;

namespace AppKit.Core.Tests;

public sealed class SessionLoggerTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"appkit-log-tests-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup errors.
        }
    }

    [Fact]
    public void SessionLogger_CreatesFileLazilyWithCollisionSuffixAndMasksEntries()
    {
        var fixedNow = new FixedTimeProvider(new DateTimeOffset(2026, 12, 9, 6, 30, 0, TimeSpan.Zero));
        var logsDir = Path.Combine(_tempDir, "logs");

        using var logger1 = SessionLogger.Open(logsDir, debugEnabled: false, timeProvider: fixedNow);
        Assert.Null(logger1.SessionFilePath);
        Assert.False(Directory.Exists(logsDir));

        // Debug is gated off and does not create the file.
        logger1.Debug("internal.tick", "ignored");
        logger1.Flush(TimeSpan.FromSeconds(2));
        Assert.Null(logger1.SessionFilePath);

        logger1.Info("app.start", "Started with Bearer supersecret", new { path = "/Users/test", token = "abc" });
        logger1.Flush(TimeSpan.FromSeconds(2));

        Assert.NotNull(logger1.SessionFilePath);
        Assert.EndsWith("20261209-063000-utc.jsonl", logger1.SessionFilePath);

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                File.GetUnixFileMode(logsDir));
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite,
                File.GetUnixFileMode(logger1.SessionFilePath!));
        }

        // Second concurrent launch in the same second gets a collision suffix.
        using var logger2 = SessionLogger.Open(logsDir, debugEnabled: true, timeProvider: fixedNow);
        logger2.Debug("app.debug", "Second session");
        logger2.Flush(TimeSpan.FromSeconds(2));

        Assert.NotNull(logger2.SessionFilePath);
        Assert.NotEqual(logger1.SessionFilePath, logger2.SessionFilePath);
        Assert.Contains("20261209-063000-utc-", Path.GetFileName(logger2.SessionFilePath));

        var line = File.ReadAllLines(logger1.SessionFilePath!).Single();
        using var doc = JsonDocument.Parse(line);
        Assert.Equal("2026-12-09T06:30:00.000Z", doc.RootElement.GetProperty("time").GetString());
        Assert.Equal("info", doc.RootElement.GetProperty("level").GetString());
        Assert.Equal("app.start", doc.RootElement.GetProperty("event").GetString());
        Assert.Equal("Started with Bearer [REDACTED]", doc.RootElement.GetProperty("message").GetString());
        Assert.Equal("[REDACTED]", doc.RootElement.GetProperty("data").GetProperty("token").GetString());
        Assert.Equal("/Users/test", doc.RootElement.GetProperty("data").GetProperty("path").GetString());
    }

    [Fact]
    public void SessionLogger_SupportsStartupHoldDrainAndRawImportAndFallbackSink()
    {
        var fixedNow = new FixedTimeProvider(new DateTimeOffset(2026, 12, 9, 7, 0, 0, TimeSpan.Zero));
        var hold = new StartupLogHold(fixedNow);
        hold.Add(LogLevel.Warn, "storage.permissions", "Tightened root");

        var output = new StringWriter();
        using var sink = new TextWriterLogSink(output);
        using var logger = new SessionLogger(new SessionLoggerOptions
        {
            Sink = sink,
            TimeProvider = fixedNow,
        });

        logger.DrainHeld(hold);
        logger.ImportRawLines(["""{"time":"2026-12-09T07:00:01.000Z","level":"info","event":"child.apply","message":"api_key=xyz"}"""]);
        logger.Close(TimeSpan.FromSeconds(2));

        var lines = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Contains("storage.permissions", lines[0]);
        Assert.Contains("api_key=[REDACTED]", lines[1]);
    }

    [Fact]
    public void StartupLogHold_FlushToSkipsDebugByDefaultAndIncludesWhenRequested()
    {
        var fixedNow = new FixedTimeProvider(new DateTimeOffset(2026, 12, 9, 7, 5, 0, TimeSpan.Zero));
        var hold = new StartupLogHold(fixedNow);
        hold.Add(LogLevel.Debug, "startup.probe", "Verbose probe detail");
        hold.Add(LogLevel.Info, "startup.begin", "Launching app");
        hold.Add(LogLevel.Warn, "startup.warn", "Fallback path used");

        var defaultOut = new StringWriter();
        hold.FlushTo(defaultOut);
        Assert.Equal(0, hold.Count);

        var defaultLines = defaultOut.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, defaultLines.Length);
        Assert.DoesNotContain("startup.probe", defaultOut.ToString());
        Assert.Contains("startup.begin", defaultLines[0]);
        Assert.Contains("startup.warn", defaultLines[1]);

        hold.Add(LogLevel.Debug, "startup.probe", "Verbose probe detail");
        hold.Add(LogLevel.Error, "startup.abort", "Fatal startup error");

        var debugOut = new StringWriter();
        hold.FlushTo(debugOut, includeDebug: true);
        Assert.Equal(0, hold.Count);

        var debugLines = debugOut.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, debugLines.Length);
        Assert.Contains("startup.probe", debugLines[0]);
        Assert.Contains("startup.abort", debugLines[1]);
    }

    [Fact]
    public void SessionLogger_HandlesUnserializableDataWithWarningFallback()
    {
        var output = new StringWriter();
        using var sink = new TextWriterLogSink(output);
        using var logger = new SessionLogger(new SessionLoggerOptions { Sink = sink });

        var self = new CyclicNode();
        self.Self = self;
        logger.Info("cycle.test", "Trying cyclic payload", self);
        logger.Close(TimeSpan.FromSeconds(2));

        var line = output.ToString().Trim();
        using var doc = JsonDocument.Parse(line);
        Assert.Equal("warn", doc.RootElement.GetProperty("level").GetString());
        Assert.Equal("log.serialize_failed", doc.RootElement.GetProperty("event").GetString());
    }

    private sealed class CyclicNode
    {
        public CyclicNode? Self { get; set; }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
