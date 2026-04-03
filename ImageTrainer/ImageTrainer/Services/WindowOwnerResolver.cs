using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ImageTrainer.Services;

internal static class WindowOwnerResolver
{
    public static Window? Resolve()
    {
        var app = Application.Current;
        if (app is null)
        {
            return null;
        }

        var windows = app.Windows.OfType<Window>()
            .Where(window => window.IsVisible)
            .ToList();
        if (windows.Count == 0)
        {
            return app.MainWindow;
        }

        var foregroundHandle = GetForegroundWindow();
        if (foregroundHandle != IntPtr.Zero)
        {
            var foregroundOwner = windows.FirstOrDefault(window =>
            {
                var handle = new WindowInteropHelper(window).Handle;
                return handle != IntPtr.Zero && handle == foregroundHandle;
            });

            if (foregroundOwner is not null)
            {
                return foregroundOwner;
            }
        }

        return windows.FirstOrDefault(window => window.IsActive)
               ?? app.MainWindow
               ?? windows[0];
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
}

