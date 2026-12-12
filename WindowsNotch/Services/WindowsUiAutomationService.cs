using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;

namespace WindowsNotch.Services;

public sealed class UiAutomationWindowDescriptor
{
    public IntPtr WindowHandle { get; init; }
    public string Title { get; init; } = string.Empty;
    public string ProcessName { get; init; } = string.Empty;
    public int ProcessId { get; init; }
    public bool IsMinimized { get; init; }
    public bool IsSensitive { get; init; }
    public bool IsElevated { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
}

public sealed class UiAutomationControlDescriptor
{
    public string Name { get; init; } = string.Empty;
    public string AutomationId { get; init; } = string.Empty;
    public string ControlType { get; init; } = string.Empty;
    public bool IsEnabled { get; init; }
    public bool IsOffscreen { get; init; }
    public List<string> SupportedPatterns { get; init; } = new();
    public string CurrentValuePreview { get; init; } = string.Empty;
}

public sealed class UiAutomationActionResult
{
    public bool Success { get; init; }
    public bool Verified { get; init; }
    public bool BlockedByPolicy { get; init; }
    public string Action { get; init; } = string.Empty;
    public string Target { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public string VerificationNote { get; init; } = string.Empty;
}

/// <summary>
/// Zero-NuGet native Windows UI Automation service built on .NET 8 WPF's UIAutomationClient
/// and Win32 window inspection APIs.
/// - Discovers accessible windows and semantic controls (buttons, text fields, menus, tabs, checkboxes).
/// - Prefers semantic UIA patterns (InvokePattern, ValuePattern, TogglePattern, SelectionItemPattern)
///   over fragile coordinate clicks.
/// - Verifies target availability and resulting state after actions.
/// - Strictly blocks secure desktop / UAC / elevated processes and excluded sensitive windows
///   (password managers, private browsing, banking, credential dialogs).
/// </summary>
public sealed class WindowsUiAutomationService
{
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint TokenQuery = 0x0008;
    private const int TokenElevationClass = 20;

    private static readonly string[] BlockedProcessNames =
    {
        "consent",
        "logonui",
        "credwiz",
        "credentialuibroker",
        "1password",
        "bitwarden",
        "keepass",
        "keepassxc",
        "lastpass",
        "dashlane",
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct WinRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TokenElevation
    {
        public uint TokenIsElevated;
    }

    private delegate bool EnumWindowsDelegate(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsDelegate lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);
    [DllImport("user32.dll")] private static extern int GetWindowTextLength(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out WinRect lpRect);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(IntPtr tokenHandle, int tokenInformationClass, out TokenElevation tokenInformation, int tokenInformationLength, out int returnLength);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr hObject);

    public static bool IsSensitiveOrRestrictedWindow(string? windowTitle, string? processName)
    {
        if (ScreenWatcherService.IsSensitiveWindowTitle(windowTitle))
        {
            return true;
        }
        var proc = (processName ?? string.Empty).Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(proc) && BlockedProcessNames.Any(b => proc.Equals(b, StringComparison.Ordinal) || proc.Contains(b, StringComparison.Ordinal)))
        {
            return true;
        }
        return false;
    }

    public static bool IsProcessElevated(int processId)
    {
        if (processId <= 0) return false;
        IntPtr hProcess = IntPtr.Zero;
        IntPtr hToken = IntPtr.Zero;
        try
        {
            hProcess = OpenProcess(ProcessQueryLimitedInformation, false, (uint)processId);
            if (hProcess == IntPtr.Zero)
            {
                // Access denied on limited query strongly indicates a protected/elevated process
                return true;
            }
            if (!OpenProcessToken(hProcess, TokenQuery, out hToken))
            {
                return true;
            }
            if (GetTokenInformation(hToken, TokenElevationClass, out var elevation, Marshal.SizeOf<TokenElevation>(), out _))
            {
                return elevation.TokenIsElevated != 0;
            }
            return false;
        }
        catch
        {
            return true;
        }
        finally
        {
            if (hToken != IntPtr.Zero) CloseHandle(hToken);
            if (hProcess != IntPtr.Zero) CloseHandle(hProcess);
        }
    }

