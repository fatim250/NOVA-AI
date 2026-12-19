using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace NovaUpdater;

internal sealed class UpdateInstallPlan
{
    public string Product { get; set; } = string.Empty; // WindowsNotch | WindowsNotchPro
    public string PreviousVersion { get; set; } = string.Empty;
    public string TargetVersion { get; set; } = string.Empty;
    public string ExpectedExecutable { get; set; } = string.Empty; // WindowsNotch.exe | NOVA.exe
    public string ExpectedExeSha256 { get; set; } = string.Empty;
    public int ParentPid { get; set; }
    public string InstallDir { get; set; } = string.Empty;
    public string StageDir { get; set; } = string.Empty;
    public string BackupDir { get; set; } = string.Empty;
    public string UserDataDir { get; set; } = string.Empty;
    public string StatusFilePath { get; set; } = string.Empty;
    public string VerificationSentinelPath { get; set; } = string.Empty;
}

internal sealed class UpdaterStatusRecord
{
    public string Product { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty; // Installing | RestartRequired | Completed | RollingBack | Failed
    public string InstalledVersion { get; set; } = string.Empty;
    public string TargetVersion { get; set; } = string.Empty;
    public bool RolledBack { get; set; }
    public bool UserDataPreserved { get; set; } = true;
    public string Message { get; set; } = string.Empty;
    public string? Error { get; set; }
    public string UpdatedAtUtc { get; set; } = DateTime.UtcNow.ToString("O");
}

/// <summary>
/// Minimal, least-privilege out-of-process updater bootstrapper for NOVA-AI
/// (supports both WindowsNotch and WindowsNotchPro).
/// Performs:
///   1. Plan validation & re-verification of staged executable SHA-256
///   2. Graceful wait for running app exit
///   3. Application backup + read-only config safety snapshot (never overwrites user data)
///   4. Safe confined file replacement (supports updating NovaUpdater.exe itself)
///   5. Post-update startup verification
///   6. Automatic rollback to last known working version on any install or startup failure
/// </summary>
internal static class Program
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public static int Main(string[] args)
    {
        string? planPath = ParsePlanPath(args);
        if (string.IsNullOrWhiteSpace(planPath) || !File.Exists(planPath))
        {
            return 2;
        }

        UpdateInstallPlan? plan;
        try
        {
            var json = File.ReadAllText(planPath, Encoding.UTF8);
            plan = JsonSerializer.Deserialize<UpdateInstallPlan>(json, JsonOpts);
        }
        catch
        {
            return 3;
        }

        if (plan is null)
        {
            return 4;
        }

        if (!ValidatePlan(plan, out var validationError))
        {
            if (!string.IsNullOrWhiteSpace(plan.StatusFilePath))
            {
                WriteStatus(plan.StatusFilePath, new UpdaterStatusRecord
                {
                    Product = plan.Product,
                    State = "Failed",
                    InstalledVersion = plan.PreviousVersion,
                    TargetVersion = plan.TargetVersion,
                    Message = "Invalid update plan.",
                    Error = validationError,
                });
            }
            return 4;
        }

        WriteStatus(plan.StatusFilePath, new UpdaterStatusRecord
        {
            Product = plan.Product,
            State = "Installing",
            InstalledVersion = plan.PreviousVersion,
            TargetVersion = plan.TargetVersion,
            Message = $"Waiting for {plan.Product} to close gracefully...",
        });

        // 1. Wait gracefully for the running NOVA process to exit (never forcefully kill during ordinary updates)
        if (!WaitForParentExit(plan.ParentPid, TimeSpan.FromSeconds(30)))
        {
            WriteStatus(plan.StatusFilePath, new UpdaterStatusRecord
            {
                Product = plan.Product,
                State = "Failed",
                InstalledVersion = plan.PreviousVersion,
                TargetVersion = plan.TargetVersion,
                Message = $"{plan.Product} is still running. Close it and retry installation.",
                Error = "Timed out waiting for the running application to close gracefully.",
            });
            return 5;
        }

        // Small grace pause so Windows releases file handles on HDD/antivirus scanners
        Thread.Sleep(400);

        // 2. Re-verify staged executable SHA-256 before modifying the installation directory
        var stagedExePath = Path.Combine(plan.StageDir, plan.ExpectedExecutable);
        if (!File.Exists(stagedExePath))
        {
            WriteStatus(plan.StatusFilePath, new UpdaterStatusRecord
            {
                Product = plan.Product,
                State = "Failed",
                InstalledVersion = plan.PreviousVersion,
                TargetVersion = plan.TargetVersion,
                Message = "Staged executable was not found.",
                Error = $"Expected staged executable '{plan.ExpectedExecutable}' is missing.",
            });
            return 6;
        }

        if (!string.IsNullOrWhiteSpace(plan.ExpectedExeSha256))
        {
            var actualExeHash = ComputeFileSha256Hex(stagedExePath);
            if (!FixedTimeHexEquals(actualExeHash, plan.ExpectedExeSha256))
            {
                WriteStatus(plan.StatusFilePath, new UpdaterStatusRecord
                {
                    Product = plan.Product,
                    State = "Failed",
                    InstalledVersion = plan.PreviousVersion,
                    TargetVersion = plan.TargetVersion,
                    Message = "Staged executable integrity check failed.",
                    Error = "Staged executable SHA-256 mismatch before file swap. Installation aborted.",
                });
                return 7;
            }
        }

        bool backupCreated = false;
        Process? launchedProcess = null;
        try
        {
            // 3. Create full rollback backup of current application files + read-only config safety copy
            WriteStatus(plan.StatusFilePath, new UpdaterStatusRecord
            {
                Product = plan.Product,
                State = "Installing",
                InstalledVersion = plan.PreviousVersion,
                TargetVersion = plan.TargetVersion,
                Message = $"Backing up {plan.Product} v{plan.PreviousVersion}...",
            });

            CreateBackup(plan);
            backupCreated = true;

            // 4. Swap staged application files into InstallDir (never touching UserDataDir)
            WriteStatus(plan.StatusFilePath, new UpdaterStatusRecord
            {
                Product = plan.Product,
                State = "Installing",
                InstalledVersion = plan.PreviousVersion,
                TargetVersion = plan.TargetVersion,
                Message = $"Installing {plan.Product} v{plan.TargetVersion}...",
            });

            ApplyStagedFiles(plan.StageDir, plan.InstallDir);

            // Clear any old post-update verification sentinel before launching updated app
            TryDeleteFile(plan.VerificationSentinelPath);

            // 5. Launch updated application with startup verification flag
            var targetExePath = Path.Combine(plan.InstallDir, plan.ExpectedExecutable);
            if (!File.Exists(targetExePath))
            {
                throw new FileNotFoundException($"Installed executable not found after copy: {plan.ExpectedExecutable}");
            }

            WriteStatus(plan.StatusFilePath, new UpdaterStatusRecord
            {
                Product = plan.Product,
                State = "RestartRequired",
                InstalledVersion = plan.PreviousVersion,
                TargetVersion = plan.TargetVersion,
                Message = $"Launching {plan.Product} v{plan.TargetVersion} and verifying startup...",
            });

            var psi = new ProcessStartInfo
            {
                FileName = targetExePath,
                WorkingDirectory = plan.InstallDir,
                UseShellExecute = false,
            };
            psi.ArgumentList.Add("--post-update-verify");
            psi.ArgumentList.Add(plan.TargetVersion);
            launchedProcess = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start updated application process.");

            // 6. Verify updated application stays alive AND writes its startup verification sentinel
            bool verified = WaitForStartupVerification(launchedProcess, plan.VerificationSentinelPath, plan.TargetVersion, TimeSpan.FromSeconds(25));
            if (!verified)
            {
                throw new InvalidOperationException($"Updated {plan.Product} v{plan.TargetVersion} did not confirm healthy startup within 25 seconds.");
            }

            // 7. Verified! Report Completed and ONLY NOW clean up staging + rollback backup
            WriteStatus(plan.StatusFilePath, new UpdaterStatusRecord
            {
                Product = plan.Product,
                State = "Completed",
                InstalledVersion = plan.TargetVersion,
                TargetVersion = plan.TargetVersion,
                RolledBack = false,
                UserDataPreserved = true,
                Message = $"Successfully updated {plan.Product} to v{plan.TargetVersion}. All user settings, credentials, memory, and task history preserved.",
            });

            TryDeleteDirectory(plan.StageDir);
            TryDeleteDirectory(plan.BackupDir);
            TryDeleteFile(planPath);
            return 0;
        }
        catch (Exception ex)
        {
            // Automatic Rollback on install or startup verification failure
            WriteStatus(plan.StatusFilePath, new UpdaterStatusRecord
            {
                Product = plan.Product,
                State = "RollingBack",
                InstalledVersion = plan.PreviousVersion,
                TargetVersion = plan.TargetVersion,
                RolledBack = false,
                UserDataPreserved = true,
                Message = $"Update failed. Restoring {plan.Product} v{plan.PreviousVersion}...",
                Error = ex.Message,
            });

            TryStopProcess(launchedProcess);
            Thread.Sleep(350);

            if (backupCreated)
            {
                try
                {
                    RestoreBackup(plan);
                }
                catch (Exception rbEx)
                {
                    WriteStatus(plan.StatusFilePath, new UpdaterStatusRecord
                    {
                        Product = plan.Product,
                        State = "Failed",
                        InstalledVersion = plan.PreviousVersion,
                        TargetVersion = plan.TargetVersion,
                        RolledBack = false,
                        UserDataPreserved = true,
                        Message = "Rollback encountered an error. Backup directory was preserved for manual recovery.",
                        Error = $"{ex.Message} | Rollback error: {rbEx.Message}",
                    });
                    return 9;
                }
            }

            WriteStatus(plan.StatusFilePath, new UpdaterStatusRecord
            {
                Product = plan.Product,
                State = "Failed",
                InstalledVersion = plan.PreviousVersion,
                TargetVersion = plan.TargetVersion,
                RolledBack = true,
                UserDataPreserved = true,
                Message = $"Update to v{plan.TargetVersion} failed and was safely rolled back to v{plan.PreviousVersion}.",
                Error = ex.Message,
            });

            // Relaunch the restored previous working version so the user is never stranded
            try
            {
                var restoredExe = Path.Combine(plan.InstallDir, plan.ExpectedExecutable);
                if (File.Exists(restoredExe))
                {
                    var relaunch = new ProcessStartInfo
                    {
                        FileName = restoredExe,
                        WorkingDirectory = plan.InstallDir,
                        UseShellExecute = false,
                    };
                    relaunch.ArgumentList.Add("--post-update-rollback");
                    relaunch.ArgumentList.Add(plan.PreviousVersion);
                    Process.Start(relaunch);
                }
            }
            catch
            {
                // Best-effort relaunch after rollback
            }

            return 8;
        }
    }

