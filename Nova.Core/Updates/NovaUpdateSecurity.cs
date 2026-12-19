using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Nova.Core.Security;

namespace Nova.Core.Updates;

public readonly record struct NovaSemVer(int Major, int Minor, int Patch, string? Prerelease) : IComparable<NovaSemVer>
{
    private static readonly Regex SemVerRegex = new(
        @"^v?(\d+)\.(\d+)\.(\d+)(?:-([0-9A-Za-z.\-]+))?(?:\+.*)?$",
        RegexOptions.Compiled);

    public bool IsPrerelease => !string.IsNullOrWhiteSpace(Prerelease);

    public static bool TryParse(string? raw, out NovaSemVer version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var m = SemVerRegex.Match(raw.Trim());
        if (!m.Success) return false;
        if (!int.TryParse(m.Groups[1].Value, out int maj) ||
            !int.TryParse(m.Groups[2].Value, out int min) ||
            !int.TryParse(m.Groups[3].Value, out int pat))
        {
            return false;
        }
        var pre = m.Groups[4].Success ? m.Groups[4].Value : null;
        version = new NovaSemVer(maj, min, pat, pre);
        return true;
    }

    public int CompareTo(NovaSemVer other)
    {
        int c = Major.CompareTo(other.Major);
        if (c != 0) return c;
        c = Minor.CompareTo(other.Minor);
        if (c != 0) return c;
        c = Patch.CompareTo(other.Patch);
        if (c != 0) return c;

        if (!IsPrerelease && !other.IsPrerelease) return 0;
        if (!IsPrerelease) return 1;
        if (!other.IsPrerelease) return -1;

        var left = Prerelease!.Split('.');
        var right = other.Prerelease!.Split('.');
        int max = Math.Max(left.Length, right.Length);
        for (int i = 0; i < max; i++)
        {
            if (i >= left.Length) return -1;
            if (i >= right.Length) return 1;
            bool lNum = int.TryParse(left[i], out int li);
            bool rNum = int.TryParse(right[i], out int ri);
            int segCmp = lNum && rNum ? li.CompareTo(ri)
                : lNum ? -1
                : rNum ? 1
                : string.Compare(left[i], right[i], StringComparison.Ordinal);
            if (segCmp != 0) return segCmp;
        }
        return 0;
    }

    public override string ToString() =>
        IsPrerelease ? $"{Major}.{Minor}.{Patch}-{Prerelease}" : $"{Major}.{Minor}.{Patch}";
}

/// <summary>
/// Canonical SemVer, trusted HTTPS GitHub URL validation, Zip-Slip entry check, SHA-256 verification,
/// disk space guard, and release notes XSS sanitization shared across NOVA editions.
/// </summary>
public static class NovaUpdateSecurity
{
    public const string RepoOwner = "fatim250";
    public const string RepoName = "NOVA-AI";
    public const string UnifiedProductId = "NOVA";
    public const string UnifiedExecutableName = "NOVA.exe";