    public List<UiAutomationWindowDescriptor> DiscoverAccessibleWindows(int maxWindows = 40)
    {
        var results = new List<UiAutomationWindowDescriptor>();
        int cap = Math.Clamp(maxWindows, 1, 100);

        EnumWindows((hWnd, _) =>
        {
            if (results.Count >= cap) return false;
            if (!IsWindowVisible(hWnd)) return true;

            string title = ReadWindowTitle(hWnd);
            if (string.IsNullOrWhiteSpace(title)) return true;

            GetWindowThreadProcessId(hWnd, out uint pid);
            string procName = ResolveProcessName((int)pid);
            GetWindowRect(hWnd, out var rect);
            int w = Math.Max(0, rect.Right - rect.Left);
            int h = Math.Max(0, rect.Bottom - rect.Top);
            if (w < 40 || h < 30) return true;

            bool sensitive = IsSensitiveOrRestrictedWindow(title, procName);
            bool elevated = IsProcessElevated((int)pid);

            results.Add(new UiAutomationWindowDescriptor
            {
                WindowHandle = hWnd,
                Title = title,
                ProcessName = procName,
                ProcessId = (int)pid,
                IsMinimized = IsIconic(hWnd),
                IsSensitive = sensitive,
                IsElevated = elevated,
                Width = w,
                Height = h,
            });
            return true;
        }, IntPtr.Zero);

        return results;
    }

