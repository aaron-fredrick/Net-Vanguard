using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NetVanguard.App.Services;

namespace NetVanguard.App.Views
{
    public sealed partial class MainPage : Page
    {
        public MainPage()
        {
            this.InitializeComponent();
            
            // Set custom title bar
            if (App.Current.MainWindow != null)
            {
                App.Current.MainWindow.SetTitleBar(AppTitleBar);
            }

            App.Current.BackgroundService.StateChanged += (_, _) => ShowServiceStatus();
            ShowServiceStatus();
        }

        private void ShowServiceStatus()
        {
            var service = App.Current.BackgroundService;
            bool isStopped = service.State == BackgroundServiceState.Stopped;

            ServiceStatusBar.IsOpen = service.State != BackgroundServiceState.Running;
            ServiceStatusBar.Severity = isStopped ? InfoBarSeverity.Warning : InfoBarSeverity.Informational;
            RestartServiceButton.IsEnabled = isStopped;
            ServiceStatusBar.Title = service.State switch
            {
                BackgroundServiceState.Starting => "Starting the background service",
                BackgroundServiceState.Stopping => "Stopping the background service",
                _ => "The background service isn't running"
            };
            ServiceStatusBar.Message = isStopped
                ? service.StartProblem ?? "Traffic monitoring, limits and firewall changes are paused until you restart it."
                : string.Empty;
        }

        private async void RestartService_Click(object sender, RoutedEventArgs e) => await App.Current.BackgroundService.StartAsync();

        private void NavView_Loaded(object sender, RoutedEventArgs e) => NavView.SelectedItem = NavView.MenuItems[0];

        private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
        {
            var tag = (args.SelectedItem as NavigationViewItem)?.Tag as string;
            var page = args.IsSettingsSelected ? typeof(SettingsPage) : tag switch
            {
                "Limits" => typeof(LimitsPage),
                "Firewall" => typeof(FirewallPage),
                _ => null
            };

            if (page != null) ContentFrame.Navigate(page);
            ContentFrame.Visibility = page != null ? Visibility.Visible : Visibility.Collapsed;
            Dashboard.Visibility = page == null ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
