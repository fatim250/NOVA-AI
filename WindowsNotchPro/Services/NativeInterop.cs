using System;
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
    public const int DwmCornerDoNotRound = 1;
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

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MonitorInfo lpmi);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out WinRect lpRect);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hwnd, StringBuilder lpClassName, int nMaxCount);

    public delegate void WinEventDelegate(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(
        uint eventMin,
        uint eventMax,
        IntPtr hmodWinEventProc,
        WinEventDelegate lpfnWinEventProc,
        uint idProcess,
        uint idThread,
        uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    [StructLayout(LayoutKind.Sequential)]
    public struct WinRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int cbSize;
        public WinRect rcMonitor;
        public WinRect rcWork;
        public uint dwFlags;
    }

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

    /// <summary>
    /// Ensures DWM never wraps an AllowsTransparency="True" layered capsule window in a
    /// dark rectangular backdrop or clips transparent shadow margins with a small OS corner radius.
    /// </summary>
    public static void DisableRoundedFrameAndBackdrop(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        SetWindowAccentBlur(hwnd, AccentDisabled, 0);
        try
        {
            int cornerPref = DwmCornerDoNotRound;
            DwmSetWindowAttribute(hwnd, 33, ref cornerPref, sizeof(int));
        }
        catch
        {
            // Ignored on Windows 10
        }
        if (Environment.OSVersion.Version.Build >= 22621)
        {
            try
            {
                int backdrop = BackdropNone;
                DwmSetWindowAttribute(hwnd, 38, ref backdrop, sizeof(int));
            }
            catch
            {
                // Ignored if DWM backdrop attribute is unsupported
            }
        }
    }

    public static WinRect GetWorkAreaForHwndPixels(IntPtr hwnd)
    {
        const uint monitorDefaultToNearest = 2;
        try
        {
            var mon = MonitorFromWindow(hwnd, monitorDefaultToNearest);
            if (mon != IntPtr.Zero)
            {
                var info = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
                if (GetMonitorInfoW(mon, ref info) && info.rcWork.Width > 0 && info.rcWork.Height > 0)
                {
                    return info.rcWork;
                }
            }
        }
        catch
        {
            // Fall through to zeroed rect; caller falls back to SystemParameters.WorkArea
        }
        return default;
    }

    public static bool SetWindowPosPixels(IntPtr hwnd, int x, int y, int width, int height, bool noActivate = true)
    {
        if (hwnd == IntPtr.Zero || width <= 0 || height <= 0) return false;
        const uint swpNoZOrder = 0x0004;
        const uint swpNoActivate = 0x0010;
        const uint swpNoOwnerZOrder = 0x0200;
        const uint swpNoSendChanging = 0x0400;
        uint flags = swpNoZOrder | swpNoOwnerZOrder | swpNoSendChanging | (noActivate ? swpNoActivate : 0);
        try
        {
            return SetWindowPos(hwnd, IntPtr.Zero, x, y, width, height, flags);
        }
        catch
        {
            return false;
        }
    }

    public static bool IsForegroundWindowMaximizedOrFullscreen(IntPtr selfHwnd)
    {
        try
        {
            var fg = GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == selfHwnd || IsIconic(fg)) return false;

            var cls = new StringBuilder(64);
            GetClassNameW(fg, cls, cls.Capacity);
            var className = cls.ToString();
            if (className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "MultitaskingViewFrame")
            {
                return false;
            }

            if (IsZoomed(fg)) return true;

            const uint monitorDefaultToNearest = 2;
            var mon = MonitorFromWindow(fg, monitorDefaultToNearest);
            if (mon == IntPtr.Zero) return false;
            var info = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfoW(mon, ref info) || !GetWindowRect(fg, out var rect)) return false;

            // Detect borderless fullscreen windows (video, games, fullscreen browsers)
            return rect.Left <= info.rcMonitor.Left + 2
                && rect.Top <= info.rcMonitor.Top + 2
                && rect.Right >= info.rcMonitor.Right - 2
                && rect.Bottom >= info.rcMonitor.Bottom - 2;
        }
        catch
        {
            return false;
        }
    }

    public static IntPtr RegisterForegroundEventHook(WinEventDelegate callback)
    {
        const uint eventSystemForeground = 0x0003;
        const uint eventObjectLocationChange = 0x800B;
        const uint winEventOutOfContext = 0x0000;
        const uint winEventSkipOwnProcess = 0x0002;
        try
        {
            return SetWinEventHook(
                eventSystemForeground,
                eventObjectLocationChange,
                IntPtr.Zero,
                callback,
                0,
                0,
                winEventOutOfContext | winEventSkipOwnProcess);
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    public static void UnregisterEventHook(IntPtr hook)
    {
        if (hook == IntPtr.Zero) return;
        try { UnhookWinEvent(hook); } catch { }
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
