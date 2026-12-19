using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Nova.Core.Security;

namespace Nova.Core.Migration;

/// <summary>
/// Canonical unified filesystem and OS lifecycle constants for NOVA v4.6+.
/// </summary>
public static class NovaUnifiedPaths
{
    public const string ProductName = "NOVA";
    public const string ExecutableName = "NOVA.exe";
    public const string StartupRegistryValueName = "NOVA_Desktop";
    public const string SingleInstanceMutexName = @"Local\NOVA_Unified_SingleInstance";
    public const int CurrentSchemaVersion = 460;

    public static string UnifiedDataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NOVA");

    public static string LegacyProDataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WindowsNotchPro");

    public static string LegacyNotchDataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WindowsNotch");

    public static string SettingsFilePath => Path.Combine(UnifiedDataDir, "settings.json");
    public static string StructuredMemoryPath => Path.Combine(UnifiedDataDir, "structured-memory.json");
    public static string ContactsFilePath => Path.Combine(UnifiedDataDir, "contacts.json");
    public static string BackupsDir => Path.Combine(UnifiedDataDir, "backups");
    public static string MigrationMarkerPath => Path.Combine(UnifiedDataDir, "migration-v460.json");
    public static string UpdatesDir => Path.Combine(UnifiedDataDir, "Updates");
}

public sealed record LegacyInstallDetection(
    bool HasLegacyProData,
    string LegacyProPath,
    bool HasLegacyNotchData,
    string LegacyNotchPath,
    bool HasUnifiedData,
    string UnifiedPath,
    bool AlreadyMigrated);

public sealed class MigrationResult
{
    public bool Executed { get; init; }
    public bool Succeeded { get; init; }
    public bool RolledBack { get; init; }
    public string? BackupDirectory { get; init; }
    public List<string> ImportedSources { get; init; } = [];
    public int MigratedSettingsCount { get; init; }
    public int MigratedMemoryCount { get; init; }
    public int SkippedDuplicateCount { get; init; }
    public bool CredentialsPreservedEncrypted { get; init; }
    public List<string> Warnings { get; init; } = [];
    public string Summary { get; init; } = string.Empty;
}

/// <summary>
/// Safe, idempotent migration service consolidating legacy WindowsNotch and WindowsNotchPro
/// user data into unified %LocalAppData%\NOVA with timestamped backups, validation, secret
/// redaction, and rollback support.
/// </summary>
public sealed class NovaLegacyMigrationService
{
    private static readonly JsonSerializerOptions WriteOpts = new() { WriteIndented = true };

