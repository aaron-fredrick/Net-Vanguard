using Microsoft.Extensions.Logging;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Navigation;
using NetVanguard.App.Services;
using NetVanguard.Core.Logging;
using NetVanguard.Core.Storage;
using System.Diagnostics;
using System.Security.Principal;
using System.IO;

namespace NetVanguard.App
{
    /// <summary>
    /// Provides application-specific behavior to supplement the default Application class.
    /// </summary>
    public partial class App : Application
    {
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Auto)]
        public static extern int MessageBox(IntPtr hWnd, String text, String caption, uint type);

        public new static App Current => (App)Application.Current;
        public Window? MainWindow { get; private set; }
        public BackgroundServiceController BackgroundService { get; private set; } = null!;

        private readonly ILoggerFactory _loggerFactory = LoggerFactory.Create(logging => logging
            .AddOtlpFile(new OtlpFileLoggerOptions { FileName = "app", ServiceName = "net-vanguard-app" }));
        private readonly ILogger<App> _logger;
        private TrayIcon? _trayIcon;
        private bool _isQuitting;
        
        public static NetVanguard.App.Services.SettingsService AppSettings { get; } = new NetVanguard.App.Services.SettingsService();

        /// <summary>
        /// Initializes the singleton application object.  This is the first line of authored code
        /// executed, and as such is the logical equivalent of main() or WinMain().
        /// </summary>
        public App()
        {
            _logger = _loggerFactory.CreateLogger<App>();
            this.InitializeComponent();
            this.UnhandledException += OnUnhandledException;
        }

        private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            string errorDetails = $"Unhandled Exception: {e.Message}\n\nStack Trace:\n{e.Exception?.StackTrace}";
            _logger.LogCritical(e.Exception, "The app is closing because of an unhandled error.");
            _loggerFactory.Dispose();
            
            // Show a native Win32 message box as a last resort
            // MB_ICONERROR = 0x00000010L, MB_OK = 0x00000000L
            MessageBox(IntPtr.Zero, errorDetails, "Net-Vanguard Critical Error", 0x10);
            
            // e.Handled = true; // Let it crash so we don't end up in an invalid state, but we've shown the error
        }

        /// <summary>
        /// Invoked when the application is launched normally by the end user.  Other entry points
        /// will be used such as when the application is launched to open a specific file.
        /// </summary>
        /// <param name="e">Details about the launch request and process.</param>
        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            if (SingleInstance.TryShowRunningApp())
            {
                Exit();
                return;
            }

            if (!IsRunAsAdmin())
            {
                Elevate();
                return;
            }

            BackgroundService = new BackgroundServiceController(
                new CommandClientService(), _loggerFactory.CreateLogger<BackgroundServiceController>(), Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread());

            MainWindow = new Window();

            if (MainWindow.Content is not Frame rootFrame)
            {
                rootFrame = new Frame();
                rootFrame.NavigationFailed += OnNavigationFailed;
                MainWindow.Content = rootFrame;
            }

            // Apply persistent user theme
            rootFrame.RequestedTheme = AppSettings.Theme;
            AppSettings.ThemeChanged += (s, theme) =>
            {
                if (MainWindow?.Content is FrameworkElement fe)
                {
                    fe.RequestedTheme = theme;
                }
                ApplyTitleBarTheme(theme);
            };

            _ = rootFrame.Navigate(typeof(MainPage), e.Arguments);
            MainWindow.Title = "Net-Vanguard Dashboard";
            
            // Set App window size (WinUI 3 requires interop for this)
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(MainWindow!);
            var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
            var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(windowId);
            appWindow.Resize(GetInitialSize(hwnd, windowId));
            appWindow.SetIcon(IconPath);
            appWindow.Closing += OnWindowClosing;
            
            // Windows starts the app in the background when the user signs in.
            if (!Environment.GetCommandLineArgs().Contains(StartupTask.BackgroundArgument)) MainWindow!.Activate();
            
            // Modern Title Bar integration
            MainWindow.ExtendsContentIntoTitleBar = true;
            ApplyTitleBarTheme(AppSettings.Theme);

            CreateTrayIcon();
            _ = BackgroundService.StartAsync();
        }

        /// <summary>1100 by 800 at 100% display scaling, enlarged to match the scaling but never beyond the screen.</summary>
        private static Windows.Graphics.SizeInt32 GetInitialSize(IntPtr window, Microsoft.UI.WindowId windowId)
        {
            double scale = GetDpiForWindow(window) / 96.0;
            var screen = DisplayArea.GetFromWindowId(windowId, DisplayAreaFallback.Nearest).WorkArea;
            return new((int)Math.Min(1100 * scale, screen.Width), (int)Math.Min(800 * scale, screen.Height));
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr window);

        /// <summary>Keeps the minimize, maximize and close buttons visible in either theme.</summary>
        private void ApplyTitleBarTheme(ElementTheme theme) => MainWindow!.AppWindow.TitleBar.PreferredTheme = theme switch
        {
            ElementTheme.Light => TitleBarTheme.Light,
            ElementTheme.Dark => TitleBarTheme.Dark,
            _ => TitleBarTheme.UseDefaultAppMode
        };

        private static string IconPath => Path.Combine(AppContext.BaseDirectory, "Assets", "NetVanguard.ico");

        private void CreateTrayIcon()
        {
            _trayIcon = new TrayIcon(IconPath, DescribeService(), BuildTrayMenu);
            _trayIcon.OpenRequested += (_, _) => ShowMainWindow();
            _trayIcon.NotificationClicked += (_, _) => ShowMainWindow();

            BackgroundService.StateChanged += (_, _) => _trayIcon.SetTooltip(DescribeService());
            BackgroundService.StoppedUnexpectedly += (_, _) =>
            {
                // The banner in the window already says this when the window is open.
                if (!MainWindow!.AppWindow.IsVisible)
                    _trayIcon.ShowNotification("Net-Vanguard has stopped monitoring", "The background service isn't running. Click to open Net-Vanguard and restart it.", isWarning: true);
            };
        }

        private string DescribeService() => BackgroundService.State switch
        {
            BackgroundServiceState.Running => "Net-Vanguard: monitoring",
            BackgroundServiceState.Starting => "Net-Vanguard: starting",
            BackgroundServiceState.Stopping => "Net-Vanguard: stopping",
            _ => "Net-Vanguard: not monitoring"
        };

        private IReadOnlyList<TrayMenuItem> BuildTrayMenu()
        {
            var state = BackgroundService.State;
            bool isBusy = state is BackgroundServiceState.Starting or BackgroundServiceState.Stopping;
            bool isRunning = state == BackgroundServiceState.Running;

            return
            [
                new("Open Net-Vanguard", ShowMainWindow, IsDefault: true),
                new(null),
                new(DescribeService()),
                new(isRunning ? "Restart background service" : "Start background service",
                    isBusy ? null : () => _ = isRunning ? BackgroundService.RestartAsync() : BackgroundService.StartAsync()),
                new("Open logs folder", OpenLogsFolder),
                new(null),
                new("Quit Net-Vanguard", () => _ = QuitAsync())
            ];
        }

        private void OnWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
        {
            if (_isQuitting) return;
            args.Cancel = true;

            if (!AppSettings.KeepRunningInTray)
            {
                _ = QuitAsync();
                return;
            }

            sender.Hide();
            if (!AppSettings.HasSeenTrayNotice)
            {
                _trayIcon?.ShowNotification("Net-Vanguard is still running", "It keeps monitoring from the system tray. Right-click its icon to quit.", isWarning: false);
                AppSettings.HasSeenTrayNotice = true;
            }
        }

        private void ShowMainWindow()
        {
            var appWindow = MainWindow!.AppWindow;
            appWindow.Show();
            MainWindow.Activate();
            if (appWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
            SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(MainWindow));
        }

        public void OpenLogsFolder() => OpenFolder(DataFolder.Current.Logs);

        public void OpenDataFolder() => OpenFolder(DataFolder.Current.Root);

        private void OpenFolder(string path)
        {
            try
            {
                using var explorer = Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception)
            {
                _logger.LogError(ex, "Could not open {Folder}.", path);
            }
        }

        private async Task QuitAsync()
        {
            if (_isQuitting) return;

            await CloseEverythingAsync();
            Exit();
        }

        /// <summary>Restarts the app, because neither it nor the service may have a file open while the data is moved.</summary>
        public async Task MoveDataAsync(DataFolder newFolder)
        {
            if (_isQuitting) return;

            await CloseEverythingAsync();
            try
            {
                if (BackgroundService.State != BackgroundServiceState.Stopped) throw new IOException("The background service did not stop.");
                bool deletedOldCopy = await Task.Run(() => DataMove.Run(DataFolder.Current, newFolder, newFolder.SaveAsChosen));
                if (!deletedOldCopy) ShowWarning($"Your data was moved, but the old copy could not be deleted. You can delete it yourself:\n\n{DataFolder.Current.Root}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ShowWarning($"Your data was not moved, and is still in {DataFolder.Current.Root}.\n\n{ex.Message}");
            }

            using var restarted = Process.Start(Environment.ProcessPath!);
            Exit();
        }

        private static void ShowWarning(string message) => MessageBox(IntPtr.Zero, message, "Net-Vanguard", 0x30); // MB_ICONWARNING

        /// <summary>Stops the background service, and closes everything of the app that others could see or that holds a file open.</summary>
        private async Task CloseEverythingAsync()
        {
            _isQuitting = true;

            MainWindow!.AppWindow.Hide();
            await BackgroundService.StopAsync();
            _logger.LogInformation("The app is closing.");

            _trayIcon?.Dispose();
            _loggerFactory.Dispose();
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);

        /// <summary>
        /// Invoked when Navigation to a certain page fails
        /// </summary>
        /// <param name="sender">The Frame which failed navigation</param>
        /// <param name="e">Details about the navigation failure</param>
        void OnNavigationFailed(object sender, NavigationFailedEventArgs e)
        {
            throw new Exception("Failed to load Page " + e.SourcePageType.FullName);
        }

        private static bool IsRunAsAdmin()
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }

        private static void Elevate()
        {
            var processInfo = new ProcessStartInfo
            {
                FileName = Environment.ProcessPath,
                UseShellExecute = true,
                Verb = "runas"
            };

            try
            {
                Process.Start(processInfo);
            }
            catch (Exception) { }

            Application.Current.Exit();
        }
    }
}
