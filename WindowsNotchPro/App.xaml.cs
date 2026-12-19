using System;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using WindowsNotchPro.Services;

namespace WindowsNotchPro;

public partial class App : Application
{
    private Mutex? _singleInstanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Enable GPU hardware-accelerated rendering with automatic software fallback on unsupported/RDP sessions
        RenderOptions.ProcessRenderMode = RenderMode.Default;

        bool createdNew;
        _singleInstanceMutex = new Mutex(true, Nova.Core.Migration.NovaUnifiedPaths.SingleInstanceMutexName, out createdNew);

        if (!createdNew)
        {
            MessageBox.Show(
                "NOVA is already running at the top of your desktop.",
                "NOVA",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            AuditLogger.Instance.Log("system", "unhandled_exception", "blocked", args.Exception.Message);
            NativeInterop.TriggerEmergencyStop();
            args.Handled = true;
        };

        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        NativeInterop.TriggerEmergencyStop();
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}
