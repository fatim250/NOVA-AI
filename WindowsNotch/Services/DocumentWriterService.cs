using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security;
using System.Text;

namespace WindowsNotch.Services;

/// <summary>
/// Safe local document & code writer ("It writes for you"):
/// - Supports Desktop, Documents, Downloads, subfolders ("Documents\Letters"), or explicit paths ("D:\School").
/// - Generates real Microsoft Word (.docx) files natively using ZipArchive + OOXML (no Office or NuGet required).
/// - Never overwrites existing files unless explicitly requested (creates "(2)", "(3)" copies instead).
/// - Never writes inside Windows / Program Files / ProgramData / System directories.
/// - Never creates executables or shell scripts (.exe, .bat, .cmd, .ps1, .vbs, .msi, .dll, etc.).
/// </summary>
public static class DocumentWriterService
{
    private static readonly HashSet<string> BlockedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".bat", ".cmd", ".ps1", ".psm1", ".psd1", ".vbs", ".vbe",
        ".msi", ".msp", ".scr", ".com", ".pif", ".reg", ".hta", ".lnk", ".wsf",
        ".wsh", ".msc", ".cpl", ".jar", ".sys", ".drv", ".ocx", ".sh"
    };

    public static (bool Saved, string SavedPath, string Message) WriteDocument(
        string fileName,
        string content,
        string? location = "Documents",
        bool allowOverwrite = false)
    {
        var cleanName = SanitizeFileName(fileName);
        if (string.IsNullOrWhiteSpace(cleanName))
        {
            return (false, string.Empty, "Please provide a valid file name.");
        }

        if (!Path.HasExtension(cleanName))
        {
            cleanName += ".docx";
        }

        var ext = Path.GetExtension(cleanName);
        if (BlockedExtensions.Contains(ext))
        {
            return (false, string.Empty, $"Blocked for safety: Windows Notch never creates executables or scripts ({ext}).");
        }

        var targetDir = ResolveTargetDirectory(location);
        if (string.IsNullOrWhiteSpace(targetDir) || IsProtectedSystemPath(targetDir))
        {
            return (false, string.Empty, "Blocked for safety: cannot write into Windows or Program Files system folders.");
        }

        try
        {
            Directory.CreateDirectory(targetDir);
            var fullPath = Path.GetFullPath(Path.Combine(targetDir, cleanName));
            if (IsProtectedSystemPath(fullPath))
            {
                return (false, string.Empty, "Blocked for safety: target path is inside a protected Windows folder.");
            }

            if (!allowOverwrite)
            {
                fullPath = GetNonOverwritingPath(fullPath);
            }

            if (string.Equals(ext, ".docx", StringComparison.OrdinalIgnoreCase))
            {
                WriteNativeDocx(fullPath, Path.GetFileNameWithoutExtension(fullPath), content ?? string.Empty);
            }
            else
            {
                File.WriteAllText(fullPath, content ?? string.Empty, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }

            return (true, fullPath, $"Saved {Path.GetFileName(fullPath)} to {targetDir}.");
        }
        catch (Exception ex)
        {
            return (false, string.Empty, $"Could not save file: {ex.Message}");
        }
    }

    public static string GetNonOverwritingPath(string desiredPath)
    {
        if (!File.Exists(desiredPath)) return desiredPath;

        string dir = Path.GetDirectoryName(desiredPath) ?? string.Empty;
        string stem = Path.GetFileNameWithoutExtension(desiredPath);
        string ext = Path.GetExtension(desiredPath);

        for (int n = 2; n < 1000; n++)
        {
            string candidate = Path.Combine(dir, $"{stem} ({n}){ext}");
            if (!File.Exists(candidate)) return candidate;
        }
        return Path.Combine(dir, $"{stem} ({DateTime.Now:HHmmss}){ext}");
    }

    public static string ResolveTargetDirectory(string? location)
    {
        var raw = (location ?? string.Empty).Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(raw))
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        }

        // Full drive path like "D:\School"
        if (Path.IsPathRooted(raw))
        {
            return Path.GetFullPath(raw);
        }

        // Named roots and subfolders like "Desktop", "Documents\Letters", "Downloads\Notes"
        var normalized = raw.Replace('/', '\\').TrimStart('\\');
        var parts = normalized.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        }

        string rootFolder = parts[0].ToLowerInvariant() switch
        {
            "desktop" => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            "documents" or "my documents" => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "downloads" => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            _ => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };

        var subParts = parts[0].ToLowerInvariant() is "desktop" or "documents" or "my documents" or "downloads"
            ? parts.Skip(1)
            : parts;

        string combined = rootFolder;
        foreach (var seg in subParts)
        {
            if (seg == ".." || seg == ".") continue;
            combined = Path.Combine(combined, SanitizeSegment(seg));
        }

        return Path.GetFullPath(combined);
    }

    public static bool IsProtectedSystemPath(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath)) return true;
        string p;
        try { p = Path.GetFullPath(fullPath).TrimEnd('\\'); }
        catch { return true; }

        var protectedRoots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            @"C:\Windows",
            @"C:\Program Files",
            @"C:\Program Files (x86)",
            @"C:\ProgramData",
        };

        foreach (var root in protectedRoots)
        {
            if (string.IsNullOrWhiteSpace(root)) continue;
            var r = root.TrimEnd('\\');
            if (p.Equals(r, StringComparison.OrdinalIgnoreCase) ||
                p.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return p.Contains(@"\System32", StringComparison.OrdinalIgnoreCase)
            || p.Contains(@"\SysWOW64", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Writes a standards-compliant Microsoft Word OpenXML (.docx) package directly via ZipArchive.
    /// </summary>
    public static void WriteNativeDocx(string outputPath, string title, string markdownOrPlainText)
    {
        if (File.Exists(outputPath)) File.Delete(outputPath);

        using var archive = ZipFile.Open(outputPath, ZipArchiveMode.Create);

        WriteZipEntry(archive, "[Content_Types].xml",
            """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""" +
            """<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">""" +
            """<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>""" +
            """<Default Extension="xml" ContentType="application/xml"/>""" +
            """<Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>""" +
            """<Override PartName="/word/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml"/>""" +
            """</Types>""");

        WriteZipEntry(archive, "_rels/.rels",
            """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""" +
            """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">""" +
            """<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/>""" +
            """</Relationships>""");

        WriteZipEntry(archive, "word/_rels/document.xml.rels",
            """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""" +
            """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">""" +
            """<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>""" +
            """</Relationships>""");

        WriteZipEntry(archive, "word/styles.xml",
            """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""" +
            """<w:styles xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">""" +
            """<w:style w:type="paragraph" w:default="1" w:styleId="Normal"><w:name w:val="Normal"/><w:rPr><w:rFonts w:ascii="Calibri" w:hAnsi="Calibri"/><w:sz w:val="22"/></w:rPr></w:style>""" +
            """<w:style w:type="paragraph" w:styleId="Heading1"><w:name w:val="heading 1"/><w:pPr><w:spacing w:before="240" w:after="120"/></w:pPr><w:rPr><w:b/><w:sz w:val="32"/><w:color w:val="1E293B"/></w:rPr></w:style>""" +
            """<w:style w:type="paragraph" w:styleId="Heading2"><w:name w:val="heading 2"/><w:pPr><w:spacing w:before="180" w:after="80"/></w:pPr><w:rPr><w:b/><w:sz w:val="26"/><w:color w:val="334155"/></w:rPr></w:style>""" +
            """</w:styles>""");

        var bodyXml = new StringBuilder();
        bodyXml.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        bodyXml.Append("""<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>""");

        var lines = (markdownOrPlainText ?? string.Empty).Replace("\r\n", "\n").Split('\n');
        foreach (var rawLine in lines)
        {
            var line = rawLine.TrimEnd();
            if (line.StartsWith("## "))
            {
                AppendDocxParagraph(bodyXml, line[3..].Trim(), "Heading2", bold: true);
            }
            else if (line.StartsWith("# "))
            {
                AppendDocxParagraph(bodyXml, line[2..].Trim(), "Heading1", bold: true);
            }
            else if (line.StartsWith("- ") || line.StartsWith("* "))
            {
                AppendDocxParagraph(bodyXml, "• " + line[2..].Trim(), "Normal", bold: false);
            }
            else
            {
                AppendDocxParagraph(bodyXml, line, "Normal", bold: false);
            }
        }

        bodyXml.Append("<w:sectPr><w:pgSz w:w=\"12240\" w:h=\"15840\"/><w:pgMar w:top=\"1440\" w:right=\"1440\" w:bottom=\"1440\" w:left=\"1440\"/></w:sectPr>");
        bodyXml.Append("</w:body></w:document>");
        WriteZipEntry(archive, "word/document.xml", bodyXml.ToString());
    }

    private static void AppendDocxParagraph(StringBuilder sb, string text, string styleId, bool bold)
    {
        var escaped = SecurityElement.Escape(text) ?? string.Empty;
        sb.Append("<w:p><w:pPr><w:pStyle w:val=\"").Append(styleId).Append("\"/></w:pPr><w:r>");
        if (bold) sb.Append("<w:rPr><w:b/></w:rPr>");
        sb.Append("<w:t xml:space=\"preserve\">").Append(escaped).Append("</w:t></w:r></w:p>");
    }

    private static void WriteZipEntry(ZipArchive archive, string entryPath, string content)
    {
        var entry = archive.CreateEntry(entryPath, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }

    private static string SanitizeFileName(string name)
    {
        var clean = Path.GetFileName((name ?? string.Empty).Trim());
        foreach (char c in Path.GetInvalidFileNameChars())
        {
            clean = clean.Replace(c, '_');
        }
        return clean.Trim();
    }

    private static string SanitizeSegment(string seg)
    {
        var clean = seg.Trim();
        foreach (char c in Path.GetInvalidFileNameChars())
        {
            clean = clean.Replace(c, '_');
        }
        return clean;
    }
}
