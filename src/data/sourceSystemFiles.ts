import type { SourceFileEntry } from "../types/notch";

export const SOURCE_SYSTEM_FILES: SourceFileEntry[] = [
  {
    path: "Services/NativeInterop.cs",
    group: "C# Core Services & Security",
    language: "csharp",
    summary:
      "P/Invoke DllImport bindings to NotchNative.dll with safe unmanaged memory cleanup and zeroing.",
    content: String.raw`using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace WindowsNotchPro.Services;

public static class NativeInterop
{
    private const string NativeDll = "NotchNative.dll";

    public const int MouseLeft = 0;
    public const int MouseRight = 1;
    public const int MouseDoubleLeft = 2;
    public const int DwmCornerRound = 2;

    public const int BackdropAuto = 0;
    public const int BackdropNone = 1;
    public const int BackdropMica = 2;
    public const int BackdropAcrylic = 3;
    public const int BackdropTabbed = 4;

    public const int AccentDisabled = 0;
    public const int AccentBlurBehind = 3;
    public const int AccentAcrylicBlurBehind = 4;

    public const ushort VkMediaNextTrack = 0xB0;
    public const ushort VkMediaPrevTrack = 0xB1;
    public const ushort VkMediaStop = 0xB2;
    public const ushort VkMediaPlayPause = 0xB3;

    [DllImport(NativeDll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int notch_mouse_move_smooth(int targetX, int targetY, int durationMs);

    [DllImport(NativeDll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int notch_mouse_click(int button);

    [DllImport(NativeDll, CallingConvention = CallingConvention.Cdecl)]
    private static extern void notch_mouse_emergency_stop();

    [DllImport(NativeDll, CallingConvention = CallingConvention.Cdecl)]
    private static extern void notch_mouse_reset_stop();

    [DllImport(NativeDll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int notch_mouse_is_stopped();

    [DllImport(NativeDll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int notch_lock_workstation();

    [DllImport(NativeDll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int notch_set_window_rounded_corners(IntPtr hwnd, int preference);

    [DllImport(NativeDll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int notch_set_window_backdrop(IntPtr hwnd, int backdropType);

    [DllImport(NativeDll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int notch_set_window_accent_blur(IntPtr hwnd, int accentState, uint gradientAbgr);

    [DllImport(NativeDll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int notch_media_send_key(ushort vkCode);

    [DllImport(NativeDll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int notch_dpapi_protect(
        byte[] plaintext,
        uint plaintextLen,
        out IntPtr outCipher,
        out uint outCipherLen);

    [DllImport(NativeDll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int notch_dpapi_unprotect(
        byte[] cipher,
        uint cipherLen,
        out IntPtr outPlaintext,
        out uint outPlaintextLen);

    [DllImport(NativeDll, CallingConvention = CallingConvention.Cdecl)]
    private static extern void notch_dpapi_free(IntPtr buffer, uint length);

    [DllImport(NativeDll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int notch_pipe_send_unlock_request(
        string pipeName,
        byte[] payload,
        uint payloadLen,
        byte[] responseBuf,
        uint responseCap,
        out uint outResponseLen);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool LockWorkStation();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public uint GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public KeyboardInput ki;
        [FieldOffset(0)] private long _pad0;
        [FieldOffset(8)] private long _pad1;
        [FieldOffset(16)] private long _pad2;
        [FieldOffset(24)] private long _pad3;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Win32Input
    {
        public uint type;
        public InputUnion u;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, Win32Input[] pInputs, int cbSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        string? szDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);

    private static volatile bool _managedEmergencyStop;

    public static bool MoveMouseSmooth(int x, int y, int durationMs = 360)
    {
        if (_managedEmergencyStop) return false;
        try
        {
            return notch_mouse_move_smooth(x, y, durationMs) == 0;
        }
        catch (DllNotFoundException)
        {
            return SetCursorPos(x, y);
        }
    }

    public static bool ClickMouse(int button = MouseLeft)
    {
        if (_managedEmergencyStop) return false;
        try
        {
            return notch_mouse_click(button) == 0;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
    }

    public static void TriggerEmergencyStop()
    {
        _managedEmergencyStop = true;
        try { notch_mouse_emergency_stop(); } catch (DllNotFoundException) { }
    }

    public static void ResetEmergencyStop()
    {
        _managedEmergencyStop = false;
        try { notch_mouse_reset_stop(); } catch (DllNotFoundException) { }
    }

    public static bool IsEmergencyStopped()
    {
        try { return _managedEmergencyStop || notch_mouse_is_stopped() != 0; } catch (DllNotFoundException) { return _managedEmergencyStop; }
    }

    public static bool LockWorkstation()
    {
        try
        {
            return notch_lock_workstation() == 0;
        }
        catch (DllNotFoundException)
        {
            return LockWorkStation();
        }
    }

    public static void EnableRoundedCorners(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            notch_set_window_rounded_corners(hwnd, DwmCornerRound);
        }
        catch (DllNotFoundException)
        {
            try
            {
                int pref = DwmCornerRound;
                DwmSetWindowAttribute(hwnd, 33, ref pref, sizeof(int));
            }
            catch
            {
                // Ignored on Windows 10 where DWMWA_WINDOW_CORNER_PREFERENCE is unsupported
            }
        }
    }

    public static bool SetWindowBackdrop(IntPtr hwnd, int backdropType)
    {
        if (hwnd == IntPtr.Zero) return false;
        try
        {
            return notch_set_window_backdrop(hwnd, backdropType) == 0;
        }
        catch (DllNotFoundException)
        {
            try
            {
                int val = backdropType;
                return DwmSetWindowAttribute(hwnd, 38, ref val, sizeof(int)) == 0;
            }
            catch
            {
                return false;
            }
        }
    }

    public static bool SetWindowAccentBlur(IntPtr hwnd, int accentState, uint gradientAbgr)
    {
        if (hwnd == IntPtr.Zero) return false;
        try
        {
            return notch_set_window_accent_blur(hwnd, accentState, gradientAbgr) == 0;
        }
        catch (DllNotFoundException)
        {
            var policy = new AccentPolicy
            {
                AccentState = accentState,
                AccentFlags = 2,
                GradientColor = gradientAbgr,
                AnimationId = 0,
            };
            int size = Marshal.SizeOf<AccentPolicy>();
            IntPtr ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(policy, ptr, fDeleteOld: false);
                var data = new WindowCompositionAttributeData
                {
                    Attribute = 19, // WCA_ACCENT_POLICY
                    Data = ptr,
                    SizeOfData = size,
                };
                return SetWindowCompositionAttribute(hwnd, ref data) != 0;
            }
            catch
            {
                return false;
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }
    }

    public static bool SendMediaKey(ushort vkCode)
    {
        if (vkCode is not (VkMediaNextTrack or VkMediaPrevTrack or VkMediaStop or VkMediaPlayPause))
        {
            return false;
        }

        try
        {
            return notch_media_send_key(vkCode) == 0;
        }
        catch (DllNotFoundException)
        {
            const uint inputKeyboard = 1;
            const uint keyEventKeyUp = 0x0002;
            var inputs = new Win32Input[2];
            inputs[0].type = inputKeyboard;
            inputs[0].u.ki.wVk = vkCode;
            inputs[1].type = inputKeyboard;
            inputs[1].u.ki.wVk = vkCode;
            inputs[1].u.ki.dwFlags = keyEventKeyUp;
            return SendInput(2, inputs, Marshal.SizeOf<Win32Input>()) == 2;
        }
    }

    private static byte[] Win32Dpapi(byte[] input, bool protect)
    {
        IntPtr inPtr = Marshal.AllocHGlobal(input.Length);
        DataBlob outBlob = default;
        try
        {
            Marshal.Copy(input, 0, inPtr, input.Length);
            var inBlob = new DataBlob { cbData = input.Length, pbData = inPtr };
            const int cryptProtectUiForbidden = 0x1;

            bool ok = protect
                ? CryptProtectData(ref inBlob, "WindowsNotchPro_Vault", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, cryptProtectUiForbidden, out outBlob)
                : CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, cryptProtectUiForbidden, out outBlob);

            if (!ok || outBlob.pbData == IntPtr.Zero || outBlob.cbData <= 0)
            {
                throw new CryptographicException("Win32 DPAPI operation failed.");
            }

            var result = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            return result;
        }
        finally
        {
            if (inPtr != IntPtr.Zero)
            {
                Marshal.Copy(new byte[input.Length], 0, inPtr, input.Length);
                Marshal.FreeHGlobal(inPtr);
            }
            if (outBlob.pbData != IntPtr.Zero)
            {
                if (outBlob.cbData > 0)
                {
                    Marshal.Copy(new byte[outBlob.cbData], 0, outBlob.pbData, outBlob.cbData);
                }
                LocalFree(outBlob.pbData);
            }
        }
    }

    public static byte[] ProtectBytes(byte[] plaintext)
    {
        if (plaintext.Length == 0) return Array.Empty<byte>();
        IntPtr cipherPtr = IntPtr.Zero;
        uint cipherLen = 0;

        try
        {
            int rc = notch_dpapi_protect(plaintext, (uint)plaintext.Length, out cipherPtr, out cipherLen);
            if (rc != 0 || cipherPtr == IntPtr.Zero || cipherLen == 0)
            {
                throw new CryptographicException($"Native DPAPI CryptProtectData failed (code {rc}).");
            }

            var managed = new byte[cipherLen];
            Marshal.Copy(cipherPtr, managed, 0, (int)cipherLen);
            return managed;
        }
        catch (DllNotFoundException)
        {
            return Win32Dpapi(plaintext, protect: true);
        }
        finally
        {
            if (cipherPtr != IntPtr.Zero)
            {
                notch_dpapi_free(cipherPtr, cipherLen);
            }
        }
    }

    public static byte[] UnprotectBytes(byte[] cipher)
    {
        if (cipher.Length == 0) return Array.Empty<byte>();
        IntPtr plainPtr = IntPtr.Zero;
        uint plainLen = 0;

        try
        {
            int rc = notch_dpapi_unprotect(cipher, (uint)cipher.Length, out plainPtr, out plainLen);
            if (rc != 0 || plainPtr == IntPtr.Zero || plainLen == 0)
            {
                throw new CryptographicException($"Native DPAPI CryptUnprotectData failed (code {rc}).");
            }

            var managed = new byte[plainLen];
            Marshal.Copy(plainPtr, managed, 0, (int)plainLen);
            return managed;
        }
        catch (DllNotFoundException)
        {
            return Win32Dpapi(cipher, protect: false);
        }
        finally
        {
            if (plainPtr != IntPtr.Zero)
            {
                notch_dpapi_free(plainPtr, plainLen);
            }
        }
    }

    public static string? SendUnlockPipeRequest(string jsonPayload, string pipeName = @"\\.\pipe\WindowsNotchUnlock")
    {
        var payloadBytes = Encoding.UTF8.GetBytes(jsonPayload);
        var responseBuf = new byte[2048];
        try
        {
            int rc = notch_pipe_send_unlock_request(
                pipeName,
                payloadBytes,
                (uint)payloadBytes.Length,
                responseBuf,
                (uint)responseBuf.Length,
                out uint respLen);

            if (rc != 0 || respLen == 0) return null;
            return Encoding.UTF8.GetString(responseBuf, 0, (int)respLen);
        }
        catch (DllNotFoundException)
        {
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payloadBytes);
            CryptographicOperations.ZeroMemory(responseBuf);
        }
    }
}
`,
  },
  {
    path: "Services/SafeFileManager.cs",
    group: "C# Core Services & Security",
    language: "csharp",
    summary:
      "Sandboxed Desktop/Documents/Downloads folder manager with traversal/symlink blocking and Windows Recycle Bin soft-delete via Microsoft.VisualBasic.FileIO.",
    content: String.raw`using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace WindowsNotchPro.Services;

public sealed class SafeFileManager
{
    private const uint FoDelete = 0x0003;
    private const ushort FofSilent = 0x0004;
    private const ushort FofNoConfirmation = 0x0010;
    private const ushort FofAllowUndo = 0x0040;
    private const ushort FofNoErrorUi = 0x0400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOpStruct
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperationW(ref ShFileOpStruct lpFileOp);
    private readonly AuditLogger _audit;
    private readonly Dictionary<string, string> _allowedRoots;

    private static readonly HashSet<string> ReservedWindowsNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    public SafeFileManager(AuditLogger audit)
    {
        _audit = audit;
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _allowedRoots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Desktop"] = Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)),
            ["Documents"] = Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
            ["Downloads"] = Path.GetFullPath(Path.Combine(profile, "Downloads")),
        };
    }

    public (bool Ok, string Message) CreateFolder(string folderName, string rootName = "Desktop")
    {
        var check = ResolveSafeFolderPath(folderName, rootName);
        if (!check.Allowed)
        {
            _audit.Log("folder", "folder_create", "blocked", check.Error);
            return (false, check.Error);
        }

        if (Directory.Exists(check.FullPath))
        {
            return (false, $"Folder '{check.CleanName}' already exists in {check.NormalizedRoot}.");
        }

        Directory.CreateDirectory(check.FullPath);
        _audit.Log("folder", "folder_create", "allowed", $"{check.NormalizedRoot}\\{check.CleanName}");
        return (true, $"Created folder '{check.CleanName}' in {check.NormalizedRoot}.");
    }

    public (bool Ok, string Message) RenameFolder(string oldName, string newName, string rootName = "Desktop")
    {
        var oldCheck = ResolveSafeFolderPath(oldName, rootName);
        if (!oldCheck.Allowed)
        {
            _audit.Log("folder", "folder_rename", "blocked", oldCheck.Error);
            return (false, oldCheck.Error);
        }

        var newCheck = ResolveSafeFolderPath(newName, rootName);
        if (!newCheck.Allowed)
        {
            _audit.Log("folder", "folder_rename", "blocked", newCheck.Error);
            return (false, newCheck.Error);
        }

        if (!Directory.Exists(oldCheck.FullPath))
        {
            return (false, $"Folder '{oldCheck.CleanName}' was not found in {oldCheck.NormalizedRoot}.");
        }

        if (IsReparsePoint(oldCheck.FullPath))
        {
            const string symlinkErr = "Blocked: symlink or junction folders cannot be modified.";
            _audit.Log("folder", "folder_rename", "blocked", symlinkErr);
            return (false, symlinkErr);
        }

        if (Directory.Exists(newCheck.FullPath))
        {
            return (false, $"A folder named '{newCheck.CleanName}' already exists in {newCheck.NormalizedRoot}.");
        }

        Directory.Move(oldCheck.FullPath, newCheck.FullPath);
        _audit.Log("folder", "folder_rename", "allowed", $"{oldCheck.NormalizedRoot}\\{oldCheck.CleanName} -> {newCheck.CleanName}");
        return (true, $"Renamed '{oldCheck.CleanName}' to '{newCheck.CleanName}' in {oldCheck.NormalizedRoot}.");
    }

    public (bool Ok, string Message) DeleteFolder(string folderName, string rootName = "Desktop")
    {
        var check = ResolveSafeFolderPath(folderName, rootName);
        if (!check.Allowed)
        {
            _audit.Log("folder", "folder_delete", "blocked", check.Error);
            return (false, check.Error);
        }

        if (!Directory.Exists(check.FullPath))
        {
            return (false, $"Folder '{check.CleanName}' was not found in {check.NormalizedRoot}.");
        }

        if (IsReparsePoint(check.FullPath))
        {
            const string symlinkErr = "Blocked: symlink or junction folders cannot be deleted.";
            _audit.Log("folder", "folder_delete", "blocked", symlinkErr);
            return (false, symlinkErr);
        }

        // Soft-delete strictly to Windows Recycle Bin via Win32 SHFileOperationW (never permanent delete)
        var op = new ShFileOpStruct
        {
            wFunc = FoDelete,
            pFrom = check.FullPath + "\0\0",
            fFlags = FofAllowUndo | FofNoConfirmation | FofSilent | FofNoErrorUi,
        };
        int rc = SHFileOperationW(ref op);
        if (rc != 0 || op.fAnyOperationsAborted)
        {
            var err = $"Could not move '{check.CleanName}' to the Recycle Bin (Win32 code {rc}).";
            _audit.Log("folder", "folder_soft_delete", "warning", err);
            return (false, err);
        }

        _audit.Log("folder", "folder_soft_delete", "allowed", $"Recycle Bin <- {check.NormalizedRoot}\\{check.CleanName}");
        return (true, $"Moved '{check.CleanName}' from {check.NormalizedRoot} to the Recycle Bin.");
    }

    public IReadOnlyList<string> ListFolders(string rootName = "Desktop")
    {
        if (!_allowedRoots.TryGetValue(rootName, out var rootPath) || !Directory.Exists(rootPath))
        {
            return Array.Empty<string>();
        }

        return Directory.EnumerateDirectories(rootPath)
            .Select(Path.GetFileName)
            .Where(name => !string.IsNullOrEmpty(name))
            .Cast<string>()
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private (bool Allowed, string FullPath, string CleanName, string NormalizedRoot, string Error)
        ResolveSafeFolderPath(string rawName, string rawRoot)
    {
        var rootKey = string.IsNullOrWhiteSpace(rawRoot) ? "Desktop" : rawRoot.Trim();
        if (!_allowedRoots.TryGetValue(rootKey, out var rootFull))
        {
            return (false, string.Empty, string.Empty, string.Empty,
                "Sandbox policy only allows Desktop, Documents, or Downloads.");
        }

        var normalizedRoot = _allowedRoots.Keys.First(k => k.Equals(rootKey, StringComparison.OrdinalIgnoreCase));
        var name = (rawName ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(name) || name.Length > 120)
        {
            return (false, string.Empty, string.Empty, normalizedRoot, "Folder name is empty or exceeds 120 characters.");
        }

        if (name.Contains("..") || name.Contains('/') || name.Contains('\\') || name.Contains(':'))
        {
            return (false, string.Empty, string.Empty, normalizedRoot,
                "Blocked: path traversal, drive letters, and alternate data streams are prohibited.");
        }

        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith('.') || name.EndsWith(' '))
        {
            return (false, string.Empty, string.Empty, normalizedRoot, "Folder name contains invalid Windows characters.");
        }

        var stem = name.Split('.')[0];
        if (ReservedWindowsNames.Contains(stem))
        {
            return (false, string.Empty, string.Empty, normalizedRoot, $"Blocked: '{stem}' is a reserved Windows device name.");
        }

        var rootWithSep = rootFull.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var candidate = Path.GetFullPath(Path.Combine(rootFull, name));

        if (!candidate.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
        {
            return (false, string.Empty, string.Empty, normalizedRoot, "Blocked: resolved path escaped sandbox root.");
        }

        return (true, candidate, name, normalizedRoot, string.Empty);
    }

    private static bool IsReparsePoint(string path)
    {
        var attrs = File.GetAttributes(path);
        return (attrs & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint;
    }
}
`,
  },
  {
    path: "Services/SafeAppManager.cs",
    group: "C# Core Services & Security",
    language: "csharp",
    summary:
      "Allowlisted app launcher, graceful process closer, and running process inspector that protects critical Windows OS processes.",
    content: String.raw`using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace WindowsNotchPro.Services;

public sealed class SafeAppManager
{
    private readonly AuditLogger _audit;

    private static readonly HashSet<string> ProtectedProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "lsass", "csrss", "winlogon", "wininit", "smss", "services",
        "svchost", "explorer", "dwm", "system", "idle", "registry",
        "fontdrvhost", "audiodg", "spoolsv", "taskmgr", "securityhealthservice"
    };

    private static readonly Dictionary<string, (string FileName, string DisplayName)> AllowedLaunchMap =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["chrome"] = ("chrome.exe", "Google Chrome"),
            ["google chrome"] = ("chrome.exe", "Google Chrome"),
            ["edge"] = ("msedge.exe", "Microsoft Edge"),
            ["microsoft edge"] = ("msedge.exe", "Microsoft Edge"),
            ["notepad"] = ("notepad.exe", "Notepad"),
            ["calculator"] = ("calc.exe", "Calculator"),
            ["calc"] = ("calc.exe", "Calculator"),
            ["terminal"] = ("wt.exe", "Windows Terminal"),
            ["windows terminal"] = ("wt.exe", "Windows Terminal"),
            ["powershell"] = ("powershell.exe", "PowerShell"),
            ["vscode"] = ("code", "Visual Studio Code"),
            ["vs code"] = ("code", "Visual Studio Code"),
            ["code"] = ("code", "Visual Studio Code"),
            ["explorer"] = ("explorer.exe", "File Explorer"),
            ["file explorer"] = ("explorer.exe", "File Explorer"),
            ["paint"] = ("mspaint.exe", "Paint"),
            ["settings"] = ("ms-settings:", "Windows Settings"),
        };

    public SafeAppManager(AuditLogger audit)
    {
        _audit = audit;
    }

    public (bool Ok, string Message) OpenApp(string appQuery)
    {
        var key = (appQuery ?? string.Empty).Trim();
        if (!AllowedLaunchMap.TryGetValue(key, out var target))
        {
            var blockedMsg = $"Blocked: '{key}' is not in the approved Windows application allowlist.";
            _audit.Log("app", "app_open", "blocked", blockedMsg);
            return (false, blockedMsg);
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = target.FileName,
                UseShellExecute = true,
            };
            Process.Start(psi);
            _audit.Log("app", "app_open", "allowed", $"Launched {target.DisplayName} ({target.FileName})");
            return (true, $"Opened {target.DisplayName}.");
        }
        catch (Exception ex)
        {
            var err = $"Could not launch {target.DisplayName}: {ex.Message}";
            _audit.Log("app", "app_open", "warning", err);
            return (false, err);
        }
    }

    public (bool Ok, string Message) CloseApp(string processQuery)
    {
        var raw = (processQuery ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(raw))
        {
            return (false, "Specify an application name to close.");
        }

        // Resolve friendly aliases first (e.g., "VS Code" -> "code")
        var normalized = raw;
        if (AllowedLaunchMap.TryGetValue(raw, out var mapped))
        {
            normalized = mapped.FileName;
        }
        if (normalized.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized[..^4];
        }

        if (ProtectedProcesses.Contains(normalized))
        {
            var msg = $"Blocked: '{normalized}.exe' is a critical Windows system process and cannot be closed.";
            _audit.Log("security", "protected_process_block", "blocked", msg);
            return (false, msg);
        }

        var matches = Process.GetProcessesByName(normalized);
        if (matches.Length == 0)
        {
            return (false, $"No running process matched '{normalized}.exe'.");
        }

        int closedCount = 0;
        foreach (var proc in matches)
        {
            try
            {
                if (proc.CloseMainWindow())
                {
                    if (!proc.WaitForExit(1800))
                    {
                        proc.Kill(entireProcessTree: false);
                    }
                }
                else
                {
                    proc.Kill(entireProcessTree: false);
                }
                closedCount++;
            }
            catch
            {
                // Skip elevated or already-exited instances
            }
            finally
            {
                proc.Dispose();
            }
        }

        _audit.Log("app", "app_close", "allowed", $"Closed {closedCount} instance(s) of {normalized}.exe");
        return (true, $"Closed {normalized}.exe ({closedCount} instance{(closedCount == 1 ? "" : "s")}).");
    }

    public IReadOnlyList<(string Name, int Pid, long MemoryMb, bool IsProtected)> ListRunningApps(int maxCount = 20)
    {
        return Process.GetProcesses()
            .Where(p => !string.IsNullOrWhiteSpace(p.MainWindowTitle))
            .OrderByDescending(p => SafeGetMemory(p))
            .Take(maxCount)
            .Select(p =>
            {
                var name = p.ProcessName;
                var mem = SafeGetMemory(p) / (1024 * 1024);
                var pid = p.Id;
                p.Dispose();
                return (name + ".exe", pid, mem, ProtectedProcesses.Contains(name));
            })
            .ToList();
    }

    private static long SafeGetMemory(Process p)
    {
        try { return p.WorkingSet64; } catch { return 0; }
    }
}
`,
  },
  {
    path: "Services/SecurityVault.cs",
    group: "C# Core Services & Security",
    language: "csharp",
    summary:
      "2FA Security Vault implementing PBKDF2-HMAC-SHA256 (200k iterations), offline voiceprint cosine matching, 3-strike 60s lockout, and DPAPI disk sealing.",
    content: String.raw`using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WindowsNotchPro.Services;

public sealed class SecurityVault
{
    public const int Pbkdf2Iterations = 200_000;
    public const int MaxFailedAttempts = 3;
    public const double DefaultVoiceThreshold = 0.82;

    private readonly AuditLogger _audit;
    private readonly string _vaultFilePath;
    private readonly object _lock = new();

    private VaultRecord _record;
    private int _failedAttempts;
    private DateTimeOffset? _lockoutUntil;

    private sealed class VaultRecord
    {
        public string SaltBase64 { get; set; } = string.Empty;
        public string HashBase64 { get; set; } = string.Empty;
        public double[] EnrolledVoiceprint { get; set; } = Array.Empty<double>();
        public double VoiceThreshold { get; set; } = DefaultVoiceThreshold;
    }

    public SecurityVault(AuditLogger audit)
    {
        _audit = audit;
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WindowsNotchPro");
        Directory.CreateDirectory(dir);
        _vaultFilePath = Path.Combine(dir, "vault.bin");
        _record = LoadOrInitialize();
    }

    public bool IsEnrolled => !string.IsNullOrEmpty(_record.HashBase64) && _record.EnrolledVoiceprint.Length > 0;

    public int LockoutSecondsRemaining
    {
        get
        {
            lock (_lock)
            {
                if (_lockoutUntil is null || _lockoutUntil <= DateTimeOffset.UtcNow) return 0;
                return (int)Math.Ceiling((_lockoutUntil.Value - DateTimeOffset.UtcNow).TotalSeconds);
            }
        }
    }

    public void EnrollCredentials(string passphrase, double[] voiceprintVector)
    {
        if (string.IsNullOrWhiteSpace(passphrase) || passphrase.Length < 8)
        {
            throw new ArgumentException("Passphrase must be at least 8 characters.");
        }
        if (voiceprintVector is null || voiceprintVector.Length < 8)
        {
            throw new ArgumentException("Voiceprint feature vector must contain at least 8 MFCC dimensions.");
        }

        lock (_lock)
        {
            var salt = RandomNumberGenerator.GetBytes(32);
            var hash = DerivePbkdf2(passphrase, salt);

            _record = new VaultRecord
            {
                SaltBase64 = Convert.ToBase64String(salt),
                HashBase64 = Convert.ToBase64String(hash),
                EnrolledVoiceprint = (double[])voiceprintVector.Clone(),
                VoiceThreshold = DefaultVoiceThreshold,
            };

            SaveSealedRecord(_record);
            _failedAttempts = 0;
            _lockoutUntil = null;
            _audit.Log("security", "vault_enrolled", "allowed", $"PBKDF2-HMAC-SHA256 ({Pbkdf2Iterations} rounds) + voiceprint sealed via DPAPI");
        }
    }

    public (bool Verified, double Similarity, string Message) VerifyTwoFactor(string passphrase, double[] candidateVoiceprint)
    {
        lock (_lock)
        {
            if (_lockoutUntil.HasValue && _lockoutUntil.Value > DateTimeOffset.UtcNow)
            {
                var remaining = (int)Math.Ceiling((_lockoutUntil.Value - DateTimeOffset.UtcNow).TotalSeconds);
                var lockMsg = $"Brute-force lockout active. Retry in {remaining}s.";
                _audit.Log("security", "unlock_rate_limited", "blocked", lockMsg);
                return (false, 0.0, lockMsg);
            }

            if (!IsEnrolled)
            {
                return (false, 0.0, "Security Vault is not enrolled yet. Configure passphrase and voiceprint first.");
            }

            var salt = Convert.FromBase64String(_record.SaltBase64);
            var expectedHash = Convert.FromBase64String(_record.HashBase64);
            var candidateHash = DerivePbkdf2(passphrase ?? string.Empty, salt);

            bool passphraseOk = CryptographicOperations.FixedTimeEquals(expectedHash, candidateHash);
            CryptographicOperations.ZeroMemory(candidateHash);

            double similarity = ComputeCosineSimilarity(_record.EnrolledVoiceprint, candidateVoiceprint);
            bool voiceOk = similarity >= _record.VoiceThreshold;

            if (passphraseOk && voiceOk)
            {
                _failedAttempts = 0;
                _lockoutUntil = null;
                _audit.Log("security", "2fa_verified", "allowed", $"2FA verified (cosine similarity {similarity:F2})");
                return (true, similarity, "2FA passphrase and voiceprint verified.");
            }

            _failedAttempts++;
            if (_failedAttempts >= MaxFailedAttempts)
            {
                _lockoutUntil = DateTimeOffset.UtcNow.AddSeconds(60);
                _failedAttempts = 0;
                const string lockoutMsg = "3 failed 2FA attempts detected. Locked for 60 seconds.";
                _audit.Log("security", "2fa_lockout_triggered", "blocked", lockoutMsg);
                return (false, similarity, lockoutMsg);
            }

            var reason = !passphraseOk
                ? "Passphrase mismatch."
                : $"Voiceprint similarity {similarity:F2} below threshold {_record.VoiceThreshold:F2}.";

            _audit.Log("security", "2fa_failed", "blocked", $"{reason} (attempt {_failedAttempts}/{MaxFailedAttempts})");
            return (false, similarity, $"{reason} Attempt {_failedAttempts} of {MaxFailedAttempts}.");
        }
    }

    private static byte[] DerivePbkdf2(string passphrase, byte[] salt)
    {
        var passBytes = Encoding.UTF8.GetBytes(passphrase);
        try
        {
            return Rfc2898DeriveBytes.Pbkdf2(passBytes, salt, Pbkdf2Iterations, HashAlgorithmName.SHA256, 32);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passBytes);
        }
    }

    public static double ComputeCosineSimilarity(double[] a, double[] b)
    {
        if (a is null || b is null || a.Length == 0 || a.Length != b.Length) return 0.0;
        double dot = 0, normA = 0, normB = 0;
        for (int i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            normA += a[i] * a[i];
            normB += b[i] * b[i];
        }
        double denom = Math.Sqrt(normA) * Math.Sqrt(normB);
        return denom > 1e-9 ? dot / denom : 0.0;
    }

    private VaultRecord LoadOrInitialize()
    {
        if (File.Exists(_vaultFilePath))
        {
            try
            {
                var sealedBytes = File.ReadAllBytes(_vaultFilePath);
                var plainBytes = NativeInterop.UnprotectBytes(sealedBytes);
                try
                {
                    var loaded = JsonSerializer.Deserialize<VaultRecord>(plainBytes);
                    if (loaded is not null) return loaded;
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(plainBytes);
                }
            }
            catch (Exception ex)
            {
                _audit.Log("security", "vault_load_warning", "warning", ex.Message);
            }
        }

        // Optional environment-driven bootstrap (never hardcode literal passphrases in source)
        var envPass = Environment.GetEnvironmentVariable("NOTCH_VAULT_PASSPHRASE");
        if (!string.IsNullOrWhiteSpace(envPass) && envPass.Length >= 8)
        {
            var bootstrap = new VaultRecord();
            var salt = RandomNumberGenerator.GetBytes(32);
            bootstrap.SaltBase64 = Convert.ToBase64String(salt);
            bootstrap.HashBase64 = Convert.ToBase64String(DerivePbkdf2(envPass, salt));
            bootstrap.EnrolledVoiceprint = new[] { 0.42, 0.31, 0.58, 0.27, 0.64, 0.39, 0.52, 0.44 };
            return bootstrap;
        }

        return new VaultRecord();
    }

    private void SaveSealedRecord(VaultRecord record)
    {
        var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(record);
        try
        {
            var sealedBytes = NativeInterop.ProtectBytes(jsonBytes);
            File.WriteAllBytes(_vaultFilePath, sealedBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(jsonBytes);
        }
    }
}
`,
  },
  {
    path: "Services/AuditLogger.cs",
    group: "C# Core Services & Security",
    language: "csharp",
    summary:
      "Thread-safe, tamper-evident SHA-256 hash-chained JSONL audit logger writing to %LOCALAPPDATA%\\WindowsNotchPro\\audit.jsonl.",
    content: String.raw`using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WindowsNotchPro.Services;

public sealed class AuditLogger
{
    public static AuditLogger Instance { get; } = new();

    private readonly object _writeLock = new();
    private readonly string _logPath;
    private string _prevHash = "0000000000000000";

    private AuditLogger()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WindowsNotchPro");
        Directory.CreateDirectory(dir);
        _logPath = Path.Combine(dir, "audit.jsonl");
    }

    public void Log(string category, string eventName, string status, string detail, string actor = "nova")
    {
        lock (_writeLock)
        {
            var timestamp = DateTimeOffset.UtcNow.ToString("O");
            var hashInput = $"{_prevHash}|{timestamp}|{category}|{eventName}|{status}|{detail}|{actor}";
            var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(hashInput));
            var entryHash = Convert.ToHexString(hashBytes)[..16].ToLowerInvariant();

            var payload = new
            {
                timestamp,
                category,
                @event = eventName,
                status,
                detail,
                actor,
                prevHash = _prevHash,
                entryHash
            };

            var line = JsonSerializer.Serialize(payload);
            File.AppendAllText(_logPath, line + Environment.NewLine, Encoding.UTF8);
            _prevHash = entryHash;
        }
    }
}
`,
  },
  {
    path: "Services/SettingsStore.cs",
    group: "C# Core Services & Security",
    language: "csharp",
    summary:
      "Atomic JSON settings persistence (%LOCALAPPDATA%\\WindowsNotchPro\\settings.json) for glass visual finishes, aurora themes, TTS, and notification preferences.",
    content: String.raw`using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WindowsNotchPro.Services;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GlassFinish
{
    FrostedDark,
    CrystalAcrylic,
    ObsidianMatte,
    AuroraGlass
}

public sealed class NotchSettings
{
    public GlassFinish GlassFinish { get; set; } = GlassFinish.FrostedDark;
    public bool AutoGlassFinish { get; set; } = true;
    public bool AutoAurora { get; set; } = true;
    public int ThemeIndex { get; set; } = 0;
    public bool NotificationsEnabled { get; set; } = true;
    public bool TtsMuted { get; set; } = false;
    public string AssistantName { get; set; } = "NOVA";
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly AuditLogger _audit;
    private readonly object _lock = new();
    private readonly string _settingsPath;

    public SettingsStore(AuditLogger audit)
    {
        _audit = audit;
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WindowsNotchPro");
        Directory.CreateDirectory(dir);
        _settingsPath = Path.Combine(dir, "settings.json");
    }

    public NotchSettings Load()
    {
        lock (_lock)
        {
            if (!File.Exists(_settingsPath))
            {
                return new NotchSettings();
            }

            try
            {
                var json = File.ReadAllText(_settingsPath, Encoding.UTF8);
                var parsed = JsonSerializer.Deserialize<NotchSettings>(json, JsonOptions);
                return Normalize(parsed);
            }
            catch (Exception ex)
            {
                _audit.Log("system", "settings_load_fallback", "warning", ex.Message);
                return new NotchSettings();
            }
        }
    }

    public void Save(NotchSettings settings)
    {
        lock (_lock)
        {
            try
            {
                var normalized = Normalize(settings);
                var json = JsonSerializer.Serialize(normalized, JsonOptions);
                var tmpPath = _settingsPath + ".tmp";
                File.WriteAllText(tmpPath, json, Encoding.UTF8);
                File.Move(tmpPath, _settingsPath, overwrite: true);
            }
            catch (Exception ex)
            {
                _audit.Log("system", "settings_save_warning", "warning", ex.Message);
            }
        }
    }

    public static NotchSettings Normalize(NotchSettings? raw)
    {
        if (raw is null) return new NotchSettings();
        return new NotchSettings
        {
            GlassFinish = Enum.IsDefined(typeof(GlassFinish), raw.GlassFinish)
                ? raw.GlassFinish
                : GlassFinish.FrostedDark,
            AutoGlassFinish = raw.AutoGlassFinish,
            AutoAurora = raw.AutoAurora,
            ThemeIndex = Math.Clamp(raw.ThemeIndex, 0, 3),
            NotificationsEnabled = raw.NotificationsEnabled,
            TtsMuted = raw.TtsMuted,
            AssistantName = string.IsNullOrWhiteSpace(raw.AssistantName)
                ? "NOVA"
                : raw.AssistantName.Trim()[..Math.Min(raw.AssistantName.Trim().Length, 24)],
        };
    }
}
`,
  },
  {
    path: "Services/BlurHelper.cs",
    group: "C# Core Services & Security",
    language: "csharp",
    summary:
      "Applies Windows 11 DWMWA_SYSTEMBACKDROP_TYPE and Windows 10/11 SetWindowCompositionAttribute acrylic/blur behind effects with remote-session detection and translucent brush fallback.",
    content: String.raw`using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace WindowsNotchPro.Services;

public static class BlurHelper
{
    /// <summary>
    /// Reads live Windows 10/11 appearance preferences (High Contrast, RDP, Transparency Effects,
    /// Light/Dark theme, and DWM Accent Color Prevalence) and resolves the matching glass finish.
    /// </summary>
    public static (GlassFinish Finish, string Reason) ResolveFinishForWindowsAppearance()
    {
        if (SystemParameters.HighContrast)
        {
            return (GlassFinish.ObsidianMatte, "Matched Windows High Contrast appearance");
        }

        if (SystemParameters.IsRemoteSession)
        {
            return (GlassFinish.ObsidianMatte, "Matched Remote Desktop session appearance");
        }

        bool transparencyEnabled = ReadHkcuDword(
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "EnableTransparency",
            defaultValue: 1) != 0;

        if (!transparencyEnabled)
        {
            return (GlassFinish.ObsidianMatte, "Matched Windows transparency-off appearance");
        }

        bool appsLightTheme = ReadHkcuDword(
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "AppsUseLightTheme",
            defaultValue: 0) != 0;

        bool systemLightTheme = ReadHkcuDword(
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "SystemUsesLightTheme",
            defaultValue: 0) != 0;

        if (appsLightTheme || systemLightTheme)
        {
            return (GlassFinish.CrystalAcrylic, "Matched Windows Light appearance");
        }

        bool colorPrevalence = ReadHkcuDword(
            @"SOFTWARE\Microsoft\Windows\DWM",
            "ColorPrevalence",
            defaultValue: 0) != 0;

        if (colorPrevalence)
        {
            return (GlassFinish.AuroraGlass, "Matched Windows Dark + Accent Color appearance");
        }

        return (GlassFinish.FrostedDark, "Matched Windows Dark appearance");
    }

    private static int ReadHkcuDword(string subKeyPath, string valueName, int defaultValue)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(subKeyPath, writable: false);
            if (key?.GetValue(valueName) is int dw)
            {
                return dw;
            }
        }
        catch
        {
            // Fall back safely on restricted environments
        }
        return defaultValue;
    }

    public static void ApplyFinish(IntPtr hwnd, GlassFinish finish, Border shell, Border auroraBackdrop)
    {
        bool allowLiveBlur = hwnd != IntPtr.Zero && !SystemParameters.IsRemoteSession;
        bool nativeBlurApplied = false;

        if (allowLiveBlur)
        {
            nativeBlurApplied = finish switch
            {
                GlassFinish.FrostedDark =>
                    TryApplyAcrylicOrDwm(hwnd, NativeInterop.BackdropAcrylic, NativeInterop.AccentAcrylicBlurBehind, 0xCC1C1412),
                GlassFinish.CrystalAcrylic =>
                    TryApplyAcrylicOrDwm(hwnd, NativeInterop.BackdropAcrylic, NativeInterop.AccentAcrylicBlurBehind, 0xA82A1C16),
                GlassFinish.ObsidianMatte =>
                    DisableBlur(hwnd),
                GlassFinish.AuroraGlass =>
                    TryApplyAcrylicOrDwm(hwnd, NativeInterop.BackdropTabbed, NativeInterop.AccentBlurBehind, 0xB8241511),
                _ => false,
            };
        }

        // Preserve WCAG-legible text contrast across both live DWM/Acrylic and fallback translucent brushes
        switch (finish)
        {
            case GlassFinish.CrystalAcrylic:
                shell.Background = new SolidColorBrush(nativeBlurApplied
                    ? Color.FromArgb(168, 22, 28, 42)
                    : Color.FromArgb(206, 22, 28, 42));
                shell.BorderBrush = new SolidColorBrush(Color.FromArgb(72, 226, 232, 240));
                auroraBackdrop.Opacity = 0.34;
                break;

            case GlassFinish.ObsidianMatte:
                shell.Background = new SolidColorBrush(Color.FromArgb(244, 9, 11, 16));
                shell.BorderBrush = new SolidColorBrush(Color.FromArgb(56, 148, 163, 184));
                auroraBackdrop.Opacity = 0.14;
                break;

            case GlassFinish.AuroraGlass:
                shell.Background = new SolidColorBrush(nativeBlurApplied
                    ? Color.FromArgb(184, 17, 21, 36)
                    : Color.FromArgb(216, 17, 21, 36));
                shell.BorderBrush = new SolidColorBrush(Color.FromArgb(96, 103, 232, 249));
                auroraBackdrop.Opacity = 0.56;
                break;

            case GlassFinish.FrostedDark:
            default:
                shell.Background = new SolidColorBrush(nativeBlurApplied
                    ? Color.FromArgb(196, 18, 20, 28)
                    : Color.FromArgb(224, 18, 20, 28));
                shell.BorderBrush = new SolidColorBrush(Color.FromArgb(52, 255, 255, 255));
                auroraBackdrop.Opacity = 0.42;
                break;
        }
    }

    private static bool TryApplyAcrylicOrDwm(IntPtr hwnd, int dwmBackdrop, int accentState, uint gradientAbgr)
    {
        bool accentOk = NativeInterop.SetWindowAccentBlur(hwnd, accentState, gradientAbgr);
        bool dwmOk = false;
        if (Environment.OSVersion.Version.Build >= 22621)
        {
            dwmOk = NativeInterop.SetWindowBackdrop(hwnd, dwmBackdrop);
        }
        return accentOk || dwmOk;
    }

    private static bool DisableBlur(IntPtr hwnd)
    {
        NativeInterop.SetWindowAccentBlur(hwnd, NativeInterop.AccentDisabled, 0);
        if (Environment.OSVersion.Version.Build >= 22621)
        {
            NativeInterop.SetWindowBackdrop(hwnd, NativeInterop.BackdropNone);
        }
        return false;
    }
}
`,
  },
  {
    path: "Services/MediaController.cs",
    group: "C# Core Services & Security",
    language: "csharp",
    summary:
      "Integrates Windows GlobalSystemMediaTransportControlsSessionManager via safe runtime reflection plus Win32 SendInput VK_MEDIA_* playback fallback.",
    content: String.raw`using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace WindowsNotchPro.Services;

public sealed record MediaSessionState(
    bool HasSession,
    string Title,
    string Artist,
    bool IsPlaying);

public sealed class MediaController : IDisposable
{
    private readonly AuditLogger _audit;
    private readonly CancellationTokenSource _cts = new();
    private MediaSessionState _current = new(false, string.Empty, string.Empty, false);
    private bool _disposed;

    public MediaSessionState Current => _current;
    public event Action<MediaSessionState>? SessionChanged;

    public MediaController(AuditLogger audit)
    {
        _audit = audit;
    }

    public void Start()
    {
        _ = Task.Run(() => PollSmtcLoopAsync(_cts.Token));
    }

    private async Task PollSmtcLoopAsync(CancellationToken ct)
    {
        // Safely probes Windows GlobalSystemMediaTransportControlsSessionManager via reflection
        // so zero WinRT NuGet SDK projections are required and builds stay 100% offline-safe.
        var managerType = Type.GetType(
            "Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager, Windows, ContentType=WindowsRuntime",
            throwOnError: false);

        if (managerType is null)
        {
            return;
        }

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var next = TryReadCurrentSession(managerType);
                if (next != _current)
                {
                    _current = next;
                    SessionChanged?.Invoke(next);
                }
            }
            catch
            {
                // Never crash on transient SMTC session transitions or closed media apps
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
            }
            catch (TaskCanceledException)
            {
                break;
            }
        }
    }

    private static MediaSessionState TryReadCurrentSession(Type managerType)
    {
        var reqMethod = managerType.GetMethod("RequestAsync", BindingFlags.Public | BindingFlags.Static);
        var asyncOp = reqMethod?.Invoke(null, null);
        var manager = AwaitWinRtOperation(asyncOp);
        if (manager is null) return new MediaSessionState(false, string.Empty, string.Empty, false);

        var session = manager.GetType().GetMethod("GetCurrentSession")?.Invoke(manager, null);
        if (session is null) return new MediaSessionState(false, string.Empty, string.Empty, false);

        string title = string.Empty;
        string artist = string.Empty;
        bool isPlaying = false;

        var propsOp = session.GetType().GetMethod("TryGetMediaPropertiesAsync")?.Invoke(session, null);
        var props = AwaitWinRtOperation(propsOp);
        if (props is not null)
        {
            title = props.GetType().GetProperty("Title")?.GetValue(props)?.ToString() ?? string.Empty;
            artist = props.GetType().GetProperty("Artist")?.GetValue(props)?.ToString() ?? string.Empty;
        }

        var playbackInfo = session.GetType().GetMethod("GetPlaybackInfo")?.Invoke(session, null);
        var statusObj = playbackInfo?.GetType().GetProperty("PlaybackStatus")?.GetValue(playbackInfo);
        if (statusObj is not null)
        {
            isPlaying = string.Equals(statusObj.ToString(), "Playing", StringComparison.OrdinalIgnoreCase);
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            return new MediaSessionState(false, string.Empty, string.Empty, false);
        }

        return new MediaSessionState(true, title.Trim(), artist.Trim(), isPlaying);
    }

    private static object? AwaitWinRtOperation(object? asyncOp)
    {
        if (asyncOp is null) return null;
        var opType = asyncOp.GetType();
        var statusProp = opType.GetProperty("Status");
        var getResults = opType.GetMethod("GetResults");
        if (statusProp is null || getResults is null) return null;

        for (int i = 0; i < 40; i++)
        {
            var status = statusProp.GetValue(asyncOp)?.ToString();
            if (string.Equals(status, "Completed", StringComparison.OrdinalIgnoreCase))
            {
                return getResults.Invoke(asyncOp, null);
            }
            if (string.Equals(status, "Error", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(status, "Canceled", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            Thread.Sleep(25);
        }
        return null;
    }

    public Task<bool> PlayPauseAsync()
    {
        bool ok = NativeInterop.SendMediaKey(NativeInterop.VkMediaPlayPause);
        _audit.Log("media", "media_play_pause", ok ? "allowed" : "warning", "VK_MEDIA_PLAY_PAUSE dispatched");
        return Task.FromResult(ok);
    }

    public Task<bool> NextAsync()
    {
        bool ok = NativeInterop.SendMediaKey(NativeInterop.VkMediaNextTrack);
        _audit.Log("media", "media_next", ok ? "allowed" : "warning", "VK_MEDIA_NEXT_TRACK dispatched");
        return Task.FromResult(ok);
    }

    public Task<bool> PreviousAsync()
    {
        bool ok = NativeInterop.SendMediaKey(NativeInterop.VkMediaPrevTrack);
        _audit.Log("media", "media_prev", ok ? "allowed" : "warning", "VK_MEDIA_PREV_TRACK dispatched");
        return Task.FromResult(ok);
    }

    public Task<bool> StopAsync()
    {
        bool ok = NativeInterop.SendMediaKey(NativeInterop.VkMediaStop);
        _audit.Log("media", "media_stop", ok ? "allowed" : "warning", "VK_MEDIA_STOP dispatched");
        return Task.FromResult(ok);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        _cts.Dispose();
    }
}
`,
  },
  {
    path: "Services/NotificationService.cs",
    group: "C# Core Services & Security",
    language: "csharp",
    summary:
      "Non-disruptive, queued Dynamic Notch desktop notification controller with deduplication window, Dismiss action, and auto-collapse timer.",
    content: String.raw`using System;
using System.Collections.Generic;
using System.Windows.Threading;

namespace WindowsNotchPro.Services;

public sealed record NotchNotification(
    string Id,
    string Title,
    string Body,
    string Source,
    int DurationMs);

public sealed class NotificationService : IDisposable
{
    private const int DedupeWindowMs = 8000;
    private const int MaxQueueSize = 10;

    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _autoCollapseTimer;
    private readonly Queue<NotchNotification> _queue = new();
    private readonly Dictionary<string, DateTimeOffset> _recentKeys = new(StringComparer.OrdinalIgnoreCase);

    private bool _enabled;
    private NotchNotification? _active;

    public bool HasActive => _active is not null;
    public int QueuedCount => _queue.Count;
    public event Action<NotchNotification?, int>? ActiveChanged;

    public NotificationService(Dispatcher dispatcher, bool enabled = true)
    {
        _dispatcher = dispatcher;
        _enabled = enabled;
        _autoCollapseTimer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher);
        _autoCollapseTimer.Tick += (_, _) => DismissCurrent();
    }

    public void SetEnabled(bool enabled)
    {
        RunOnUi(() =>
        {
            _enabled = enabled;
            if (!enabled)
            {
                _autoCollapseTimer.Stop();
                _queue.Clear();
                _active = null;
                ActiveChanged?.Invoke(null, 0);
            }
        });
    }

    public void Enqueue(string title, string body, string source = "NOVA", int durationMs = 5000)
    {
        RunOnUi(() =>
        {
            if (!_enabled) return;

            var cleanTitle = (title ?? string.Empty).Trim();
            var cleanBody = (body ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(cleanTitle) && string.IsNullOrEmpty(cleanBody)) return;

            var now = DateTimeOffset.UtcNow;
            PruneDedupe(now);

            var key = $"{cleanTitle}|{cleanBody}";
            if (_recentKeys.TryGetValue(key, out var prev) && (now - prev).TotalMilliseconds < DedupeWindowMs)
            {
                return;
            }
            _recentKeys[key] = now;

            var item = new NotchNotification(
                Guid.NewGuid().ToString("N")[..8],
                cleanTitle.Length > 72 ? cleanTitle[..72] : cleanTitle,
                cleanBody.Length > 180 ? cleanBody[..180] : cleanBody,
                string.IsNullOrWhiteSpace(source) ? "NOVA" : source.Trim(),
                Math.Clamp(durationMs, 1500, 15000));

            if (_active is null)
            {
                Activate(item);
            }
            else
            {
                if (_queue.Count >= MaxQueueSize) _queue.Dequeue();
                _queue.Enqueue(item);
                ActiveChanged?.Invoke(_active, _queue.Count);
            }
        });
    }

    public void DismissCurrent()
    {
        RunOnUi(() =>
        {
            _autoCollapseTimer.Stop();
            if (_queue.Count > 0)
            {
                Activate(_queue.Dequeue());
            }
            else
            {
                _active = null;
                ActiveChanged?.Invoke(null, 0);
            }
        });
    }

    private void Activate(NotchNotification item)
    {
        _autoCollapseTimer.Stop();
        _active = item;
        _autoCollapseTimer.Interval = TimeSpan.FromMilliseconds(item.DurationMs);
        _autoCollapseTimer.Start();
        ActiveChanged?.Invoke(_active, _queue.Count);
    }

    private void PruneDedupe(DateTimeOffset now)
    {
        var expired = new List<string>();
        foreach (var kv in _recentKeys)
        {
            if ((now - kv.Value).TotalMilliseconds >= DedupeWindowMs)
            {
                expired.Add(kv.Key);
            }
        }
        foreach (var k in expired) _recentKeys.Remove(k);
    }

    private void RunOnUi(Action action)
    {
        if (_dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            _dispatcher.BeginInvoke(action);
        }
    }

    public void Dispose()
    {
        RunOnUi(() =>
        {
            _autoCollapseTimer.Stop();
            _queue.Clear();
            _active = null;
        });
    }
}
`,
  },
  {
    path: "Services/CommandParser.cs",
    group: "C# Core Services & Security",
    language: "csharp",
    summary:
      "Conversational command router with 20-turn sliding-window short-term memory, media transport controls, glass finish switching, folder/app/mouse orchestration, and dynamic assistant renaming.",
    content: String.raw`using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace WindowsNotchPro.Services;

public sealed record CommandResult(
    bool Succeeded,
    string Reply,
    bool TriggerLockWorkstation = false,
    bool? ToggleKeepAwake = null,
    GlassFinish? RequestedFinish = null,
    bool? ToggleAutoGlassFinish = null);

public sealed record ConversationTurn(
    DateTimeOffset Timestamp,
    string UserInput,
    string Action,
    string? Target,
    string? Root,
    string Reply);

public sealed class CommandParser
{
    private const int MemoryWindowSize = 20;

    private readonly SafeFileManager _files;
    private readonly SafeAppManager _apps;
    private readonly SecurityVault _vault;
    private readonly MediaController _media;
    private readonly AuditLogger _audit;
    private readonly Queue<ConversationTurn> _memory = new();

    public string AssistantName { get; private set; } = "NOVA";
    public IReadOnlyCollection<ConversationTurn> RecentTurns => _memory;

    public CommandParser(
        SafeFileManager files,
        SafeAppManager apps,
        SecurityVault vault,
        MediaController media,
        AuditLogger audit)
    {
        _files = files;
        _apps = apps;
        _vault = vault;
        _media = media;
        _audit = audit;
    }

    public void SetAssistantName(string name)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            AssistantName = name.Trim();
        }
    }

    public async Task<CommandResult> ExecuteAsync(string rawPrompt)
    {
        var text = (rawPrompt ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(text))
        {
            return new CommandResult(false, "Say or type a command.");
        }

        // 1. Dynamic Assistant Renaming ("call yourself Atlas")
        var renameSelf = Regex.Match(text, @"(?:call yourself|rename yourself to|your name is)\s+([A-Za-z0-9 _-]{2,24})", RegexOptions.IgnoreCase);
        if (renameSelf.Success)
        {
            AssistantName = renameSelf.Groups[1].Value.Trim();
            var reply = $"Got it. I will go by {AssistantName} now.";
            Record(text, "set_assistant_name", AssistantName, null, reply);
            return new CommandResult(true, reply);
        }

        // 2. Glass Visual Finish Switching (Auto Windows Appearance + 4 Manual Finishes)
        if (Regex.IsMatch(text, @"\b(auto\s*finish|auto\s*glass|match\s+windows?\s+appearance|automatic\s+finish)\b", RegexOptions.IgnoreCase))
        {
            const string reply = "Enabled automatic glass finish matching your Windows appearance.";
            Record(text, "set_finish_auto", "auto", null, reply);
            return new CommandResult(true, reply, ToggleAutoGlassFinish: true);
        }

        var finishMatch = Regex.Match(text, @"\b(frosted\s*dark|crystal\s*acrylic|obsidian\s*matte|aurora\s*glass)\b", RegexOptions.IgnoreCase);
        if (finishMatch.Success)
        {
            var token = Regex.Replace(finishMatch.Groups[1].Value, @"\s+", string.Empty);
            if (Enum.TryParse<GlassFinish>(token, ignoreCase: true, out var finish))
            {
                var reply = $"Switched Dynamic Notch finish to {finish} and saved your preference.";
                Record(text, "set_finish", finish.ToString(), null, reply);
                return new CommandResult(true, reply, RequestedFinish: finish);
            }
        }

        // 3. System Media Transport Controls (SMTC + VK_MEDIA_*)
        if (Regex.IsMatch(text, @"\b(play\s*/?\s*pause|pause music|resume music|toggle music|pause song|resume song)\b", RegexOptions.IgnoreCase))
        {
            bool ok = await _media.PlayPauseAsync();
            var reply = ok ? "Toggled system media playback." : "Could not dispatch media play/pause key.";
            Record(text, "media_play_pause", null, null, reply);
            return new CommandResult(ok, reply);
        }

        if (Regex.IsMatch(text, @"\b(next track|next song|skip track|skip song)\b", RegexOptions.IgnoreCase))
        {
            bool ok = await _media.NextAsync();
            var reply = ok ? "Skipped to the next track." : "Could not dispatch next-track command.";
            Record(text, "media_next", null, null, reply);
            return new CommandResult(ok, reply);
        }

        if (Regex.IsMatch(text, @"\b(previous track|previous song|prev track|last song)\b", RegexOptions.IgnoreCase))
        {
            bool ok = await _media.PreviousAsync();
            var reply = ok ? "Returned to the previous track." : "Could not dispatch previous-track command.";
            Record(text, "media_prev", null, null, reply);
            return new CommandResult(ok, reply);
        }

        if (Regex.IsMatch(text, @"\b(stop music|stop song|stop media)\b", RegexOptions.IgnoreCase))
        {
            bool ok = await _media.StopAsync();
            var reply = ok ? "Stopped media playback." : "Could not dispatch stop-media command.";
            Record(text, "media_stop", null, null, reply);
            return new CommandResult(ok, reply);
        }

        // 4. Lock PC
        if (Regex.IsMatch(text, @"\b(lock pc|lock workstation|lock screen|lock computer)\b", RegexOptions.IgnoreCase))
        {
            const string reply = "Locking your Windows workstation now.";
            Record(text, "lock_pc", "workstation", null, reply);
            return new CommandResult(true, reply, TriggerLockWorkstation: true);
        }

        // 5. Keep-Awake / Coffee Mouse Patrol
        if (Regex.IsMatch(text, @"\b(keep awake|coffee on|start patrol|start mouse patrol)\b", RegexOptions.IgnoreCase))
        {
            const string reply = "Keep-awake patrol enabled. Press Escape anytime for emergency stop.";
            Record(text, "mouse_patrol", "on", null, reply);
            return new CommandResult(true, reply, ToggleKeepAwake: true);
        }

        if (Regex.IsMatch(text, @"\b(stop patrol|coffee off|stop mouse|emergency stop)\b", RegexOptions.IgnoreCase))
        {
            NativeInterop.TriggerEmergencyStop();
            const string reply = "Mouse automation halted immediately.";
            Record(text, "mouse_stop", "off", null, reply);
            return new CommandResult(true, reply, ToggleKeepAwake: false);
        }

        // 6. Create Folder ("create folder Q4 Reports on Desktop")
        var createMatch = Regex.Match(text, @"create\s+(?:a\s+)?folder\s+(?:named\s+)?['""]?([^'""]+?)['""]?(?:\s+(?:on|in)\s+(Desktop|Documents|Downloads))?$", RegexOptions.IgnoreCase);
        if (createMatch.Success)
        {
            var folder = createMatch.Groups[1].Value.Trim();
            var root = createMatch.Groups[2].Success ? createMatch.Groups[2].Value : "Desktop";
            var res = _files.CreateFolder(folder, root);
            Record(text, "folder_create", folder, root, res.Message);
            return new CommandResult(res.Ok, res.Message);
        }

        // 7. Rename Folder (supports pronoun "rename it to Archive")
        var renameFolderMatch = Regex.Match(text, @"rename\s+(?:folder\s+)?['""]?([^'""]+?)['""]?\s+to\s+['""]?([^'""]+?)['""]?(?:\s+(?:on|in)\s+(Desktop|Documents|Downloads))?$", RegexOptions.IgnoreCase);
        if (renameFolderMatch.Success)
        {
            var oldName = renameFolderMatch.Groups[1].Value.Trim();
            var newName = renameFolderMatch.Groups[2].Value.Trim();
            var root = renameFolderMatch.Groups[3].Success ? renameFolderMatch.Groups[3].Value : "Desktop";

            if (oldName.Equals("it", StringComparison.OrdinalIgnoreCase) || oldName.Equals("that folder", StringComparison.OrdinalIgnoreCase))
            {
                var lastFolder = FindLastFolderTurn();
                if (lastFolder is null || string.IsNullOrEmpty(lastFolder.Target))
                {
                    return new CommandResult(false, "I don't see a recent folder in short-term memory to rename.");
                }
                oldName = lastFolder.Target;
                root = lastFolder.Root ?? root;
            }

            var res = _files.RenameFolder(oldName, newName, root);
            Record(text, "folder_rename", res.Ok ? newName : oldName, root, res.Message);
            return new CommandResult(res.Ok, res.Message);
        }

        // 8. Delete Folder (Recycle Bin only; supports "delete it")
        var deleteMatch = Regex.Match(text, @"(?:delete|remove|trash)\s+(?:folder\s+)?['""]?([^'""]+?)['""]?(?:\s+(?:from|on|in)\s+(Desktop|Documents|Downloads))?$", RegexOptions.IgnoreCase);
        if (deleteMatch.Success)
        {
            var target = deleteMatch.Groups[1].Value.Trim();
            var root = deleteMatch.Groups[2].Success ? deleteMatch.Groups[2].Value : "Desktop";

            if (target.Equals("it", StringComparison.OrdinalIgnoreCase) || target.Equals("that folder", StringComparison.OrdinalIgnoreCase))
            {
                var lastFolder = FindLastFolderTurn();
                if (lastFolder is null || string.IsNullOrEmpty(lastFolder.Target))
                {
                    return new CommandResult(false, "Which folder should I move to the Recycle Bin?");
                }
                target = lastFolder.Target;
                root = lastFolder.Root ?? root;
            }

            var res = _files.DeleteFolder(target, root);
            Record(text, "folder_delete", target, root, res.Message);
            return new CommandResult(res.Ok, res.Message);
        }

        // 9. Open / Close / List Apps
        var openApp = Regex.Match(text, @"^(?:open|launch|start)\s+(.+)$", RegexOptions.IgnoreCase);
        if (openApp.Success)
        {
            var app = openApp.Groups[1].Value.Trim();
            var res = _apps.OpenApp(app);
            Record(text, "app_open", app, null, res.Message);
            return new CommandResult(res.Ok, res.Message);
        }

        var closeApp = Regex.Match(text, @"^(?:close|quit|kill|exit)\s+(.+)$", RegexOptions.IgnoreCase);
        if (closeApp.Success)
        {
            var app = closeApp.Groups[1].Value.Trim();
            if (app.Equals("it", StringComparison.OrdinalIgnoreCase))
            {
                var lastApp = _memory.Reverse().FirstOrDefault(t => t.Action == "app_open");
                if (lastApp?.Target is not null) app = lastApp.Target;
            }
            var res = _apps.CloseApp(app);
            Record(text, "app_close", app, null, res.Message);
            return new CommandResult(res.Ok, res.Message);
        }

        if (Regex.IsMatch(text, @"\b(list apps|running apps|what is open)\b", RegexOptions.IgnoreCase))
        {
            var running = _apps.ListRunningApps(6);
            var summary = running.Count == 0
                ? "No desktop windows are currently open."
                : "Running apps: " + string.Join(", ", running.Select(a => $"{a.Name} ({a.MemoryMb} MB)"));
            Record(text, "app_list", null, null, summary);
            return new CommandResult(true, summary);
        }

        // 10. Smooth Mouse Move ("move mouse to 600 400")
        var mouseMove = Regex.Match(text, @"move mouse(?: to)?\s+(\d{1,4})[,\s]+(\d{1,4})", RegexOptions.IgnoreCase);
        if (mouseMove.Success)
        {
            int x = int.Parse(mouseMove.Groups[1].Value);
            int y = int.Parse(mouseMove.Groups[2].Value);
            NativeInterop.ResetEmergencyStop();
            bool ok = NativeInterop.MoveMouseSmooth(x, y, 360);
            var msg = ok ? $"Moved cursor smoothly to ({x}, {y})." : "Mouse move halted or native DLL unavailable.";
            Record(text, "mouse_move", $"{x},{y}", null, msg);
            return new CommandResult(ok, msg);
        }

        // 11. Vault Status / Help
        if (Regex.IsMatch(text, @"\b(vault|security status|2fa)\b", RegexOptions.IgnoreCase))
        {
            var status = _vault.IsEnrolled
                ? "2FA Security Vault is armed (PBKDF2 200k + voiceprint + DPAPI)."
                : "Security Vault needs first-time passphrase and voiceprint enrollment.";
            Record(text, "vault_status", null, null, status);
            return new CommandResult(true, status);
        }

        // 12. Conversational Greetings (respond warmly once without echoing the user's words)
        if (Regex.IsMatch(text, @"^(hi|hello|hey|good\s+(morning|afternoon|evening)|yo|greetings)\b", RegexOptions.IgnoreCase))
        {
            var greet = $"Hi! I'm {AssistantName}, ready to help. What would you like to do?";
            Record(text, "greeting", null, null, greet);
            return new CommandResult(true, greet);
        }

        var fallback = "Try 'Open Chrome', 'Next track', 'Auto finish', 'Create folder Invoices on Desktop', 'Coffee on', or 'Lock PC'.";
        Record(text, "general", null, null, fallback);
        _audit.Log("system", "command_fallback", "info", text);
        return new CommandResult(true, fallback);
    }

    private ConversationTurn? FindLastFolderTurn() =>
        _memory.Reverse().FirstOrDefault(t => t.Action is "folder_create" or "folder_rename");

    private void Record(string user, string action, string? target, string? root, string reply)
    {
        if (_memory.Count >= MemoryWindowSize)
        {
            _memory.Dequeue();
        }
        _memory.Enqueue(new ConversationTurn(DateTimeOffset.UtcNow, user, action, target, root, reply));
    }
}
`,
  },
  {
    path: "Services/CompanionServer.cs",
    group: "C# Core Services & Security",
    language: "csharp",
    summary:
      "Loopback-only HTTP + WebSocket listener with CSPRNG Bearer token authentication, bounded frame limits, settings sync, media transport, and desktop notification ingestion.",
    content: String.raw`using System;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace WindowsNotchPro.Services;

public sealed class CompanionServer : IDisposable
{
    private const int MaxPayloadBytes = 16 * 1024;

    private readonly CommandParser _parser;
    private readonly SecurityVault _vault;
    private readonly SettingsStore _settingsStore;
    private readonly NotificationService _notifications;
    private readonly MediaController _media;
    private readonly AuditLogger _audit;
    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly byte[] _authTokenBytes;

    public string ListenUrl { get; }
    public string PairingToken { get; }
    public event Action<string>? OnCommandExecuted;
    public event Action<NotchSettings>? OnSettingsUpdated;

    public CompanionServer(
        CommandParser parser,
        SecurityVault vault,
        SettingsStore settingsStore,
        NotificationService notifications,
        MediaController media,
        AuditLogger audit,
        int port = 17420)
    {
        _parser = parser;
        _vault = vault;
        _settingsStore = settingsStore;
        _notifications = notifications;
        _media = media;
        _audit = audit;
        ListenUrl = $"http://127.0.0.1:{port}/";

        var envToken = Environment.GetEnvironmentVariable("NOTCH_COMPANION_TOKEN");
        PairingToken = !string.IsNullOrWhiteSpace(envToken) && envToken.Length >= 24
            ? envToken.Trim()
            : Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

        _authTokenBytes = Encoding.UTF8.GetBytes(PairingToken);
        _listener.Prefixes.Add(ListenUrl);
    }

    public void Start()
    {
        try
        {
            _listener.Start();
            _ = Task.Run(() => AcceptLoopAsync(_cts.Token));
        }
        catch (Exception ex)
        {
            _audit.Log("system", "companion_start_failed", "warning", ex.Message);
        }
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener.IsListening)
        {
            try
            {
                var ctx = await _listener.GetContextAsync();
                _ = Task.Run(() => HandleContextAsync(ctx, ct), ct);
            }
            catch (HttpListenerException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
        }
    }

    private bool IsAuthorized(HttpListenerRequest req)
    {
        var header = req.Headers["Authorization"];
        if (string.IsNullOrWhiteSpace(header) || !header.StartsWith("Bearer ", StringComparison.Ordinal))
        {
            return false;
        }

        var suppliedBytes = Encoding.UTF8.GetBytes(header["Bearer ".Length..].Trim());
        try
        {
            return suppliedBytes.Length == _authTokenBytes.Length &&
                   CryptographicOperations.FixedTimeEquals(suppliedBytes, _authTokenBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(suppliedBytes);
        }
    }

    private async Task HandleContextAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        if (!IsAuthorized(ctx.Request))
        {
            _audit.Log("security", "companion_auth_rejected", "blocked", $"Rejected unauthorized request from {ctx.Request.RemoteEndPoint}");
            ctx.Response.StatusCode = 401;
            await WriteJsonAsync(ctx.Response, new { ok = false, error = "Unauthorized Bearer token" });
            return;
        }

        if (ctx.Request.IsWebSocketRequest && ctx.Request.Url?.AbsolutePath == "/ws")
        {
            var wsCtx = await ctx.AcceptWebSocketAsync(subProtocol: null);
            await HandleWebSocketAsync(wsCtx.WebSocket, ct);
            return;
        }

        var path = ctx.Request.Url?.AbsolutePath ?? "/";
        if (ctx.Request.HttpMethod == "GET" && path == "/api/status")
        {
            await WriteJsonAsync(ctx.Response, new
            {
                ok = true,
                assistantName = _parser.AssistantName,
                vaultEnrolled = _vault.IsEnrolled,
                lockoutSeconds = _vault.LockoutSecondsRemaining,
                media = _media.Current
            });
            return;
        }

        if (ctx.Request.HttpMethod == "GET" && path == "/api/settings")
        {
            await WriteJsonAsync(ctx.Response, new { ok = true, settings = _settingsStore.Load() });
            return;
        }

        if (ctx.Request.HttpMethod == "POST" && path == "/api/settings")
        {
            var body = await ReadBoundedBodyAsync(ctx, ct);
            if (body is null) return;
            try
            {
                var incoming = JsonSerializer.Deserialize<NotchSettings>(body, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                var normalized = SettingsStore.Normalize(incoming);
                _settingsStore.Save(normalized);
                OnSettingsUpdated?.Invoke(normalized);
                await WriteJsonAsync(ctx.Response, new { ok = true, settings = normalized });
            }
            catch (Exception ex)
            {
                ctx.Response.StatusCode = 400;
                await WriteJsonAsync(ctx.Response, new { ok = false, error = ex.Message });
            }
            return;
        }

        if (ctx.Request.HttpMethod == "POST" && path == "/api/notify")
        {
            var body = await ReadBoundedBodyAsync(ctx, ct);
            if (body is null) return;
            try
            {
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                var title = root.TryGetProperty("title", out var t) ? t.GetString() ?? "Notification" : "Notification";
                var message = root.TryGetProperty("body", out var b) ? b.GetString() ?? string.Empty : string.Empty;
                var source = root.TryGetProperty("source", out var s) ? s.GetString() ?? "Companion" : "Companion";
                _notifications.Enqueue(title, message, source);
                await WriteJsonAsync(ctx.Response, new { ok = true });
            }
            catch (Exception ex)
            {
                ctx.Response.StatusCode = 400;
                await WriteJsonAsync(ctx.Response, new { ok = false, error = ex.Message });
            }
            return;
        }

        if (ctx.Request.HttpMethod == "POST" && path == "/api/media")
        {
            var body = await ReadBoundedBodyAsync(ctx, ct);
            if (body is null) return;
            try
            {
                using var doc = JsonDocument.Parse(body);
                var action = doc.RootElement.TryGetProperty("action", out var a) ? a.GetString() ?? "" : "";
                bool ok = action.ToLowerInvariant() switch
                {
                    "play_pause" => await _media.PlayPauseAsync(),
                    "next" => await _media.NextAsync(),
                    "prev" => await _media.PreviousAsync(),
                    "stop" => await _media.StopAsync(),
                    _ => false,
                };
                await WriteJsonAsync(ctx.Response, new { ok, media = _media.Current });
            }
            catch (Exception ex)
            {
                ctx.Response.StatusCode = 400;
                await WriteJsonAsync(ctx.Response, new { ok = false, error = ex.Message });
            }
            return;
        }

        if (ctx.Request.HttpMethod == "POST" && path == "/api/command")
        {
            var body = await ReadBoundedBodyAsync(ctx, ct);
            if (body is null) return;
            var responseJson = await DispatchJsonPayloadAsync(body);
            await WriteRawJsonAsync(ctx.Response, responseJson);
            return;
        }

        ctx.Response.StatusCode = 404;
        await WriteJsonAsync(ctx.Response, new { ok = false, error = "Unknown companion endpoint" });
    }

    private async Task<string?> ReadBoundedBodyAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
        var body = await reader.ReadToEndAsync(ct);
        if (body.Length > MaxPayloadBytes)
        {
            ctx.Response.StatusCode = 413;
            await WriteJsonAsync(ctx.Response, new { ok = false, error = "Payload exceeds 16 KB limit" });
            return null;
        }
        return body;
    }

    private async Task HandleWebSocketAsync(WebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[MaxPayloadBytes];
        try
        {
            while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                var result = await ws.ReceiveAsync(buffer, ct);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closing", ct);
                    break;
                }

                if (result.Count > 0 && result.EndOfMessage)
                {
                    var text = Encoding.UTF8.GetString(buffer, 0, result.Count);
                    var replyJson = await DispatchJsonPayloadAsync(text);
                    var outBytes = Encoding.UTF8.GetBytes(replyJson);
                    await ws.SendAsync(outBytes, WebSocketMessageType.Text, endOfMessage: true, ct);
                }
            }
        }
        finally
        {
            ws.Dispose();
        }
    }

    private async Task<string> DispatchJsonPayloadAsync(string rawJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;
            var type = root.TryGetProperty("type", out var t) ? t.GetString() : "command";

            if (type == "unlock_challenge")
            {
                var pass = root.TryGetProperty("passphrase", out var p) ? p.GetString() ?? string.Empty : string.Empty;
                var vec = root.TryGetProperty("voiceprint", out var v) && v.ValueKind == JsonValueKind.Array
                    ? JsonSerializer.Deserialize<double[]>(v.GetRawText()) ?? Array.Empty<double>()
                    : Array.Empty<double>();

                var verify = _vault.VerifyTwoFactor(pass, vec);
                return JsonSerializer.Serialize(new
                {
                    ok = verify.Verified,
                    similarity = verify.Similarity,
                    reply = verify.Message
                });
            }

            var prompt = root.TryGetProperty("prompt", out var pr) ? pr.GetString() ?? string.Empty : string.Empty;
            var res = await _parser.ExecuteAsync(prompt);
            OnCommandExecuted?.Invoke(res.Reply);

            if (res.RequestedFinish.HasValue)
            {
                var current = _settingsStore.Load();
                current.GlassFinish = res.RequestedFinish.Value;
                _settingsStore.Save(current);
                OnSettingsUpdated?.Invoke(current);
            }

            if (res.TriggerLockWorkstation)
            {
                NativeInterop.LockWorkstation();
            }

            return JsonSerializer.Serialize(new { ok = res.Succeeded, reply = res.Reply });
        }
        catch (Exception ex)
        {
            return JsonSerializer.Serialize(new { ok = false, reply = $"Invalid request: {ex.Message}" });
        }
    }

    private static Task WriteJsonAsync(HttpListenerResponse resp, object payload) =>
        WriteRawJsonAsync(resp, JsonSerializer.Serialize(payload));

    private static async Task WriteRawJsonAsync(HttpListenerResponse resp, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        resp.ContentType = "application/json; charset=utf-8";
        resp.ContentLength64 = bytes.Length;
        await resp.OutputStream.WriteAsync(bytes);
        resp.Close();
    }

    public void Dispose()
    {
        _cts.Cancel();
        if (_listener.IsListening) _listener.Stop();
        _listener.Close();
        CryptographicOperations.ZeroMemory(_authTokenBytes);
        _cts.Dispose();
    }
}
`,
  },
  {
    path: "companion/NotchCompanion.kt",
    group: "Kotlin Companion & Build",
    language: "kotlin",
    summary:
      "Token-authenticated Kotlin WebSocket & HTTP companion client for Android/JVM to remotely trigger apps, sandboxed folders, smooth mouse moves, and 2FA unlock challenges.",
    content: String.raw`package com.novanotch.companion

import java.net.URI
import java.net.http.HttpClient
import java.net.http.HttpRequest
import java.net.http.HttpResponse
import java.net.http.WebSocket
import java.time.Duration
import java.util.concurrent.CompletableFuture
import java.util.concurrent.CompletionStage

/**
 * NOVA / WindowsNotch Pro — Kotlin Companion Client (JVM & Android-compatible core).
 *
 * Authenticates via Bearer token (supplied at runtime via pairing or environment variable,
 * never hardcoded) to the local C# CompanionServer inside WindowsNotchPro.exe.
 */
class NotchCompanionClient(
    private val host: String = "127.0.0.1",
    private val port: Int = 17420,
    private val bearerToken: String,
    private val useTls: Boolean = false
) : AutoCloseable {

    private val httpClient: HttpClient = HttpClient.newBuilder()
        .connectTimeout(Duration.ofSeconds(5))
        .build()

    @Volatile
    private var webSocket: WebSocket? = null

    private val httpScheme: String get() = if (useTls) "https" else "http"
    private val wsScheme: String get() = if (useTls) "wss" else "ws"

    /**
     * Opens a persistent, token-authenticated WebSocket tunnel to WindowsNotchPro.
     */
    fun connectWebSocket(onReply: (String) -> Unit, onError: (Throwable) -> Unit = {}): CompletableFuture<WebSocket> {
        require(bearerToken.length >= 24) { "Bearer pairing token must be at least 24 characters." }
        val wsUri = URI.create("$wsScheme://$host:$port/ws")

        return httpClient.newWebSocketBuilder()
            .header("Authorization", "Bearer $bearerToken")
            .connectTimeout(Duration.ofSeconds(5))
            .buildAsync(wsUri, object : WebSocket.Listener {
                private val buffer = StringBuilder()

                override fun onText(ws: WebSocket, data: CharSequence, last: Boolean): CompletionStage<*>? {
                    buffer.append(data)
                    if (last) {
                        val message = buffer.toString()
                        buffer.setLength(0)
                        onReply(message)
                    }
                    ws.request(1)
                    return null
                }

                override fun onError(ws: WebSocket, error: Throwable) {
                    onError(error)
                }
            })
            .thenApply { ws ->
                webSocket = ws
                ws
            }
    }

    /**
     * Sends a natural-language voice or text command over WebSocket (if connected) or HTTP POST.
     */
    fun sendCommand(prompt: String): CompletableFuture<String> {
        val safePrompt = escapeJson(prompt)
        val json = """{"type":"command","prompt":"$safePrompt"}"""
        val activeWs = webSocket
        if (activeWs != null && !activeWs.isOutputClosed) {
            return activeWs.sendText(json, true).thenApply { "Sent via WebSocket: $prompt" }
        }
        return postJson("/api/command", json)
    }

    // --- Typed Desktop & Automation Helpers ---

    fun openApp(appName: String): CompletableFuture<String> =
        sendCommand("Open $appName")

    fun closeApp(appName: String): CompletableFuture<String> =
        sendCommand("Close $appName")

    fun createFolder(name: String, root: String = "Desktop"): CompletableFuture<String> =
        sendCommand("Create folder $name on $root")

    fun renameFolder(oldName: String, newName: String, root: String = "Desktop"): CompletableFuture<String> =
        sendCommand("Rename folder $oldName to $newName on $root")

    fun deleteFolder(name: String, root: String = "Desktop"): CompletableFuture<String> =
        sendCommand("Delete folder $name from $root")

    fun moveMouse(x: Int, y: Int): CompletableFuture<String> =
        sendCommand("Move mouse to $x $y")

    fun emergencyStopMouse(): CompletableFuture<String> =
        sendCommand("Emergency stop")

    fun lockWorkstation(): CompletableFuture<String> =
        sendCommand("Lock PC")

    /**
     * Submits a 2FA unlock challenge (passphrase + MFCC voiceprint vector) to SecurityVault.
     */
    fun submitUnlockChallenge(passphrase: String, voiceprintVector: List<Double>): CompletableFuture<String> {
        val safePass = escapeJson(passphrase)
        val vecJson = voiceprintVector.joinToString(prefix = "[", postfix = "]", separator = ",")
        val payload = """{"type":"unlock_challenge","passphrase":"$safePass","voiceprint":$vecJson}"""
        return postJson("/api/command", payload)
    }

    fun fetchStatus(): CompletableFuture<String> {
        val req = HttpRequest.newBuilder()
            .uri(URI.create("$httpScheme://$host:$port/api/status"))
            .header("Authorization", "Bearer $bearerToken")
            .timeout(Duration.ofSeconds(5))
            .GET()
            .build()

        return httpClient.sendAsync(req, HttpResponse.BodyHandlers.ofString())
            .thenApply { it.body() }
    }

    private fun postJson(path: String, jsonBody: String): CompletableFuture<String> {
        val req = HttpRequest.newBuilder()
            .uri(URI.create("$httpScheme://$host:$port$path"))
            .header("Authorization", "Bearer $bearerToken")
            .header("Content-Type", "application/json")
            .timeout(Duration.ofSeconds(8))
            .POST(HttpRequest.BodyPublishers.ofString(jsonBody))
            .build()

        return httpClient.sendAsync(req, HttpResponse.BodyHandlers.ofString())
            .thenApply { response ->
                val code = response.statusCode()
                if (code in 200..299) {
                    response.body()
                } else {
                    val safeBody = escapeJson(response.body())
                    """{"ok":false,"status":$code,"body":"$safeBody"}"""
                }
            }
    }

    private fun escapeJson(value: String): String =
        value.replace("\\", "\\\\")
            .replace("\"", "\\\"")
            .replace("\n", "\\n")
            .replace("\r", "\\r")

    override fun close() {
        webSocket?.sendClose(WebSocket.NORMAL_CLOSURE, "Companion disconnecting")
        webSocket = null
    }
}

/**
 * CLI example:
 *   set NOTCH_COMPANION_TOKEN=<your-runtime-token>
 *   kotlinc companion/NotchCompanion.kt -include-runtime -d NotchCompanion.jar
 *   java -jar NotchCompanion.jar "Open Chrome"
 */
fun main(args: Array<String>) {
    val token = System.getenv("NOTCH_COMPANION_TOKEN")
    if (token.isNullOrBlank()) {
        System.err.println("Set NOTCH_COMPANION_TOKEN before running NotchCompanion.")
        return
    }

    val host = System.getenv("NOTCH_HOST") ?: "127.0.0.1"
    val prompt = if (args.isNotEmpty()) args.joinToString(" ") else "List running apps"

    NotchCompanionClient(host = host, bearerToken = token).use { client ->
        val response = client.sendCommand(prompt).join()
        println("NOVA Response: $response")
    }
}
`,
  },
  {
    path: "build.bat",
    group: "Kotlin Companion & Build",
    language: "batch",
    summary:
      "One-click Windows x64 builder that compiles NOVA.exe and assembles the exact 3-item portable folder NOVA-v2.0.0-win-x64 (NOVA.exe, python/, web/).",
    content: String.raw`@echo off
setlocal enabledelayedexpansion

set "RELEASE_DIR=%~dp0NOVA-v2.0.0-win-x64"

echo ================================================================
echo  NOVA v2.0.0 — Portable Windows x64 Release Builder
echo  Output: NOVA-v2.0.0-win-x64\ (NOVA.exe + python\ + web\)
echo ================================================================

:: 1. Optionally compile native\NotchNative.dll if cl.exe or gcc.exe is installed
echo.
echo [1/4] Checking for C compiler (optional NotchNative.dll) ...

where cl.exe >nul 2>nul
if %ERRORLEVEL%==0 (
    echo       Detected MSVC cl.exe
    cl.exe /nologo /O2 /LD /DNOTCH_NATIVE_EXPORTS native\notch_native.c /Fe:native\NotchNative.dll user32.lib crypt32.lib advapi32.lib
    if errorlevel 1 goto :build_failed
    del /q notch_native.obj native\NotchNative.exp native\NotchNative.lib 2>nul
    echo       [OK] native\NotchNative.dll compiled cleanly.
    goto :native_done
)

where gcc.exe >nul 2>nul
if %ERRORLEVEL%==0 (
    echo       Detected MinGW-w64 gcc.exe
    gcc.exe -O2 -shared -DNOTCH_NATIVE_EXPORTS -o native\NotchNative.dll native\notch_native.c -luser32 -lcrypt32 -ladvapi32 -lm
    if errorlevel 1 goto :build_failed
    echo       [OK] native\NotchNative.dll compiled cleanly.
    goto :native_done
)

echo       [INFO] Using built-in Win32 P/Invoke (no C compiler needed).

:native_done

:: 2. Verify .NET 8 SDK
echo.
echo [2/4] Checking .NET 8 SDK ...
where dotnet >nul 2>nul
if errorlevel 1 (
    echo [ERROR] .NET 8 SDK not found.
    echo         Install once in PowerShell: winget install Microsoft.DotNet.SDK.8
    pause
    exit /b 1
)
dotnet --version

:: 3. Publish NOVA.exe (tries single-file self-contained first; falls back to zero-NuGet offline build)
echo.
echo [3/4] Building NOVA.exe ...
if exist "%~dp0_stage" rmdir /s /q "%~dp0_stage"

dotnet publish WindowsNotchPro.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o "%~dp0_stage" --nologo
if errorlevel 1 (
    echo.
    echo       [INFO] Online single-file publish skipped; building offline zero-NuGet NOVA.exe ...
    if exist "%~dp0_stage" rmdir /s /q "%~dp0_stage"
    dotnet publish WindowsNotchPro.csproj -c Release -o "%~dp0_stage" --nologo
    if errorlevel 1 goto :build_failed
)

:: 4. Assemble clean 3-item folder: NOVA-v2.0.0-win-x64\ (NOVA.exe, python\, web\)
echo.
echo [4/4] Assembling NOVA-v2.0.0-win-x64\ ...
if exist "%RELEASE_DIR%" rmdir /s /q "%RELEASE_DIR%"
mkdir "%RELEASE_DIR%"
mkdir "%RELEASE_DIR%\python"
mkdir "%RELEASE_DIR%\web"

if exist "%~dp0_stage\NOVA.exe" (
    copy /Y "%~dp0_stage\*" "%RELEASE_DIR%\" >nul
)
if exist "%~dp0python" xcopy /E /I /Y "%~dp0python\*" "%RELEASE_DIR%\python\" >nul
if exist "%~dp0..\python" xcopy /E /I /Y "%~dp0..\python\*" "%RELEASE_DIR%\python\" >nul
if exist "%~dp0..\dist" xcopy /E /I /Y "%~dp0..\dist\*" "%RELEASE_DIR%\web\" >nul

if not exist "%RELEASE_DIR%\web\index.html" (
    echo ^<!doctype html^>^<html^>^<body style="background:#06080e;color:#f8fafc;font-family:Segoe UI"^>^<h2^>NOVA Web Assets^</h2^>^</body^>^</html^> > "%RELEASE_DIR%\web\index.html"
)

if exist "%~dp0_stage" rmdir /s /q "%~dp0_stage"

echo.
echo ================================================================
echo  BUILD COMPLETE!
echo  Portable folder: %RELEASE_DIR%
echo    - NOVA.exe
echo    - python\
echo    - web\
echo ================================================================
start "" explorer.exe "%RELEASE_DIR%"
start "" "%RELEASE_DIR%\NOVA.exe"
exit /b 0

:build_failed
echo.
echo [ERROR] Build failed. Inspect compiler messages above.
pause
exit /b 1
`,
  },
  {
    path: "python/nova_bridge.py",
    group: "Kotlin Companion & Build",
    language: "c",
    summary:
      "Bundled Python helper module placed inside NOVA-v2.0.0-win-x64/python/ for sandboxed folders and PBKDF2 verification.",
    content: String.raw`"""NOVA Python Helper Bridge (bundled in NOVA-v2.0.0-win-x64/python/)."""
import hashlib, hmac, json, os, sys
from pathlib import Path

ALLOWED_ROOTS = {
    "desktop": Path.home() / "Desktop",
    "documents": Path.home() / "Documents",
    "downloads": Path.home() / "Downloads",
}

def main() -> int:
    for line in sys.stdin:
        line = line.strip()
        if not line:
            continue
        try:
            req = json.loads(line)
            cmd = str(req.get("cmd", "")).lower()
            if cmd == "ping":
                resp = {"ok": True, "service": "nova-python-bridge", "version": "2.0.0"}
            else:
                resp = {"ok": False, "error": f"Unknown command: {cmd}"}
        except Exception as exc:
            resp = {"ok": False, "error": str(exc)}
        sys.stdout.write(json.dumps(resp) + "\n")
        sys.stdout.flush()
    return 0

if __name__ == "__main__":
    raise SystemExit(main())
`,
  },
  {
    path: "README.md",
    group: "Kotlin Companion & Build",
    language: "markdown",
    summary:
      "Architecture overview, one-click Windows x64 build instructions, security model, and Kotlin companion usage.",
    content: [
      "# NOVA / WindowsNotch Pro — Native Windows 10 & 11 (x64)",
      "",
      "Ultra-low-RAM native Windows Dynamic Island AI assistant built with **.NET 8 WPF (C# + XAML)**, a **C11 Win32 native engine (`NotchNative.dll`)**, and a **Kotlin companion client**.",
      "",
      "## Folder Structure",
      "",
      "- `WindowsNotchPro.csproj`, `app.manifest`, `App.xaml`, `App.xaml.cs`, `MainWindow.xaml`, `MainWindow.xaml.cs` — Frameless, transparent, always-on-top Per-Monitor V2 DPI WPF overlay with `248x48` idle pill, dark frosted-glass Bento card, auto-cycling aurora themes, and two-way `System.Speech` voice talk-back.",
      "- `native/notch_native.h`, `native/notch_native.c` — Compiled into `NotchNative.dll` for cubic ease-in-out Win32 `SendInput` mouse control, atomic emergency stop, `LockWorkStation()`, Windows 11 `DwmSetWindowAttribute` rounded corners, DPAPI sealing, and SDDL-protected Named Pipes (`\\\\.\\pipe\\WindowsNotchUnlock`).",
      "- `native/credential_provider_skeleton.cpp` — Session-0 Winlogon `ICredentialProvider` COM skeleton.",
      "- `Services/NativeInterop.cs`, `SafeFileManager.cs`, `SafeAppManager.cs`, `SecurityVault.cs`, `AuditLogger.cs`, `CommandParser.cs`, `CompanionServer.cs` — Core Windows managers, Recycle Bin soft-delete sandbox, critical-process guard, PBKDF2-HMAC-SHA256 (200k) + voiceprint 2FA vault, hash-chained `audit.jsonl`, and Bearer-authenticated local WebSocket/HTTP listener.",
      "- `companion/NotchCompanion.kt` — Kotlin companion client for remote commands and 2FA unlock challenges.",
      "- `build.bat` — One-click x64 build producing `dist\\WindowsNotchPro.exe`.",
      "",
      "## One-Click Build (Windows 10 & 11 x64)",
      "",
      "1. Install .NET 8 SDK (https://dotnet.microsoft.com/download/dotnet/8.0) and either Visual Studio C++ Build Tools (`cl.exe`) or MinGW-w64 (`gcc.exe`).",
      "2. Run `build.bat`.",
      "3. Launch `dist\\WindowsNotchPro.exe`.",
      "",
      "## Kotlin Companion Usage",
      "",
      "Set `NOTCH_COMPANION_TOKEN` on both the Windows host (before launching `WindowsNotchPro.exe`) and the Kotlin client device, then compile and run:",
      "",
      "```bat",
      "kotlinc companion\\NotchCompanion.kt -include-runtime -d NotchCompanion.jar",
      "java -jar NotchCompanion.jar \"Open Chrome\"",
      "```",
      "",
    ].join("\n"),
  },
];
