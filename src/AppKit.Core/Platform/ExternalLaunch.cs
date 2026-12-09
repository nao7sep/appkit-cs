using System.Diagnostics;

namespace AppKit.Core.Platform;

/// <summary>
/// Cross-platform OS file-manager reveal (<c>open -R</c>, <c>explorer.exe /select</c>, <c>xdg-open</c>)
/// and logs-folder opener. Pure .NET with zero UI toolkit dependencies.
/// </summary>
public static class ExternalLaunch
{
    /// <summary>
    /// Opens the OS file manager revealing <paramref name="targetPath"/> when it is an existing file,
    /// or opening it directly when it is a directory.
    /// </summary>
    public static Task RevealInFileManagerAsync(string targetPath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);
        var fullPath = Path.GetFullPath(targetPath);
        var isFile = File.Exists(fullPath);
        var startInfo = BuildFileManagerStartInfo(fullPath, revealFile: isFile);
        return RunExternalProcessAsync(startInfo, fullPath, cancellationToken);
    }

    /// <summary>
    /// Ensures <paramref name="logsDirectory"/> exists and opens it in the OS file manager,
    /// revealing <paramref name="sessionFilePath"/> inside it when that session file exists.
    /// </summary>
    public static Task OpenLogsFolderAsync(
        string logsDirectory,
        string? sessionFilePath = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logsDirectory);
        var fullDir = Path.GetFullPath(logsDirectory);
        Directory.CreateDirectory(fullDir);

        var hasFile = !string.IsNullOrWhiteSpace(sessionFilePath) && File.Exists(sessionFilePath);
        var target = hasFile ? Path.GetFullPath(sessionFilePath!) : fullDir;
        var startInfo = BuildFileManagerStartInfo(target, revealFile: hasFile);
        return RunExternalProcessAsync(startInfo, target, cancellationToken);
    }

    /// <summary>
    /// Wraps a boolean launch call (such as Avalonia's <c>TopLevel.Launcher.LaunchUriAsync</c>)
    /// so a <c>false</c> return surfaces as an explicit <see cref="IOException"/> instead of failing silently.
    /// </summary>
    public static async Task RequireSuccessAsync(Task<bool> launchTask, string target)
    {
        ArgumentNullException.ThrowIfNull(launchTask);
        if (!await launchTask.ConfigureAwait(false))
        {
            throw new IOException($"The operating system declined to open '{target}'.");
        }
    }

    internal static ProcessStartInfo BuildFileManagerStartInfo(string target, bool revealFile)
    {
        if (OperatingSystem.IsMacOS())
        {
            var psi = new ProcessStartInfo("open") { UseShellExecute = false };
            if (revealFile)
            {
                psi.ArgumentList.Add("-R");
            }

            psi.ArgumentList.Add(target);
            return psi;
        }

        if (OperatingSystem.IsWindows())
        {
            if (revealFile)
            {
                // explorer.exe parses /select,"<path>" as one raw command-line token.
                return new ProcessStartInfo("explorer.exe")
                {
                    UseShellExecute = false,
                    Arguments = $"/select,\"{target}\"",
                };
            }

            var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
            psi.ArgumentList.Add(target);
            return psi;
        }

        // Linux / other POSIX: xdg-open opens directories cleanly (reveal parent directory for files).
        var linuxTarget = revealFile ? (Path.GetDirectoryName(target) ?? target) : target;
        var linuxPsi = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
        linuxPsi.ArgumentList.Add(linuxTarget);
        return linuxPsi;
    }

    private static async Task RunExternalProcessAsync(
        ProcessStartInfo startInfo,
        string target,
        CancellationToken cancellationToken)
    {
        using var process = Process.Start(startInfo)
            ?? throw new IOException($"Could not start '{startInfo.FileName}' for '{target}'.");

        if (OperatingSystem.IsWindows())
        {
            // explorer.exe routinely exits with status 1 even when opening a folder succeeds.
            return;
        }

        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            throw new IOException(
                $"'{startInfo.FileName}' exited with code {process.ExitCode} while opening '{target}'.");
        }
    }
}
