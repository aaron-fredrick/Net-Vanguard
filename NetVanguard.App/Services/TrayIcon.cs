using System.ComponentModel;
using System.Runtime.InteropServices;

namespace NetVanguard.App.Services;

/// <param name="Text">The label, or null for a separator.</param>
/// <param name="Invoke">What the item does, or null to show it greyed out.</param>
public sealed record TrayMenuItem(string? Text, Action? Invoke = null, bool IsDefault = false);

/// <summary>
/// A notification-area icon built directly on the Windows API, because WinUI has none.
/// Create and use it on the UI thread, whose message loop delivers its events.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    public const string WindowClassName = "NetVanguard.TrayIcon";

    /// <summary>The registered window message that raises <see cref="OpenRequested"/>.</summary>
    public const string OpenMessageName = "NetVanguard.OpenWindow";

    private const uint IconId = 1;
    private const uint CallbackMessage = 0x8000 + 1; // WM_APP + 1

    private readonly Func<IReadOnlyList<TrayMenuItem>> _buildMenu;
    private readonly WindowProcedure _windowProcedure; // Kept in a field so it is not garbage collected.
    private readonly uint _taskbarCreatedMessage;
    private readonly uint _openMessage;
    private readonly IntPtr _window;
    private readonly IntPtr _icon;
    private string _tooltip;

    public TrayIcon(string iconPath, string tooltip, Func<IReadOnlyList<TrayMenuItem>> buildMenu)
    {
        _buildMenu = buildMenu;
        _tooltip = tooltip;
        _windowProcedure = HandleMessage;

        var windowClass = new WindowClass
        {
            Size = Marshal.SizeOf<WindowClass>(),
            Procedure = _windowProcedure,
            Instance = GetModuleHandle(null),
            ClassName = WindowClassName
        };
        if (RegisterClassEx(ref windowClass) == 0) throw new Win32Exception();

        _taskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");
        _openMessage = RegisterWindowMessage(OpenMessageName);

        // A hidden top-level window: message-only windows do not receive the TaskbarCreated broadcast.
        _window = CreateWindowEx(0, WindowClassName, null, 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, windowClass.Instance, IntPtr.Zero);
        if (_window == IntPtr.Zero) throw new Win32Exception();

        // Explorer and a second launch are not elevated, so Windows would otherwise filter out their messages.
        ChangeWindowMessageFilterEx(_window, _openMessage, 1, IntPtr.Zero);
        ChangeWindowMessageFilterEx(_window, _taskbarCreatedMessage, 1, IntPtr.Zero);
        ChangeWindowMessageFilterEx(_window, CallbackMessage, 1, IntPtr.Zero);

        const int smallIconWidth = 49, smallIconHeight = 50;
        uint dpi = GetDpiForSystem();
        _icon = LoadImage(IntPtr.Zero, iconPath, 1, GetSystemMetricsForDpi(smallIconWidth, dpi), GetSystemMetricsForDpi(smallIconHeight, dpi), 0x10);
        if (_icon == IntPtr.Zero) throw new Win32Exception();

        AddToTaskbar();
    }

    public event EventHandler? OpenRequested;
    public event EventHandler? NotificationClicked;

    public void SetTooltip(string tooltip)
    {
        _tooltip = tooltip;
        var data = CreateData();
        ShellNotifyIcon(NotifyModify, ref data);
    }

    public void ShowNotification(string title, string text, bool isWarning)
    {
        var data = CreateData();
        data.Flags |= NotifyFlagInfo;
        data.InfoTitle = title;
        data.Info = text;
        data.InfoFlags = isWarning ? 2u : 1u;
        ShellNotifyIcon(NotifyModify, ref data);
    }

    public void Dispose()
    {
        var data = CreateData();
        ShellNotifyIcon(NotifyDelete, ref data);
        DestroyWindow(_window);
        DestroyIcon(_icon);
    }

    private void AddToTaskbar()
    {
        var data = CreateData();
        ShellNotifyIcon(NotifyAdd, ref data);
        data.Version = 4;
        ShellNotifyIcon(NotifySetVersion, ref data);
    }

    private NotifyIconData CreateData() => new()
    {
        Size = Marshal.SizeOf<NotifyIconData>(),
        Window = _window,
        Id = IconId,
        Flags = NotifyFlagMessage | NotifyFlagIcon | NotifyFlagTip | NotifyFlagShowTip,
        CallbackMessage = CallbackMessage,
        Icon = _icon,
        Tip = _tooltip,
        Info = string.Empty,
        InfoTitle = string.Empty
    };

    private IntPtr HandleMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == _taskbarCreatedMessage)
        {
            // Explorer restarted and forgot every icon.
            AddToTaskbar();
            return IntPtr.Zero;
        }

        if (message == _openMessage)
        {
            OpenRequested?.Invoke(this, EventArgs.Empty);
            return IntPtr.Zero;
        }

        if (message != CallbackMessage) return DefWindowProc(window, message, wParam, lParam);

        switch ((uint)(lParam.ToInt64() & 0xFFFF))
        {
            case 0x400: // NIN_SELECT
            case 0x401: // NIN_KEYSELECT
                OpenRequested?.Invoke(this, EventArgs.Empty);
                break;
            case 0x405: // NIN_BALLOONUSERCLICK
                NotificationClicked?.Invoke(this, EventArgs.Empty);
                break;
            case 0x007B: // WM_CONTEXTMENU
                long position = wParam.ToInt64();
                ShowMenu((short)(position & 0xFFFF), (short)((position >> 16) & 0xFFFF));
                break;
        }
        return IntPtr.Zero;
    }

    private void ShowMenu(int x, int y)
    {
        var items = _buildMenu();
        var menu = CreatePopupMenu();
        try
        {
            for (int i = 0; i < items.Count; i++)
            {
                const uint disabled = 0x1, separator = 0x800;
                uint flags = items[i].Text == null ? separator : items[i].Invoke == null ? disabled : 0;
                AppendMenu(menu, flags, (UIntPtr)(i + 1), items[i].Text);
                if (items[i].IsDefault) SetMenuDefaultItem(menu, (uint)i, 1);
            }

            // Windows only closes the menu on an outside click if this window is in the foreground.
            SetForegroundWindow(_window);
            const uint returnCommand = 0x100, rightButton = 0x2;
            int selected = TrackPopupMenuEx(menu, returnCommand | rightButton, x, y, _window, IntPtr.Zero);
            PostMessage(_window, 0, IntPtr.Zero, IntPtr.Zero);

            if (selected > 0) items[selected - 1].Invoke?.Invoke();
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    private const uint NotifyAdd = 0, NotifyModify = 1, NotifyDelete = 2, NotifySetVersion = 4;
    private const uint NotifyFlagMessage = 0x1, NotifyFlagIcon = 0x2, NotifyFlagTip = 0x4, NotifyFlagInfo = 0x10, NotifyFlagShowTip = 0x80;

    private delegate IntPtr WindowProcedure(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
        public int Size;
        public uint Style;
        public WindowProcedure Procedure;
        public int ClassExtra;
        public int WindowExtra;
        public IntPtr Instance;
        public IntPtr Icon;
        public IntPtr Cursor;
        public IntPtr Background;
        public string? MenuName;
        public string ClassName;
        public IntPtr SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public int Size;
        public IntPtr Window;
        public uint Id;
        public uint Flags;
        public uint CallbackMessage;
        public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State;
        public uint StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid ItemGuid;
        public IntPtr BalloonIcon;
    }

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode)]
    private static extern bool ShellNotifyIcon(uint message, ref NotifyIconData data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? moduleName);
    [DllImport("user32.dll", EntryPoint = "RegisterClassExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WindowClass windowClass);
    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(uint extendedStyle, string className, string? title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);
    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
    private static extern IntPtr DefWindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")]
    private static extern bool ChangeWindowMessageFilterEx(IntPtr window, uint message, uint action, IntPtr result);
    [DllImport("user32.dll", EntryPoint = "LoadImageW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadImage(IntPtr instance, string name, uint type, int width, int height, uint flags);
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();
    [DllImport("user32.dll")]
    private static extern int GetSystemMetricsForDpi(int metric, uint dpi);
    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll", EntryPoint = "AppendMenuW", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenu(IntPtr menu, uint flags, UIntPtr id, string? text);
    [DllImport("user32.dll")]
    private static extern bool SetMenuDefaultItem(IntPtr menu, uint item, uint byPosition);
    [DllImport("user32.dll")]
    private static extern int TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr window, IntPtr parameters);
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
}