    private static string? ParsePlanPath(string[] args)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--plan", StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }
        return null;
    }

    private static bool ValidatePlan(UpdateInstallPlan plan, out string error)
    {
        error = string.Empty;
        if (plan.Product is not ("NOVA" or "WindowsNotch" or "WindowsNotchPro"))
        {
            error = $"Unsupported product identity: '{plan.Product}'.";
            return false;
        }

        string expectedExe = plan.Product == "WindowsNotch" ? "WindowsNotch.exe" : "NOVA.exe";
        if (!string.Equals(plan.ExpectedExecutable, expectedExe, StringComparison.OrdinalIgnoreCase))
        {
            error = $"Executable mismatch: {plan.Product} requires {expectedExe}, got '{plan.ExpectedExecutable}'.";
            return false;
        }

        // Prevent legacy WindowsNotch / WindowsNotchPro packages from silently overwriting a unified NOVA installation
        if (string.Equals(plan.Product, "NOVA", StringComparison.OrdinalIgnoreCase) &&
            (plan.StageDir.Contains("WindowsNotch-", StringComparison.OrdinalIgnoreCase) ||
             plan.StageDir.Contains("WindowsNotchPro-", StringComparison.OrdinalIgnoreCase)))
        {
            error = "Blocked legacy edition package from overwriting unified NOVA.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(plan.InstallDir) ||
            string.IsNullOrWhiteSpace(plan.StageDir) ||
            string.IsNullOrWhiteSpace(plan.BackupDir) ||
            string.IsNullOrWhiteSpace(plan.StatusFilePath) ||
            string.IsNullOrWhiteSpace(plan.VerificationSentinelPath))
        {
            error = "Update plan is missing required directory or status paths.";
            return false;
        }

        if (!Directory.Exists(plan.InstallDir) || !Directory.Exists(plan.StageDir))
        {
            error = "InstallDir or StageDir does not exist.";
            return false;
        }

        return true;
    }

    private static bool WaitForParentExit(int pid, TimeSpan timeout)
    {
        if (pid <= 0) return true;
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                using var proc = Process.GetProcessById(pid);
                if (proc.HasExited) return true;
            }
            catch (ArgumentException)
            {
                return true; // Process already exited
            }
            catch
            {
                return true;
            }
            Thread.Sleep(250);
        }
        return false;
    }

    private static void CreateBackup(UpdateInstallPlan plan)
    {
        TryDeleteDirectory(plan.BackupDir);
        var appBackupDir = Path.Combine(plan.BackupDir, "app");
        Directory.CreateDirectory(appBackupDir);

        CopyDirectoryConfined(plan.InstallDir, appBackupDir);

        // Save read-only safety copy of user settings.json without modifying UserDataDir
        if (!string.IsNullOrWhiteSpace(plan.UserDataDir) && Directory.Exists(plan.UserDataDir))
        {
            var settingsSrc = Path.Combine(plan.UserDataDir, "settings.json");
            if (File.Exists(settingsSrc))
            {
                var cfgBackupDir = Path.Combine(plan.BackupDir, "config_backup");
                Directory.CreateDirectory(cfgBackupDir);
                File.Copy(settingsSrc, Path.Combine(cfgBackupDir, "settings.json"), overwrite: true);
            }
        }
    }

    private static void ApplyStagedFiles(string stageDir, string installDir)
    {
        var fullStage = Path.GetFullPath(stageDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var fullInstall = Path.GetFullPath(installDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        foreach (var srcFile in Directory.EnumerateFiles(stageDir, "*", SearchOption.AllDirectories))
        {
            var fullSrc = Path.GetFullPath(srcFile);
            if (!fullSrc.StartsWith(fullStage, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Blocked unsafe source path outside staging directory.");
            }
            var rel = Path.GetRelativePath(stageDir, fullSrc);
            if (rel.Contains("..", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Blocked path traversal entry: {rel}");
            }

            var destFile = Path.GetFullPath(Path.Combine(installDir, rel));
            if (!destFile.StartsWith(fullInstall, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Blocked unsafe destination path outside installation directory.");
            }

            var destParent = Path.GetDirectoryName(destFile);
            if (!string.IsNullOrEmpty(destParent))
            {
                Directory.CreateDirectory(destParent);
            }

            // Atomic replace via temporary sibling file with retry for transient AV file locks
            CopyFileWithRetry(fullSrc, destFile);
        }
    }

    private static void RestoreBackup(UpdateInstallPlan plan)
    {
        var appBackupDir = Path.Combine(plan.BackupDir, "app");
        if (Directory.Exists(appBackupDir))
        {
            CopyDirectoryConfined(appBackupDir, plan.InstallDir);
        }

        // Only restore settings.json if UserDataDir's settings.json is missing or corrupted
        var backupSettings = Path.Combine(plan.BackupDir, "config_backup", "settings.json");
        if (File.Exists(backupSettings) && !string.IsNullOrWhiteSpace(plan.UserDataDir))
        {
            var liveSettings = Path.Combine(plan.UserDataDir, "settings.json");
            bool needsConfigRestore = !File.Exists(liveSettings);
            if (!needsConfigRestore)
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(liveSettings, Encoding.UTF8));
                }
                catch
                {
                    needsConfigRestore = true;
                }
            }
            if (needsConfigRestore)
            {
                Directory.CreateDirectory(plan.UserDataDir);
                File.Copy(backupSettings, liveSettings, overwrite: true);
            }
        }
    }

    private static void CopyDirectoryConfined(string sourceDir, string destDir)
    {
        var fullDestRoot = Path.GetFullPath(destDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(destDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(sourceDir, file);
            var target = Path.GetFullPath(Path.Combine(destDir, rel));
            if (!target.StartsWith(fullDestRoot, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Blocked directory copy outside target root.");
            }
            var parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            CopyFileWithRetry(file, target);
        }
    }

    private static void CopyFileWithRetry(string source, string destination)
    {
        const int maxAttempts = 6;
        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                var tmp = destination + ".nova-swap";
                File.Copy(source, tmp, overwrite: true);
                File.Move(tmp, destination, overwrite: true);
                return;
            }
            catch (IOException) when (attempt < maxAttempts)
            {
                Thread.Sleep(350 * attempt);
            }
            catch (UnauthorizedAccessException) when (attempt < maxAttempts)
            {
                Thread.Sleep(350 * attempt);
            }
        }
        File.Copy(source, destination, overwrite: true);
    }

    private static bool WaitForStartupVerification(Process proc, string sentinelPath, string expectedVersion, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (proc.HasExited && proc.ExitCode != 0)
            {
                return false;
            }

            if (File.Exists(sentinelPath))
            {
                try
                {
                    var text = File.ReadAllText(sentinelPath, Encoding.UTF8).Trim();
                    if (text.Contains(expectedVersion, StringComparison.OrdinalIgnoreCase))
                    {
                        return !proc.HasExited || proc.ExitCode == 0;
                    }
                }
                catch
                {
                    // Sentinel still being flushed
                }
            }
            Thread.Sleep(300);
        }
        return false;
    }

    private static string ComputeFileSha256Hex(string filePath)
    {
        using var sha = SHA256.Create();
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 65536);
        var hash = sha.ComputeHash(fs);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static bool FixedTimeHexEquals(string a, string b)
    {
        var bytesA = Encoding.ASCII.GetBytes((a ?? string.Empty).Trim().ToLowerInvariant());
        var bytesB = Encoding.ASCII.GetBytes((b ?? string.Empty).Trim().ToLowerInvariant());
        return bytesA.Length == bytesB.Length && CryptographicOperations.FixedTimeEquals(bytesA, bytesB);
    }

    private static void WriteStatus(string path, UpdaterStatusRecord status)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(status, JsonOpts), Encoding.UTF8);
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            // Status file write is best-effort
        }
    }

    private static void TryStopProcess(Process? proc)
    {
        if (proc is null) return;
        try
        {
            if (!proc.HasExited)
            {
                proc.CloseMainWindow();
                if (!proc.WaitForExit(2000))
                {
                    proc.Kill(entireProcessTree: false);
                }
            }
        }
        catch { }
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch { }
    }
}
