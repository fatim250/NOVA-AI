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
    public const int CurrentSchemaVersion = 470;
    public const int LegacySchemaVersionV460 = 460;
    public const string MigrationMarkerFileName = "migration-v470.json";
    public const string LegacyMigrationMarkerFileName = "migration-v460.json";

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
    public static string MigrationMarkerPath => Path.Combine(UnifiedDataDir, MigrationMarkerFileName);
    public static string UpdatesDir => Path.Combine(UnifiedDataDir, "Updates");
}

public sealed record LegacyInstallDetection(
    bool HasLegacyProData,
    string LegacyProPath,
    bool HasLegacyNotchData,
    string LegacyNotchPath,
    bool HasUnifiedData,
    string UnifiedPath,
    bool AlreadyMigrated,
    bool HasV460Marker = false);

public sealed record MergedSettingsReport(
    string MergedJson,
    int FieldCount,
    bool CredentialsPreservedEncrypted,
    List<string> PreservedCredentialKeys,
    List<string> StrippedPlaintextKeys);

public sealed class MigrationResult
{
    public bool Executed { get; init; }
    public bool Succeeded { get; init; }
    public bool RolledBack { get; init; }
    public int SchemaVersion { get; init; } = NovaUnifiedPaths.CurrentSchemaVersion;
    public string? BackupDirectory { get; init; }
    public List<string> ImportedSources { get; init; } = [];
    public int MigratedSettingsCount { get; init; }
    public int MigratedMemoryCount { get; init; }
    public int SkippedDuplicateCount { get; init; }
    public bool CredentialsPreservedEncrypted { get; init; }
    public List<string> PreservedCredentialKeys { get; init; } = [];
    public List<string> StrippedPlaintextKeys { get; init; } = [];
    public List<string> MigratedFiles { get; init; } = [];
    public List<string> SkippedFiles { get; init; } = [];
    public List<string> Warnings { get; init; } = [];
    public string Summary { get; init; } = string.Empty;
}

/// <summary>
/// Safe, idempotent, versioned migration service consolidating legacy WindowsNotch and WindowsNotchPro
/// user data into unified %LocalAppData%\NOVA with timestamped backups, validation, secret
/// redaction, complete file/credential accounting, and rollback support.
/// </summary>
public sealed class NovaLegacyMigrationService
{
    private static readonly JsonSerializerOptions WriteOpts = new() { WriteIndented = true };

