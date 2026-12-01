using System;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace WindowsNotch;

/// <summary>
/// Single-instance WPF entry point with GPU hardware acceleration (Release 1.20.1).
/// Supports --design-qa and --smoke-test CLI arguments.
/// </summary>
public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Global\WindowsNotch_SingleInstance_v1";
    private Mutex? _instanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Release 1.20.1: Enforce hardware-accelerated WPF composition pipeline
        RenderOptions.ProcessRenderMode = RenderMode.Default;

        var isAutomationRun = Array.Exists(e.Args, a =>
            a.Equals("--design-qa", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("--smoke-test", StringComparison.OrdinalIgnoreCase));

        if (!isAutomationRun)
        {
            _instanceMutex = new Mutex(true, SingleInstanceMutexName, out var createdNew);
            if (!createdNew)
            {
                // Single-instance guard: exit quietly when another instance is active
                Shutdown(0);
                return;
            }
        }

        base.OnStartup(e);

        var mainWindow = new MainWindow(e.Args);
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _instanceMutex?.ReleaseMutex();
            _instanceMutex?.Dispose();
        }
        catch
        {
            // Safe cleanup on shutdown
        }
        base.OnExit(e);
    }
}