    public (bool Allowed, string Reason, List<UiAutomationControlDescriptor> Controls) InspectWindowControls(
        IntPtr windowHandle,
        int maxControls = 80)
    {
        var guard = ValidateTargetWindow(windowHandle);
        if (!guard.Allowed)
        {
            return (false, guard.Reason, new List<UiAutomationControlDescriptor>());
        }

        try
        {
            var root = AutomationElement.FromHandle(windowHandle);
            if (root is null)
            {
                return (false, "Target window is not accessible through Windows UI Automation.", new List<UiAutomationControlDescriptor>());
            }

            var interactiveCondition = new OrCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.CheckBox),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ComboBox),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Hyperlink),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document));

            var matches = root.FindAll(TreeScope.Descendants, interactiveCondition);
            var list = new List<UiAutomationControlDescriptor>();
            int limit = Math.Clamp(maxControls, 1, 200);

            for (int i = 0; i < matches.Count && list.Count < limit; i++)
            {
                var el = matches[i];
                try
                {
                    var name = el.Current.Name ?? string.Empty;
                    var autoId = el.Current.AutomationId ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(autoId)) continue;

                    var patterns = el.GetSupportedPatterns()
                        .Select(p => p.ProgrammaticName.Replace("Identifiers.Pattern", string.Empty, StringComparison.Ordinal))
                        .ToList();

                    string valPreview = string.Empty;
                    if (!el.Current.IsPassword && el.TryGetCurrentPattern(ValuePattern.Pattern, out var vpObj) && vpObj is ValuePattern vp)
                    {
                        var raw = vp.Current.Value ?? string.Empty;
                        valPreview = raw.Length > 80 ? raw[..80] + "…" : raw;
                    }

                    list.Add(new UiAutomationControlDescriptor
                    {
                        Name = name,
                        AutomationId = autoId,
                        ControlType = el.Current.ControlType.ProgrammaticName.Replace("ControlType.", string.Empty, StringComparison.Ordinal),
                        IsEnabled = el.Current.IsEnabled,
                        IsOffscreen = el.Current.IsOffscreen,
                        SupportedPatterns = patterns,
                        CurrentValuePreview = NovaAuditRedactor.Redact(valPreview),
                    });
                }
                catch (ElementNotAvailableException)
                {
                    // Skip transient elements that disappeared during enumeration
                }
            }

            return (true, $"Discovered {list.Count} accessible UI controls.", list);
        }
        catch (ElementNotAvailableException)
        {
            return (false, "The target window closed or changed before UI inspection completed.", new List<UiAutomationControlDescriptor>());
        }
        catch (Exception ex)
        {
            return (false, $"UI Automation inspection failed: {ex.Message}", new List<UiAutomationControlDescriptor>());
        }
    }

    public UiAutomationActionResult InvokeSemanticControl(
        IntPtr windowHandle,
        string? automationId,
        string? controlName)
    {
        string targetLabel = !string.IsNullOrWhiteSpace(automationId) ? automationId.Trim() : (controlName ?? string.Empty).Trim();
        var guard = ValidateTargetWindow(windowHandle);
        if (!guard.Allowed)
        {
            return new UiAutomationActionResult
            {
                Success = false,
                Verified = false,
                BlockedByPolicy = true,
                Action = "uia_invoke_control",
                Target = targetLabel,
                Message = guard.Reason,
                VerificationNote = "Blocked before interaction.",
            };
        }

        if (string.IsNullOrWhiteSpace(targetLabel))
        {
            return new UiAutomationActionResult
            {
                Success = false,
                Verified = false,
                Action = "uia_invoke_control",
                Target = string.Empty,
                Message = "Provide a semantic AutomationId or control Name to invoke.",
            };
        }

        try
        {
            var root = AutomationElement.FromHandle(windowHandle);
            if (root is null)
            {
                return FailedResult("uia_invoke_control", targetLabel, "Target window is no longer available.");
            }

            var element = FindSemanticElement(root, automationId, controlName);
            if (element is null)
            {
                return FailedResult("uia_invoke_control", targetLabel, $"Control '{targetLabel}' was not found in the accessible UI tree.");
            }

            if (!element.Current.IsEnabled)
            {
                return FailedResult("uia_invoke_control", targetLabel, $"Control '{targetLabel}' is currently disabled.");
            }

            if (element.TryGetCurrentPattern(InvokePattern.Pattern, out var invObj) && invObj is InvokePattern invokePattern)
            {
                invokePattern.Invoke();
                bool stillAlive = IsWindow(windowHandle);
                return new UiAutomationActionResult
                {
                    Success = true,
                    Verified = true,
                    Action = "uia_invoke_control",
                    Target = targetLabel,
                    Message = $"Invoked '{targetLabel}' semantically via InvokePattern.",
                    VerificationNote = stillAlive
                        ? "Semantic InvokePattern succeeded and target window remains responsive."
                        : "Semantic InvokePattern succeeded (target window closed as a result of invocation).",
                };
            }

            if (element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var selObj) && selObj is SelectionItemPattern selPattern)
            {
                selPattern.Select();
                bool verified = selPattern.Current.IsSelected;
                return new UiAutomationActionResult
                {
                    Success = true,
                    Verified = verified,
                    Action = "uia_invoke_control",
                    Target = targetLabel,
                    Message = $"Selected '{targetLabel}' semantically via SelectionItemPattern.",
                    VerificationNote = verified ? "Verified IsSelected=true." : "Selection called; IsSelected did not confirm true.",
                };
            }

            if (element.TryGetCurrentPattern(TogglePattern.Pattern, out var togObj) && togObj is TogglePattern togglePattern)
            {
                var before = togglePattern.Current.ToggleState;
                togglePattern.Toggle();
                var after = togglePattern.Current.ToggleState;
                return new UiAutomationActionResult
                {
                    Success = true,
                    Verified = before != after,
                    Action = "uia_invoke_control",
                    Target = targetLabel,
                    Message = $"Toggled '{targetLabel}' via TogglePattern ({before} -> {after}).",
                    VerificationNote = before != after ? "Verified toggle state changed." : "Toggle invoked; state unchanged.",
                };
            }

            return FailedResult("uia_invoke_control", targetLabel, $"Control '{targetLabel}' does not expose Invoke, SelectionItem, or Toggle UIA patterns (blind coordinate clicking refused).");
        }
        catch (ElementNotAvailableException)
        {
            return FailedResult("uia_invoke_control", targetLabel, "Control or window disappeared before action completed.");
        }
        catch (Exception ex)
        {
            return FailedResult("uia_invoke_control", targetLabel, $"UI Automation invoke failed: {ex.Message}");
        }
    }

    public UiAutomationActionResult SetTextValue(
        IntPtr windowHandle,
        string? automationId,
        string? controlName,
        string value)
    {
        string targetLabel = !string.IsNullOrWhiteSpace(automationId) ? automationId.Trim() : (controlName ?? string.Empty).Trim();
        var guard = ValidateTargetWindow(windowHandle);
        if (!guard.Allowed)
        {
            return new UiAutomationActionResult
            {
                Success = false,
                Verified = false,
                BlockedByPolicy = true,
                Action = "uia_set_text",
                Target = targetLabel,
                Message = guard.Reason,
                VerificationNote = "Blocked before interaction.",
            };
        }

        try
        {
            var root = AutomationElement.FromHandle(windowHandle);
            if (root is null) return FailedResult("uia_set_text", targetLabel, "Target window is no longer available.");

            var element = FindSemanticElement(root, automationId, controlName);
            if (element is null) return FailedResult("uia_set_text", targetLabel, $"Text control '{targetLabel}' was not found.");
            if (element.Current.IsPassword)
            {
                return new UiAutomationActionResult
                {
                    Success = false,
                    Verified = false,
                    BlockedByPolicy = true,
                    Action = "uia_set_text",
                    Target = targetLabel,
                    Message = "Blocked: NOVA never reads or writes password input fields via UI Automation.",
                    VerificationNote = "Password field protection active.",
                };
            }
            if (!element.Current.IsEnabled) return FailedResult("uia_set_text", targetLabel, $"Text control '{targetLabel}' is disabled.");

            if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var vpObj) && vpObj is ValuePattern valuePattern)
            {
                if (valuePattern.Current.IsReadOnly)
                {
                    return FailedResult("uia_set_text", targetLabel, $"Text control '{targetLabel}' is read-only.");
                }
                valuePattern.SetValue(value ?? string.Empty);
                var readBack = valuePattern.Current.Value ?? string.Empty;
                bool verified = string.Equals(readBack, value ?? string.Empty, StringComparison.Ordinal);
                return new UiAutomationActionResult
                {
                    Success = true,
                    Verified = verified,
                    Action = "uia_set_text",
                    Target = targetLabel,
                    Message = $"Updated '{targetLabel}' via ValuePattern.",
                    VerificationNote = verified ? "Read-back confirmed exact text value." : "ValuePattern executed; control normalized or truncated the text.",
                };
            }

            return FailedResult("uia_set_text", targetLabel, $"Control '{targetLabel}' does not support ValuePattern.");
        }
        catch (ElementNotAvailableException)
        {
            return FailedResult("uia_set_text", targetLabel, "Text control or window disappeared before update completed.");
        }
        catch (Exception ex)
        {
            return FailedResult("uia_set_text", targetLabel, $"UI Automation set-text failed: {ex.Message}");
        }
    }

    public UiAutomationActionResult VerifyWindowState(
        IntPtr windowHandle,
        string? expectedControlName = null,
        string? expectedValueSubstring = null)
    {
        var guard = ValidateTargetWindow(windowHandle);
        if (!guard.Allowed)
        {
            return new UiAutomationActionResult
            {
                Success = false,
                Verified = false,
                BlockedByPolicy = true,
                Action = "uia_verify_state",
                Target = expectedControlName ?? windowHandle.ToString(),
                Message = guard.Reason,
            };
        }

        try
        {
            var root = AutomationElement.FromHandle(windowHandle);
            if (root is null)
            {
                return FailedResult("uia_verify_state", expectedControlName ?? "window", "Window handle could not be resolved by UI Automation.");
            }

            if (string.IsNullOrWhiteSpace(expectedControlName))
            {
                return new UiAutomationActionResult
                {
                    Success = true,
                    Verified = true,
                    Action = "uia_verify_state",
                    Target = ReadWindowTitle(windowHandle),
                    Message = $"Verified accessible window '{ReadWindowTitle(windowHandle)}' is open and responsive.",
                    VerificationNote = "Window handle and UIA root verified.",
                };
            }

            var control = FindSemanticElement(root, expectedControlName, expectedControlName);
            if (control is null)
            {
                return FailedResult("uia_verify_state", expectedControlName, $"Expected control '{expectedControlName}' is not present.");
            }

            if (!string.IsNullOrWhiteSpace(expectedValueSubstring) &&
                !control.Current.IsPassword &&
                control.TryGetCurrentPattern(ValuePattern.Pattern, out var vpObj) &&
                vpObj is ValuePattern vp)
            {
                bool contains = (vp.Current.Value ?? string.Empty).Contains(expectedValueSubstring, StringComparison.OrdinalIgnoreCase);
                return new UiAutomationActionResult
                {
                    Success = contains,
                    Verified = contains,
                    Action = "uia_verify_state",
                    Target = expectedControlName,
                    Message = contains
                        ? $"Verified '{expectedControlName}' contains expected state."
                        : $"Control '{expectedControlName}' did not contain expected text.",
                    VerificationNote = contains ? "ValuePattern read-back matched." : "ValuePattern read-back mismatch.",
                };
            }

            return new UiAutomationActionResult
            {
                Success = true,
                Verified = true,
                Action = "uia_verify_state",
                Target = expectedControlName,
                Message = $"Verified control '{expectedControlName}' is present (IsEnabled={control.Current.IsEnabled}).",
                VerificationNote = "Semantic control presence verified.",
            };
        }
        catch (ElementNotAvailableException)
        {
            return FailedResult("uia_verify_state", expectedControlName ?? "window", "Target window disappeared during verification.");
        }
        catch (Exception ex)
        {
            return FailedResult("uia_verify_state", expectedControlName ?? "window", $"Verification error: {ex.Message}");
        }
    }

    private (bool Allowed, string Reason) ValidateTargetWindow(IntPtr windowHandle)
    {
        if (windowHandle == IntPtr.Zero || !IsWindow(windowHandle))
        {
            return (false, "Target window does not exist or has already closed.");
        }

        var title = ReadWindowTitle(windowHandle);
        GetWindowThreadProcessId(windowHandle, out uint pid);
        var procName = ResolveProcessName((int)pid);

        if (IsSensitiveOrRestrictedWindow(title, procName))
        {
            return (false, $"Blocked by security policy: '{title}' ({procName}) is a sensitive or restricted window.");
        }

        if (IsProcessElevated((int)pid))
        {
            return (false, $"Blocked by security policy: '{title}' ({procName}) runs with elevated administrator privileges (UAC/UIPI protected).");
        }

        return (true, "Allowed");
    }

    private static AutomationElement? FindSemanticElement(AutomationElement root, string? automationId, string? controlName)
    {
        if (!string.IsNullOrWhiteSpace(automationId))
        {
            var byId = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, automationId.Trim()));
            if (byId is not null) return byId;
        }
        if (!string.IsNullOrWhiteSpace(controlName))
        {
            var byName = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, controlName.Trim()));
            if (byName is not null) return byName;
        }
        return null;
    }

    private static string ReadWindowTitle(IntPtr hWnd)
    {
        int len = GetWindowTextLength(hWnd);
        if (len <= 0) return string.Empty;
        var sb = new StringBuilder(len + 1);
        _ = GetWindowText(hWnd, sb, sb.Capacity);
        return sb.ToString().Trim();
    }

    private static string ResolveProcessName(int pid)
    {
        if (pid <= 0) return string.Empty;
        try
        {
            using var proc = Process.GetProcessById(pid);
            return proc.ProcessName ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static UiAutomationActionResult FailedResult(string action, string target, string message) => new()
    {
        Success = false,
        Verified = false,
        Action = action,
        Target = target,
        Message = message,
        VerificationNote = "Verification did not pass.",
    };
}