    private static readonly HashSet<string> PlaintextSecretKeyNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "ApiKey",
        "GeminiApiKey",
        "OpenAiApiKey",
        "AnthropicApiKey",
        "DeepSeekApiKey",
        "OpenRouterApiKey",
        "InstagramToken",
        "PhoneLinkKey",
        "Token",
        "Secret",
        "Password",
    };

    private static readonly HashSet<string> EncryptedScalarKeyNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "EncryptedApiKeyBase64",
        "EncryptedInstagramToken",
        "EncryptedPhoneLinkKey",
    };

    private static readonly HashSet<string> HandledLegacyFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "settings.json",
        "structured-memory.json",
        "vault.bin",
        "autonomy-tasks.json",
        "audit.jsonl",
        "profile.json",
        "shelf.json",
        "todos.json",
        "scheduled-tasks.json",
        "contacts.json",
        "verified-activity.jsonl",
        "clipboard-history.json",
        "file-shelf.json",
    };

    public LegacyInstallDetection DetectLegacyData(
        string? unifiedDir = null,
        string? legacyProDir = null,
        string? legacyNotchDir = null)
    {
        var unified = unifiedDir ?? NovaUnifiedPaths.UnifiedDataDir;
        var pro = legacyProDir ?? NovaUnifiedPaths.LegacyProDataDir;
        var notch = legacyNotchDir ?? NovaUnifiedPaths.LegacyNotchDataDir;
        var markerV470 = Path.Combine(unified, NovaUnifiedPaths.MigrationMarkerFileName);
        var markerV460 = Path.Combine(unified, NovaUnifiedPaths.LegacyMigrationMarkerFileName);

        return new LegacyInstallDetection(
            Directory.Exists(pro) && Directory.EnumerateFileSystemEntries(pro).Any(),
            pro,
            Directory.Exists(notch) && Directory.EnumerateFileSystemEntries(notch).Any(),
            notch,
            Directory.Exists(unified) && File.Exists(Path.Combine(unified, "settings.json")),
            unified,
            File.Exists(markerV470),
            File.Exists(markerV460));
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
                SchemaVersion = NovaUnifiedPaths.CurrentSchemaVersion,
                Summary = "Unified NOVA v4.7.0 migration already completed.",
            };
        }

        if (!detection.HasLegacyProData && !detection.HasLegacyNotchData)
        {
            return new MigrationResult
            {
                Executed = false,
                Succeeded = true,
                SchemaVersion = NovaUnifiedPaths.CurrentSchemaVersion,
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
            var migratedFiles = new List<string>();
            var skippedFiles = new List<string>();

            var unifiedSettingsPath = Path.Combine(detection.UnifiedPath, "settings.json");
            var existingUnifiedJson = ReadOptionalFile(unifiedSettingsPath, warnings);
            var proSettingsJson = ReadOptionalFile(Path.Combine(detection.LegacyProPath, "settings.json"), warnings);
            var notchSettingsJson = ReadOptionalFile(Path.Combine(detection.LegacyNotchPath, "settings.json"), warnings);

            var settingsReport = MergeSettingsJsonDetailed(
                existingUnifiedJson, proSettingsJson, notchSettingsJson);

            if (settingsReport.StrippedPlaintextKeys.Count > 0)
            {
                warnings.Add($"Stripped unencrypted secret field name(s): {string.Join(", ", settingsReport.StrippedPlaintextKeys)}. Values were not migrated or logged.");
            }

            WriteAtomic(unifiedSettingsPath, settingsReport.MergedJson);

            // Validate written settings JSON immediately
            using (JsonDocument.Parse(File.ReadAllText(unifiedSettingsPath, Encoding.UTF8))) { }
            migratedFiles.Add("settings.json");

            // Migrate structured memories with duplicate detection
            var unifiedMemPath = Path.Combine(detection.UnifiedPath, "structured-memory.json");
            var (mergedMemJson, migratedMemories, skippedDuplicates) = MergeStructuredMemoriesJson(
                ReadOptionalFile(unifiedMemPath, warnings),
                ReadOptionalFile(Path.Combine(detection.LegacyProPath, "structured-memory.json"), warnings),
                ReadOptionalFile(Path.Combine(detection.LegacyNotchPath, "structured-memory.json"), warnings));

            if (migratedMemories > 0 || File.Exists(unifiedMemPath))
            {
                WriteAtomic(unifiedMemPath, mergedMemJson);
                using (JsonDocument.Parse(File.ReadAllText(unifiedMemPath, Encoding.UTF8))) { }
                migratedFiles.Add("structured-memory.json");
            }

            // Merge autonomy-tasks.json safely across both legacy installs and existing unified records
            var unifiedAutonomyPath = Path.Combine(detection.UnifiedPath, "autonomy-tasks.json");
            var proAutonomyJson = ReadOptionalFile(Path.Combine(detection.LegacyProPath, "autonomy-tasks.json"), warnings);
            var notchAutonomyJson = ReadOptionalFile(Path.Combine(detection.LegacyNotchPath, "autonomy-tasks.json"), warnings);
            if (!string.IsNullOrWhiteSpace(proAutonomyJson) || !string.IsNullOrWhiteSpace(notchAutonomyJson))
            {
                var (mergedTasksJson, importedTasks, _) = MergeJsonArrayById(
                    ReadOptionalFile(unifiedAutonomyPath, warnings),
                    proAutonomyJson,
                    notchAutonomyJson);
                WriteAtomic(unifiedAutonomyPath, mergedTasksJson);
                using (JsonDocument.Parse(File.ReadAllText(unifiedAutonomyPath, Encoding.UTF8))) { }
                if (importedTasks > 0) migratedFiles.Add("autonomy-tasks.json");
            }

            // Preserve vault.bin from WindowsNotchPro without overwriting an existing unified vault
            CopyCompanionFile(Path.Combine(detection.LegacyProPath, "vault.bin"),
                Path.Combine(detection.UnifiedPath, "vault.bin"), migratedFiles, skippedFiles, warnings);

            // Preserve audit.jsonl without corrupting an existing unified hash chain
            var proAuditSrc = Path.Combine(detection.LegacyProPath, "audit.jsonl");
            var unifiedAuditDst = Path.Combine(detection.UnifiedPath, "audit.jsonl");
            if (File.Exists(proAuditSrc))
            {
                if (!File.Exists(unifiedAuditDst))
                {
                    CopyCompanionFile(proAuditSrc, unifiedAuditDst, migratedFiles, skippedFiles, warnings);
                }
                else
                {
                    var archiveDst = Path.Combine(detection.UnifiedPath, "audit-legacy-windowsnotchpro.jsonl");
                    CopyCompanionFile(proAuditSrc, archiveDst, migratedFiles, skippedFiles, warnings);
                }
            }

            // Preserve WindowsNotch user data files (with Pro fallback if Notch copy missing)
            foreach (var fileName in new[] { "profile.json", "shelf.json", "todos.json", "contacts.json" })
            {
                var notchSrc = Path.Combine(detection.LegacyNotchPath, fileName);
                var proSrc = Path.Combine(detection.LegacyProPath, fileName);
                var dst = Path.Combine(detection.UnifiedPath, fileName);
                if (File.Exists(notchSrc))
                {
                    CopyCompanionFile(notchSrc, dst, migratedFiles, skippedFiles, warnings);
                }
                else if (File.Exists(proSrc))
                {
                    CopyCompanionFile(proSrc, dst, migratedFiles, skippedFiles, warnings);
                }
            }

            // Preserve remaining WindowsNotchPro companion files
            foreach (var fileName in new[] { "scheduled-tasks.json", "verified-activity.jsonl", "clipboard-history.json", "file-shelf.json" })
            {
                CopyCompanionFile(Path.Combine(detection.LegacyProPath, fileName),
                    Path.Combine(detection.UnifiedPath, fileName), migratedFiles, skippedFiles, warnings);
            }

            // Report any unrecognized top-level files so nothing is silently discarded
            RecordUnmappedLegacyFiles(detection.LegacyProPath, "WindowsNotchPro", skippedFiles, warnings);
            RecordUnmappedLegacyFiles(detection.LegacyNotchPath, "WindowsNotch", skippedFiles, warnings);

            var importedSources = new List<string>();
            if (detection.HasLegacyProData) importedSources.Add("WindowsNotchPro");
            if (detection.HasLegacyNotchData) importedSources.Add("WindowsNotch");

            var marker = new
            {
                schemaVersion = NovaUnifiedPaths.CurrentSchemaVersion,
                migratedFromV460 = detection.HasV460Marker,
                migratedAtUtc = DateTimeOffset.UtcNow.ToString("O"),
                importedSources,
                backupDirectory = backupDir,
                migratedSettingsCount = settingsReport.FieldCount,
                migratedMemoryCount = migratedMemories,
                skippedDuplicateCount = skippedDuplicates,
                credentialsPreservedEncrypted = settingsReport.CredentialsPreservedEncrypted,
                preservedCredentialKeys = settingsReport.PreservedCredentialKeys,
                strippedPlaintextKeys = settingsReport.StrippedPlaintextKeys,
                migratedFiles = migratedFiles.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                skippedFiles,
            };
            WriteAtomic(Path.Combine(detection.UnifiedPath, NovaUnifiedPaths.MigrationMarkerFileName),
                JsonSerializer.Serialize(marker, WriteOpts));

            var uniqueMigrated = migratedFiles.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return new MigrationResult
            {
                Executed = true,
                Succeeded = true,
                SchemaVersion = NovaUnifiedPaths.CurrentSchemaVersion,
                BackupDirectory = backupDir,
                ImportedSources = importedSources,
                MigratedSettingsCount = settingsReport.FieldCount,
                MigratedMemoryCount = migratedMemories,
                SkippedDuplicateCount = skippedDuplicates,
                CredentialsPreservedEncrypted = settingsReport.CredentialsPreservedEncrypted,
                PreservedCredentialKeys = settingsReport.PreservedCredentialKeys,
                StrippedPlaintextKeys = settingsReport.StrippedPlaintextKeys,
                MigratedFiles = uniqueMigrated,
                SkippedFiles = skippedFiles,
                Warnings = warnings,
                Summary = $"Migrated v4.7.0 from {string.Join(" + ", importedSources)} ({settingsReport.FieldCount} settings, {migratedMemories} memories, {uniqueMigrated.Count} files, {skippedDuplicates} duplicates skipped). Backup saved.",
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
                SchemaVersion = NovaUnifiedPaths.CurrentSchemaVersion,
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
        var backupRoot = Path.Combine(unifiedDir, "backups", $"pre-v470-{stamp}");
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
        var report = MergeSettingsJsonDetailed(existingUnifiedJson, legacyProJson, legacyNotchJson);
        return (report.MergedJson, report.FieldCount, report.CredentialsPreservedEncrypted);
    }

    public static MergedSettingsReport MergeSettingsJsonDetailed(
        string? existingUnifiedJson,
        string? legacyProJson,
        string? legacyNotchJson)
    {
        var merged = new JsonObject();
        bool credsPreserved = false;
        var preservedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var strippedPlaintext = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? legacyGeminiKey = null;

        // Precedence: WindowsNotch (additive defaults) -> WindowsNotchPro (canonical host) -> Existing Unified
        foreach (var raw in new[] { legacyNotchJson, legacyProJson, existingUnifiedJson })
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            JsonObject? obj;
            try
            {
                obj = JsonNode.Parse(raw) as JsonObject;
            }
            catch
            {
                continue;
            }
            if (obj is null) continue;

            foreach (var kv in obj)
            {
                if (kv.Value is null) continue;

                // Strip unencrypted secret values — record field name ONLY, never value!
                if (PlaintextSecretKeyNames.Contains(kv.Key))
                {
                    strippedPlaintext.Add(kv.Key);
                    continue;
                }

                // Merge encrypted provider map per provider key
                if (string.Equals(kv.Key, "EncryptedProviderKeys", StringComparison.OrdinalIgnoreCase) &&
                    kv.Value is JsonObject incomingKeys)
                {
                    var targetKeys = merged["EncryptedProviderKeys"] as JsonObject ?? new JsonObject();
                    foreach (var pk in incomingKeys)
                    {
                        var val = pk.Value?.ToString();
                        if (!string.IsNullOrWhiteSpace(val))
                        {
                            targetKeys[pk.Key] = pk.Value!.DeepClone();
                            credsPreserved = true;
                            preservedKeys.Add($"EncryptedProviderKeys.{pk.Key}");
                        }
                    }
                    merged["EncryptedProviderKeys"] = targetKeys;
                    continue;
                }

                // Map legacy WindowsNotch EncryptedGeminiApiKey safely without overwriting newer unified/Pro Gemini key
                if (string.Equals(kv.Key, "EncryptedGeminiApiKey", StringComparison.OrdinalIgnoreCase))
                {
                    var encGem = kv.Value.ToString();
                    if (!string.IsNullOrWhiteSpace(encGem))
                    {
                        legacyGeminiKey = encGem;
                        credsPreserved = true;
                        preservedKeys.Add("EncryptedGeminiApiKey");
                    }
                    continue;
                }

                // Preserve non-empty encrypted scalar credentials (never blank them with empty legacy strings)
                if (EncryptedScalarKeyNames.Contains(kv.Key))
                {
                    if (!string.IsNullOrWhiteSpace(kv.Value.ToString()))
                    {
                        merged[kv.Key] = kv.Value.DeepClone();
                        credsPreserved = true;
                        preservedKeys.Add(kv.Key);
                    }
                    continue;
                }

                // Map legacy GeminiVoiceName -> GeminiVoice when GeminiVoice is unset
                if (string.Equals(kv.Key, "GeminiVoiceName", StringComparison.OrdinalIgnoreCase))
                {
                    if (merged["GeminiVoice"] is null && !string.IsNullOrWhiteSpace(kv.Value.ToString()))
                    {
                        merged["GeminiVoice"] = kv.Value.DeepClone();
                    }
                    continue;
                }

                // Merge ChromeProfileAliases dictionaries instead of dropping earlier entries
                if (string.Equals(kv.Key, "ChromeProfileAliases", StringComparison.OrdinalIgnoreCase) &&
                    kv.Value is JsonObject incomingAliases)
                {
                    var targetAliases = merged["ChromeProfileAliases"] as JsonObject ?? new JsonObject();
                    foreach (var ak in incomingAliases)
                    {
                        if (ak.Value is not null && !string.IsNullOrWhiteSpace(ak.Value.ToString()))
                        {
                            targetAliases[ak.Key] = ak.Value.DeepClone();
                        }
                    }
                    merged["ChromeProfileAliases"] = targetAliases;
                    continue;
                }

                merged[kv.Key] = kv.Value.DeepClone();
            }
        }

        // Backfill legacy WindowsNotch EncryptedGeminiApiKey if no newer Gemini key exists
        if (!string.IsNullOrWhiteSpace(legacyGeminiKey))
        {
            var providerKeys = merged["EncryptedProviderKeys"] as JsonObject ?? new JsonObject();
            bool hasProviderGemini = providerKeys.Any(kv =>
                string.Equals(kv.Key, "Gemini", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(kv.Value?.ToString()));
            if (!hasProviderGemini)
            {
                providerKeys["Gemini"] = legacyGeminiKey;
                merged["EncryptedProviderKeys"] = providerKeys;
                preservedKeys.Add("EncryptedProviderKeys.Gemini");
            }

            var currentPrimary = merged["EncryptedApiKeyBase64"]?.ToString();
            var activeProvider = merged["AiProvider"]?.ToString();
            if (string.IsNullOrWhiteSpace(currentPrimary) &&
                (string.IsNullOrWhiteSpace(activeProvider) || string.Equals(activeProvider, "Gemini", StringComparison.OrdinalIgnoreCase)))
            {
                merged["EncryptedApiKeyBase64"] = legacyGeminiKey;
                preservedKeys.Add("EncryptedApiKeyBase64");
            }
        }

        merged["SchemaVersion"] = NovaUnifiedPaths.CurrentSchemaVersion;
        if (merged["AssistantName"] is null) merged["AssistantName"] = "NOVA";

        return new MergedSettingsReport(
            merged.ToJsonString(WriteOpts),
            merged.Count,
            credsPreserved,
            preservedKeys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList(),
            strippedPlaintext.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList());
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

    public static (string MergedJson, int ImportedCount, int SkippedDuplicates) MergeJsonArrayById(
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
                if (item is null) continue;
                string key = item is JsonObject obj
                    ? obj["TaskId"]?.ToString()
                        ?? obj["taskId"]?.ToString()
                        ?? obj["Id"]?.ToString()
                        ?? obj["id"]?.ToString()
                        ?? obj.ToJsonString()
                    : item.ToJsonString();

                if (!seen.Add(key.Trim()))
                {
                    skipped++;
                    continue;
                }

                output.Add(item.DeepClone());
                imported++;
            }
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

            foreach (var markerName in new[] { NovaUnifiedPaths.MigrationMarkerFileName, NovaUnifiedPaths.LegacyMigrationMarkerFileName })
            {
                var marker = Path.Combine(targetUnifiedDir, markerName);
                if (File.Exists(marker) && !File.Exists(Path.Combine(unifiedBefore, markerName)))
                {
                    File.Delete(marker);
                }
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? ReadOptionalFile(string path, List<string> warnings)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null;
        }
        catch (Exception ex)
        {
            warnings.Add(NovaSecretRedactor.Redact($"Could not read '{Path.GetFileName(path)}': {ex.Message}"));
            return null;
        }
    }

    private static void CopyCompanionFile(
        string src,
        string dst,
        List<string> migratedFiles,
        List<string> skippedFiles,
        List<string> warnings)
    {
        if (!File.Exists(src)) return;
        var fileName = Path.GetFileName(dst);
        try
        {
            if (File.Exists(dst))
            {
                skippedFiles.Add($"{fileName} (already exists in unified store)");
                return;
            }
            File.Copy(src, dst, overwrite: false);
            migratedFiles.Add(fileName);
        }
        catch (Exception ex)
        {
            skippedFiles.Add(fileName);
            warnings.Add(NovaSecretRedactor.Redact($"Skipped copy {fileName}: {ex.Message}"));
        }
    }

    private static void RecordUnmappedLegacyFiles(string sourceDir, string sourceLabel, List<string> skippedFiles, List<string> warnings)
    {
        if (!Directory.Exists(sourceDir)) return;
        try
        {
            foreach (var file in Directory.EnumerateFiles(sourceDir))
            {
                var name = Path.GetFileName(file);
                if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)) continue;
                if (HandledLegacyFileNames.Contains(name)) continue;
                var note = $"{sourceLabel}/{name} (unmapped legacy file left intact in source)";
                skippedFiles.Add(note);
                warnings.Add(note);
            }
        }
        catch
        {
            // Ignore unreadable directory listings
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
