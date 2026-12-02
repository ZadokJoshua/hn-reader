using Avalonia;
using Avalonia.Threading;
using HNReader.Avalonia.Services;
using System;
using System.Diagnostics;

namespace HNReader.Avalonia;

internal static class Program
{
    // Avalonia configuration, don't remove; also used by visual designer.
    [STAThread]
    public static void Main(string[] args)
    {
#if DEBUG
        Trace.Listeners.Add(new ConsoleTraceListener());
#endif
        // Already running (possibly just in the tray)? Bring that copy forward instead.
        using var instance = SingleInstance.TryAcquire();
        if (instance is null) return;

        instance.Listen(() => Dispatcher.UIThread.Post(() =>
            (Application.Current as App)?.ShowMainWindow()));

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .WithInterFont()
        .LogToTrace();
}