    private static readonly HashSet<string> SensitiveKeyNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "EncryptedApiKeyBase64",
        "EncryptedProviderKeys",
        "ApiKey",
        "Token",
        "Secret",
        "Password",
    };

    public LegacyInstallDetection DetectLegacyData(
        string? unifiedDir = null,
        string? legacyProDir = null,
        string? legacyNotchDir = null)
    {
        var unified = unifiedDir ?? NovaUnifiedPaths.UnifiedDataDir;
        var pro = legacyProDir ?? NovaUnifiedPaths.LegacyProDataDir;
        var notch = legacyNotchDir ?? NovaUnifiedPaths.LegacyNotchDataDir;
        var marker = Path.Combine(unified, "migration-v460.json");

        return new LegacyInstallDetection(
            Directory.Exists(pro) && Directory.EnumerateFileSystemEntries(pro).Any(),
            pro,
            Directory.Exists(notch) && Directory.EnumerateFileSystemEntries(notch).Any(),
            notch,
            Directory.Exists(unified) && File.Exists(Path.Combine(unified, "settings.json")),
            unified,
            File.Exists(marker));
    }

    public MigrationResult RunIfNeeded(
        string? unifiedDir = null,
        string? legacyProDir = null,
        string? legacyNotchDir = null)
    {
        var detection = DetectLegacyData(unifiedDir, legacyProDir, legacyNotchDir);
        if (detection.AlreadyMigrated)
        {
            return new MigrationResult
            {
                Executed = false,
                Succeeded = true,
                Summary = "Unified NOVA v4.6.0 migration already completed.",
            };
        }

        if (!detection.HasLegacyProData && !detection.HasLegacyNotchData)
        {
            return new MigrationResult
            {
                Executed = false,
                Succeeded = true,
                Summary = "Fresh unified NOVA profile initialized (no legacy data detected).",
            };
        }

        Directory.CreateDirectory(detection.UnifiedPath);
        var sources = new List<string>();
        if (detection.HasLegacyProData) sources.Add(detection.LegacyProPath);
        if (detection.HasLegacyNotchData) sources.Add(detection.LegacyNotchPath);

        string backupDir = string.Empty;
        try
        {
            backupDir = CreateTimestampedBackup(detection.UnifiedPath, sources);
            var warnings = new List<string>();

            var unifiedSettingsPath = Path.Combine(detection.UnifiedPath, "settings.json");
            var existingUnifiedJson = File.Exists(unifiedSettingsPath)
                ? File.ReadAllText(unifiedSettingsPath, Encoding.UTF8)
                : null;
            var proSettingsJson = ReadOptionalFile(Path.Combine(detection.LegacyProPath, "settings.json"));
            var notchSettingsJson = ReadOptionalFile(Path.Combine(detection.LegacyNotchPath, "settings.json"));

            var (mergedSettingsJson, mergedCount, credsPreserved) = MergeSettingsJson(
                existingUnifiedJson, proSettingsJson, notchSettingsJson);

            WriteAtomic(unifiedSettingsPath, mergedSettingsJson);

            // Validate written settings JSON immediately
            using (JsonDocument.Parse(File.ReadAllText(unifiedSettingsPath, Encoding.UTF8))) { }

            // Migrate structured memories with duplicate detection
            var unifiedMemPath = Path.Combine(detection.UnifiedPath, "structured-memory.json");
            var (mergedMemJson, migratedMemories, skippedDuplicates) = MergeStructuredMemoriesJson(
                ReadOptionalFile(unifiedMemPath),
                ReadOptionalFile(Path.Combine(detection.LegacyProPath, "structured-memory.json")),
                ReadOptionalFile(Path.Combine(detection.LegacyNotchPath, "structured-memory.json")));

            if (migratedMemories > 0 || File.Exists(unifiedMemPath))
            {
                WriteAtomic(unifiedMemPath, mergedMemJson);
                using (JsonDocument.Parse(File.ReadAllText(unifiedMemPath, Encoding.UTF8))) { }
            }

            // Copy non-colliding companion files safely without modifying legacy originals
            CopyIfMissing(Path.Combine(detection.LegacyProPath, "scheduled-tasks.json"),
                Path.Combine(detection.UnifiedPath, "scheduled-tasks.json"), warnings);
            CopyIfMissing(Path.Combine(detection.LegacyNotchPath, "contacts.json"),
                Path.Combine(detection.UnifiedPath, "contacts.json"), warnings);
            CopyIfMissing(Path.Combine(detection.LegacyProPath, "verified-activity.jsonl"),
                Path.Combine(detection.UnifiedPath, "verified-activity.jsonl"), warnings);
            CopyIfMissing(Path.Combine(detection.LegacyProPath, "clipboard-history.json"),
                Path.Combine(detection.UnifiedPath, "clipboard-history.json"), warnings);
            CopyIfMissing(Path.Combine(detection.LegacyProPath, "file-shelf.json"),
                Path.Combine(detection.UnifiedPath, "file-shelf.json"), warnings);

            var importedSources = new List<string>();
            if (detection.HasLegacyProData) importedSources.Add("WindowsNotchPro");
            if (detection.HasLegacyNotchData) importedSources.Add("WindowsNotch");

            var marker = new
            {
                schemaVersion = NovaUnifiedPaths.CurrentSchemaVersion,
                migratedAtUtc = DateTimeOffset.UtcNow.ToString("O"),
                importedSources,
                backupDirectory = backupDir,
                migratedSettingsCount = mergedCount,
                migratedMemoryCount = migratedMemories,
                skippedDuplicateCount = skippedDuplicates,
                credentialsPreservedEncrypted = credsPreserved,
            };
            WriteAtomic(Path.Combine(detection.UnifiedPath, "migration-v460.json"),
                JsonSerializer.Serialize(marker, WriteOpts));

            return new MigrationResult
            {
                Executed = true,
                Succeeded = true,
                BackupDirectory = backupDir,
                ImportedSources = importedSources,
                MigratedSettingsCount = mergedCount,
                MigratedMemoryCount = migratedMemories,
                SkippedDuplicateCount = skippedDuplicates,
                CredentialsPreservedEncrypted = credsPreserved,
                Warnings = warnings,
                Summary = $"Migrated from {string.Join(" + ", importedSources)} ({mergedCount} settings, {migratedMemories} memories, {skippedDuplicates} duplicates skipped). Backup saved.",
            };
        }
        catch (Exception ex)
        {
            bool rolledBack = false;
            if (!string.IsNullOrWhiteSpace(backupDir) && Directory.Exists(backupDir))
            {
                rolledBack = RollbackMigration(backupDir, detection.UnifiedPath);
            }

            return new MigrationResult
            {
                Executed = true,
                Succeeded = false,
                RolledBack = rolledBack,
                BackupDirectory = backupDir,
                Warnings = [NovaSecretRedactor.Redact(ex.Message)],
                Summary = rolledBack
                    ? $"Migration failed and rolled back cleanly: {NovaSecretRedactor.Redact(ex.Message)}"
                    : $"Migration failed: {NovaSecretRedactor.Redact(ex.Message)}",
            };
        }
    }

    public static string CreateTimestampedBackup(string unifiedDir, IEnumerable<string> sourceDirs)
    {
        var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd_HHmmss_fff");
        var backupRoot = Path.Combine(unifiedDir, "backups", $"pre-v460-{stamp}");
        Directory.CreateDirectory(backupRoot);

        // Snapshot existing unified settings/memory first
        var unifiedSnap = Path.Combine(backupRoot, "unified_before");
        Directory.CreateDirectory(unifiedSnap);
        foreach (var file in Directory.EnumerateFiles(unifiedDir))
        {
            var name = Path.GetFileName(file);
            if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
            File.Copy(file, Path.Combine(unifiedSnap, name), overwrite: true);
        }

        // Snapshot each legacy source directory read-only
        int idx = 0;
        foreach (var src in sourceDirs)
        {
            if (!Directory.Exists(src)) continue;
            var label = Path.GetFileName(src.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrWhiteSpace(label)) label = $"legacy_{idx}";
            var dest = Path.Combine(backupRoot, label);
            CopyDirectorySafe(src, dest);
            idx++;
        }

        return backupRoot;
    }

    public static (string MergedJson, int FieldCount, bool CredentialsPreservedEncrypted) MergeSettingsJson(
        string? existingUnifiedJson,
        string? legacyProJson,
        string? legacyNotchJson)
    {
        var merged = new JsonObject();
        bool credsPreserved = false;

        // Precedence: WindowsNotch (additive defaults) -> WindowsNotchPro (canonical host) -> Existing Unified
        foreach (var raw in new[] { legacyNotchJson, legacyProJson, existingUnifiedJson })
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var obj = JsonNode.Parse(raw) as JsonObject;
            if (obj is null) continue;

            foreach (var kv in obj)
            {
                if (kv.Value is null) continue;

                if (string.Equals(kv.Key, "EncryptedProviderKeys", StringComparison.OrdinalIgnoreCase) &&
                    kv.Value is JsonObject incomingKeys)
                {
                    var targetKeys = merged["EncryptedProviderKeys"] as JsonObject ?? new JsonObject();
                    foreach (var pk in incomingKeys)
                    {
                        if (pk.Value is not null && !string.IsNullOrWhiteSpace(pk.Value.ToString()))
                        {
                            targetKeys[pk.Key] = pk.Value.DeepClone();
                            credsPreserved = true;
                        }
                    }
                    merged["EncryptedProviderKeys"] = targetKeys;
                    continue;
                }

                if (string.Equals(kv.Key, "EncryptedApiKeyBase64", StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.IsNullOrWhiteSpace(kv.Value.ToString()))
                    {
                        merged[kv.Key] = kv.Value.DeepClone();
                        credsPreserved = true;
                    }
                    continue;
                }

                // Never carry raw plaintext ApiKey fields into unified settings.json
                if (SensitiveKeyNames.Contains(kv.Key)) continue;

                merged[kv.Key] = kv.Value.DeepClone();
            }
        }

        merged["SchemaVersion"] = NovaUnifiedPaths.CurrentSchemaVersion;
        if (merged["AssistantName"] is null) merged["AssistantName"] = "NOVA";

        return (merged.ToJsonString(WriteOpts), merged.Count, credsPreserved);
    }

    public static (string MergedJson, int ImportedCount, int SkippedDuplicates) MergeStructuredMemoriesJson(
        params string?[] sourcesJson)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var output = new JsonArray();
        int imported = 0;
        int skipped = 0;

        foreach (var raw in sourcesJson)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            JsonArray? arr;
            try
            {
                arr = JsonNode.Parse(raw) as JsonArray;
            }
            catch
            {
                continue;
            }
            if (arr is null) continue;

            foreach (var item in arr)
            {
                if (item is not JsonObject obj) continue;
                var title = obj["Title"]?.ToString()?.Trim() ?? obj["title"]?.ToString()?.Trim() ?? string.Empty;
                var content = obj["Content"]?.ToString()?.Trim() ?? obj["content"]?.ToString()?.Trim() ?? string.Empty;
                if (string.IsNullOrEmpty(title) && string.IsNullOrEmpty(content)) continue;

                var dedupeKey = $"{title.ToLowerInvariant()}|{content.ToLowerInvariant()}";
                if (!seen.Add(dedupeKey))
                {
                    skipped++;
                    continue;
                }

                output.Add(obj.DeepClone());
                imported++;
                if (output.Count >= 200) break;
            }
            if (output.Count >= 200) break;
        }

        return (output.ToJsonString(WriteOpts), imported, skipped);
    }

    public static bool RollbackMigration(string backupDir, string targetUnifiedDir)
    {
        try
        {
            var unifiedBefore = Path.Combine(backupDir, "unified_before");
            if (!Directory.Exists(unifiedBefore)) return false;

            Directory.CreateDirectory(targetUnifiedDir);
            foreach (var file in Directory.EnumerateFiles(unifiedBefore))
            {
                File.Copy(file, Path.Combine(targetUnifiedDir, Path.GetFileName(file)), overwrite: true);
            }

            var marker = Path.Combine(targetUnifiedDir, "migration-v460.json");
            if (File.Exists(marker) && !File.Exists(Path.Combine(unifiedBefore, "migration-v460.json")))
            {
                File.Delete(marker);
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? ReadOptionalFile(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null;
        }
        catch
        {
            return null;
        }
    }

    private static void CopyIfMissing(string src, string dst, List<string> warnings)
    {
        try
        {
            if (File.Exists(src) && !File.Exists(dst))
            {
                File.Copy(src, dst, overwrite: false);
            }
        }
        catch (Exception ex)
        {
            warnings.Add(NovaSecretRedactor.Redact($"Skipped copy {Path.GetFileName(src)}: {ex.Message}"));
        }
    }

    private static void CopyDirectorySafe(string srcDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (var file in Directory.EnumerateFiles(srcDir))
        {
            File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), overwrite: true);
        }
        foreach (var sub in Directory.EnumerateDirectories(srcDir))
        {
            var name = Path.GetFileName(sub);
            if (name.Equals("backups", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Updates", StringComparison.OrdinalIgnoreCase)) continue;
            CopyDirectorySafe(sub, Path.Combine(destDir, name));
        }
    }

    private static void WriteAtomic(string path, string content)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, content, Encoding.UTF8);
        File.Move(tmp, path, overwrite: true);
    }
}
