using System.Text.Json;
using System.Text.RegularExpressions;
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

        // Second and third launches in the same second claim sequential -2, -3 suffixes.
        using var logger2 = SessionLogger.Open(logsDir, debugEnabled: true, timeProvider: fixedNow);
        logger2.Debug("app.debug", "Second session");
        logger2.Flush(TimeSpan.FromSeconds(2));

        Assert.NotNull(logger2.SessionFilePath);
        Assert.NotEqual(logger1.SessionFilePath, logger2.SessionFilePath);
        Assert.Equal("20261209-063000-utc-2.jsonl", Path.GetFileName(logger2.SessionFilePath));
        Assert.Matches(@"^[a-z0-9-]+\.jsonl$", Path.GetFileName(logger2.SessionFilePath)!);
        Assert.DoesNotContain("_", Path.GetFileName(logger2.SessionFilePath)!);

        using var logger3 = SessionLogger.Open(logsDir, debugEnabled: true, timeProvider: fixedNow);
        logger3.Debug("app.debug", "Third session");
        logger3.Flush(TimeSpan.FromSeconds(2));

        Assert.NotNull(logger3.SessionFilePath);
        Assert.Equal("20261209-063000-utc-3.jsonl", Path.GetFileName(logger3.SessionFilePath));
        Assert.Matches(@"^[a-z0-9-]+\.jsonl$", Path.GetFileName(logger3.SessionFilePath)!);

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
    public async Task SessionLogger_ConcurrentSameSecondLoggersClaimSequentialLowercaseHyphenFilenames()
    {
        var fixedNow = new FixedTimeProvider(new DateTimeOffset(2026, 12, 9, 6, 45, 0, TimeSpan.Zero));
        var logsDir = Path.Combine(_tempDir, "concurrent-logs");

        using var logger1 = SessionLogger.Open(logsDir, debugEnabled: false, timeProvider: fixedNow);
        using var logger2 = SessionLogger.Open(logsDir, debugEnabled: false, timeProvider: fixedNow);

        using var startGate = new ManualResetEventSlim(false);
        var ct = TestContext.Current.CancellationToken;
        var tasks = new[]
        {
            Task.Run(() =>
            {
                startGate.Wait(ct);
                logger1.Info("app.start", "Session A");
                logger1.Flush(TimeSpan.FromSeconds(2));
            }, ct),
            Task.Run(() =>
            {
                startGate.Wait(ct);
                logger2.Info("app.start", "Session B");
                logger2.Flush(TimeSpan.FromSeconds(2));
            }, ct),
        };

        startGate.Set();
        await Task.WhenAll(tasks);

        var fileNames = new[]
        {
            Path.GetFileName(logger1.SessionFilePath!),
            Path.GetFileName(logger2.SessionFilePath!),
        }.OrderBy(static name => name, StringComparer.Ordinal).ToArray();

        Assert.Equal(["20261209-064500-utc-2.jsonl", "20261209-064500-utc.jsonl"], fileNames);
        foreach (var fileName in fileNames)
        {
            Assert.True(Regex.IsMatch(fileName, @"^[a-z0-9-]+\.jsonl$"), $"Unexpected log filename: {fileName}");
            Assert.DoesNotContain("_", fileName);
        }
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
        logger.ImportRawLines([
            """{"time":"2026-12-09T07:00:01.000Z","level":"info","event":"child.apply","message":"api_key=xyz"}""",
            """{"time":"2026-12-09T07:00:02.000Z","level":"info","event":"child.path","data":{"path":"C:\\tmp\\cookie=sample.txt","note":"authorization: Bearer secret-123"}}""",
            """{"time":"2026-12-09T07:00:03.000Z","level":"info","event":"child.dup","data":{"a":1,"a":2}}""",
            """{"time":"2026-12-09T07:00:04.000Z","level":"info","event":"child.surrogate","message":"\uD800"}""",
            """{"time":"2026-12-09T07:00:05.000Z","level":"info","event":"child.after","message":"survived"}""",
        ]);
        logger.Close(TimeSpan.FromSeconds(2));

        var lines = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(6, lines.Length);
        using var importedPathDoc = JsonDocument.Parse(lines[2]);
        Assert.Equal("child.path", importedPathDoc.RootElement.GetProperty("event").GetString());
        Assert.DoesNotContain("sample.txt", importedPathDoc.RootElement.GetProperty("data").GetProperty("path").GetString());
        Assert.DoesNotContain("secret-123", importedPathDoc.RootElement.GetProperty("data").GetProperty("note").GetString());
        using var dupFallback = JsonDocument.Parse(lines[3]);
        Assert.Equal("log.import_failed", dupFallback.RootElement.GetProperty("event").GetString());
        using var surrogateFallback = JsonDocument.Parse(lines[4]);
        Assert.Equal("log.import_failed", surrogateFallback.RootElement.GetProperty("event").GetString());
        using var survivedDoc = JsonDocument.Parse(lines[5]);
        Assert.Equal("child.after", survivedDoc.RootElement.GetProperty("event").GetString());
        Assert.Contains("storage.permissions", lines[0]);
        Assert.Contains("api_key=[REDACTED]", lines[1]);
    }

    [Fact]
    public void SessionLogger_FileStampNamesFileWithoutFreezingEventTimestamps()
    {
        var logsDir = Path.Combine(_tempDir, "stamped-logs");
        var pastSession = new DateTimeOffset(2025, 1, 2, 3, 4, 5, TimeSpan.Zero);
        var liveClock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 9, 8, 30, 0, TimeSpan.Zero));

        using var logger = new SessionLogger(new SessionLoggerOptions
        {
            LogsDirectory = logsDir,
            FileStamp = pastSession,
            TimeProvider = liveClock,
        });
        logger.Info("child.start", "Running");
        logger.Close(TimeSpan.FromSeconds(2));

        Assert.Equal("20250102-030405-utc.jsonl", Path.GetFileName(logger.SessionFilePath));
        var line = File.ReadAllLines(logger.SessionFilePath!).Single();
        using var doc = JsonDocument.Parse(line);
        Assert.Equal("2026-12-09T08:30:00.000Z", doc.RootElement.GetProperty("time").GetString());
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
        Assert.Empty(hold.TakeAll());

        var defaultLines = defaultOut.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, defaultLines.Length);
        Assert.DoesNotContain("startup.probe", defaultOut.ToString());
        Assert.Contains("startup.begin", defaultLines[0]);
        Assert.Contains("startup.warn", defaultLines[1]);

        hold.Add(LogLevel.Debug, "startup.probe", "Verbose probe detail");
        hold.Add(LogLevel.Error, "startup.abort", "Fatal startup error");

        var debugOut = new StringWriter();
        hold.FlushTo(debugOut, includeDebug: true);
        Assert.Empty(hold.TakeAll());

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

    [Fact]
    public void SessionLogger_ContainsThrowingExceptionMessageWithoutThrowing()
    {
        var output = new StringWriter();
        using var sink = new TextWriterLogSink(output);
        using var logger = new SessionLogger(new SessionLoggerOptions { Sink = sink });

        logger.Error("fault.test", "Operation failed", error: new ThrowingMessageException());
        logger.Close(TimeSpan.FromSeconds(2));

        var line = output.ToString().Trim();
        using var doc = JsonDocument.Parse(line);
        Assert.Equal("warn", doc.RootElement.GetProperty("level").GetString());
        Assert.Equal("log.serialize_failed", doc.RootElement.GetProperty("event").GetString());
    }

    private sealed class ThrowingMessageException : Exception
    {
        public override string Message => throw new InvalidOperationException("broken exception message");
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
