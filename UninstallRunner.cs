using System.Diagnostics;

namespace MultiUninstaller;

public sealed class UninstallResult
{
    public required InstalledApp App { get; init; }
    public bool Success { get; init; }
    public bool Skipped { get; init; }
    public int ExitCode { get; init; } = -1;
    public string Note { get; init; } = "";
}

/// <summary>Runs silent uninstallers one at a time, with per-app timeout and optional process cleanup.</summary>
public sealed class UninstallRunner
{
    private const int AppTimeoutMinutes = 20;

    public bool CancelRequested { get; private set; }

    public void RequestCancel() => CancelRequested = true;

    public async Task<List<UninstallResult>> RunAsync(
        IReadOnlyList<InstalledApp> targets,
        bool killProcessesInInstallFolder,
        Action<string> log,
        Action<int, int, string> progress)
    {
        var results = new List<UninstallResult>(targets.Count);
        var index = 0;

        foreach (var app in targets)
        {
            if (CancelRequested)
            {
                log($"Cancelled by user — skipping: {app.Name}");
                results.Add(new UninstallResult { App = app, Skipped = true, Note = "Cancelled before start" });
                continue;
            }

            progress(index, targets.Count, app.Name);
            index++;
            results.Add(await UninstallOneAsync(app, killProcessesInInstallFolder, log));
        }

        progress(targets.Count, targets.Count, "Done");
        return results;
    }

    private async Task<UninstallResult> UninstallOneAsync(InstalledApp app, bool killProcesses, Action<string> log)
    {
        log($"── {app.Name} ──");
        var sw = Stopwatch.StartNew();

        try
        {
            if (killProcesses)
                KillProcessesFromInstallFolder(app, log);

            var command = SilentCommandBuilder.Build(app);
            if (command.Note != null)
                log($"  Note: {command.Note}");
            log($"  Installer type: {command.InstallerKind}");
            log($"  Command: \"{command.FileName}\" {command.Arguments}");

            var isMsiexec = Path.GetFileNameWithoutExtension(command.FileName).Equals("msiexec", StringComparison.OrdinalIgnoreCase);
            var hasPath = command.FileName.IndexOfAny(new[] { '\\', '/' }) >= 0;
            if (!isMsiexec && hasPath && !File.Exists(command.FileName))
                log("  Warning: the uninstaller executable was not found at the expected path; trying anyway…");

            var startInfo = new ProcessStartInfo
            {
                FileName = command.FileName,
                Arguments = command.Arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = SafeWorkingDirectory(command.FileName)
            };

            using var process = new Process { StartInfo = startInfo };

            try
            {
                process.Start();
            }
            catch (Exception ex)
            {
                log($"  ✗ Could not start the uninstaller: {ex.Message}");
                return Fail(app, -1, ex.Message);
            }

            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(AppTimeoutMinutes));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch { /* best effort */ }
                log($"  ✗ Timed out after {AppTimeoutMinutes} minutes — uninstaller was killed.");
                return Fail(app, -2, "Timed out");
            }

            var code = process.ExitCode;
            sw.Stop();

            if (IsSuccessExitCode(code))
            {
                var note = code switch
                {
                    0 => "OK",
                    1605 => "OK (product was not installed)",
                    3010 => "OK (a reboot is required)",
                    1641 => "OK (reboot was initiated by the installer)",
                    _ => $"OK (exit code {code})"
                };
                log($"  ✓ Finished in {sw.Elapsed.TotalSeconds:0.#}s — {note}.");
                return new UninstallResult { App = app, Success = true, ExitCode = code, Note = note };
            }

            log($"  ✗ Uninstaller exited with code {code} (0x{code:X8}) after {sw.Elapsed.TotalSeconds:0.#}s.");
            return Fail(app, code, $"Exit code {code} (0x{code:X8})");
        }
        catch (Exception ex)
        {
            log($"  ✗ Unexpected error: {ex.Message}");
            return Fail(app, -3, ex.Message);
        }
    }

    private static UninstallResult Fail(InstalledApp app, int code, string note) =>
        new() { App = app, Success = false, ExitCode = code, Note = note };

    private static bool IsSuccessExitCode(int code) =>
        code is 0 or 1605 or 1641 or 3010;

    private static void KillProcessesFromInstallFolder(InstalledApp app, Action<string> log)
    {
        var location = app.InstallLocation;
        if (string.IsNullOrWhiteSpace(location)) return;

        string folder;
        try { folder = Path.GetFullPath(location.Trim().Trim('"')); }
        catch { return; }

        if (!Directory.Exists(folder)) return;

        var prefix = folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var killed = 0;

        foreach (var process in Process.GetProcesses())
        {
            string? modulePath = null;
            try { modulePath = process.MainModule?.FileName; }
            catch { /* 32/64-bit access or system process — skip */ }

            if (modulePath == null) continue;
            if (!modulePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            if (process.Id == Environment.ProcessId) continue;

            try
            {
                log($"  Stopping process {process.ProcessName} (PID {process.Id}) from install folder…");
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
                killed++;
            }
            catch (Exception ex)
            {
                log($"  Warning: could not stop {process.ProcessName}: {ex.Message}");
            }
        }

        if (killed > 0)
            log($"  Stopped {killed} process(es).");
    }

    private static string SafeWorkingDirectory(string fileName)
    {
        try
        {
            var dir = Path.GetDirectoryName(fileName);
            return dir != null && Directory.Exists(dir) ? dir : Environment.SystemDirectory;
        }
        catch
        {
            return Environment.SystemDirectory;
        }
    }
}