    public static (bool Allowed, string Error) ValidateProductLineage(
        string? targetProduct,
        string? packageProduct,
        string? packageExecutable)
    {
        var target = (targetProduct ?? string.Empty).Trim();
        var pkg = (packageProduct ?? string.Empty).Trim();
        var exe = (packageExecutable ?? string.Empty).Trim();

        if (string.Equals(target, UnifiedProductId, StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(pkg, "WindowsNotch", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(pkg, "WindowsNotchPro", StringComparison.OrdinalIgnoreCase))
            {
                return (false, $"Blocked legacy package '{pkg}' from overwriting unified '{UnifiedProductId}'.");
            }
            if (!string.Equals(pkg, UnifiedProductId, StringComparison.OrdinalIgnoreCase))
            {
                return (false, $"Package product mismatch: expected '{UnifiedProductId}', got '{pkg}'.");
            }
            if (!string.Equals(exe, UnifiedExecutableName, StringComparison.OrdinalIgnoreCase))
            {
                return (false, $"Executable mismatch: unified {UnifiedProductId} requires {UnifiedExecutableName}, got '{exe}'.");
            }
            return (true, string.Empty);
        }

        if (string.Equals(target, "WindowsNotch", StringComparison.OrdinalIgnoreCase))
        {
            bool ok = string.Equals(pkg, "WindowsNotch", StringComparison.OrdinalIgnoreCase) &&
                      string.Equals(exe, "WindowsNotch.exe", StringComparison.OrdinalIgnoreCase);
            return ok ? (true, string.Empty) : (false, $"Legacy WindowsNotch package mismatch ({pkg} / {exe}).");
        }

        if (string.Equals(target, "WindowsNotchPro", StringComparison.OrdinalIgnoreCase))
        {
            bool ok = string.Equals(pkg, "WindowsNotchPro", StringComparison.OrdinalIgnoreCase) &&
                      string.Equals(exe, "NOVA.exe", StringComparison.OrdinalIgnoreCase);
            return ok ? (true, string.Empty) : (false, $"Legacy WindowsNotchPro package mismatch ({pkg} / {exe}).");
        }

        return (false, $"Unsupported product identity: '{target}'.");
    }

    private static readonly HashSet<string> TrustedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
        "api.github.com",
    };

    private static readonly Regex Sha256HexRegex = new("^[a-f0-9]{64}$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex HtmlTagRegex = new(@"<[^>]+>", RegexOptions.Compiled);

    public static int CompareVersions(string a, string b)
    {
        if (NovaSemVer.TryParse(a, out var va) && NovaSemVer.TryParse(b, out var vb))
        {
            return va.CompareTo(vb);
        }
        return string.Compare(a?.TrimStart('v'), b?.TrimStart('v'), StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsTrustedReleaseUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
        if (!TrustedHosts.Contains(uri.Host)) return false;

        if (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase))
        {
            var path = uri.AbsolutePath.Trim('/');
            return path.StartsWith($"{RepoOwner}/{RepoName}", StringComparison.OrdinalIgnoreCase) ||
                   path.StartsWith($"repos/{RepoOwner}/{RepoName}", StringComparison.OrdinalIgnoreCase);
        }
        return true;
    }

    public static bool IsSafeArchiveEntryPath(string? entryFullName)
    {
        if (string.IsNullOrWhiteSpace(entryFullName)) return false;
        if (entryFullName.StartsWith('/') || entryFullName.StartsWith('\\')) return false;
        if (entryFullName.Contains(':')) return false; // Blocks Windows drive letters & NTFS alternate data streams

        var parts = entryFullName.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts)
        {
            if (part is "." or "..") return false;
        }
        return true;
    }

    public static bool VerifySha256HexMatch(string? expectedHex, string? actualHex)
    {
        if (string.IsNullOrWhiteSpace(expectedHex) || string.IsNullOrWhiteSpace(actualHex)) return false;
        var a = expectedHex.Trim().ToLowerInvariant();
        var b = actualHex.Trim().ToLowerInvariant();
        return Sha256HexRegex.IsMatch(a) && Sha256HexRegex.IsMatch(b) && NovaPayloadIntegrity.FixedTimeEquals(a, b);
    }

    public static bool HasSufficientDiskSpace(long availableBytes, long packageSizeBytes)
    {
        long required = Math.Max(0, packageSizeBytes) * 3L + (50L * 1024L * 1024L);
        return availableBytes >= required;
    }

    public static string SanitizeReleaseNotes(string? rawNotes, int maxLength = 4000)
    {
        if (string.IsNullOrWhiteSpace(rawNotes)) return string.Empty;
        var stripped = HtmlTagRegex.Replace(rawNotes, string.Empty);
        var clean = NovaSecretRedactor.Redact(stripped).Trim();
        return clean.Length > maxLength ? clean[..maxLength] + "…" : clean;
    }
}
