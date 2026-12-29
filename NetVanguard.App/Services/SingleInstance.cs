using System.Runtime.InteropServices;

namespace NetVanguard.App.Services;

/// <summary>
/// Lets a second launch bring the running app forward instead of opening another copy.
/// </summary>
public static class SingleInstance
{
    /// <summary>Returns false when no other copy is running.</summary>
    public static bool TryShowRunningApp()
    {
        var trayWindow = FindWindow(TrayIcon.WindowClassName, null);
        if (trayWindow == IntPtr.Zero) return false;

        // Windows only lets the running copy come forward if this one, which the user just opened, allows it.
        GetWindowThreadProcessId(trayWindow, out uint processId);
        AllowSetForegroundWindow(processId);
        return PostMessage(trayWindow, RegisterWindowMessage(TrayIcon.OpenMessageName), IntPtr.Zero, IntPtr.Zero);
    }

    [DllImport("user32.dll", EntryPoint = "FindWindowW", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? title);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint processId);
    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
}
