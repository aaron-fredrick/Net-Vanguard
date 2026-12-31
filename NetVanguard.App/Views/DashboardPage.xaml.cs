using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using NetVanguard.App.Helpers;
using NetVanguard.App.ViewModels;
using NetVanguard.Core.Models;

namespace NetVanguard.App.Views
{
    public sealed partial class DashboardPage : Page
    {
        public MainViewModel ViewModel { get; }

        public DashboardPage()
        {
            ViewModel = new MainViewModel();
            this.InitializeComponent();
            this.DataContext = ViewModel;
        }

        // The dashboard stays loaded while another page is open. Focusing a hidden box fails, which leaves Ctrl+F to that page.
        private void Search_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) =>
            args.Handled = SearchBox.Focus(FocusState.Keyboard);

        private async void SetLimit_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
        {
            if (ViewModel.SelectedApplication is not { } app) return;

            var limits = new LimitInputs(app.DataQuotaBytes, app.UploadLimitBytesPerSecond);
            var content = new StackPanel { Spacing = 12 };
            content.Children.Add(new TextBlock { Text = $"Target: {app.ProcessName}", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            content.Children.Add(limits.Quota);
            content.Children.Add(limits.UploadSpeed);

            var dialog = new ContentDialog
            {
                Title = "Set Traffic Limits",
                PrimaryButtonText = "Apply",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                Content = content,
                RequestedTheme = ActualTheme, // Dialogs do not inherit the theme chosen in Settings.
                XamlRoot = this.XamlRoot
            };

            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
                await ViewModel.Actions.SetLimitsAsync(app.ProcessName, limits.QuotaBytes, limits.UploadBytesPerSecond);
        }

        private async void ToggleBlock_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
        {
            var actions = ViewModel.Actions;
            if (actions.IsBlocked == false && actions.IsPartOfWindows)
            {
                string name = ViewModel.AppDetailName;
                var dialog = new ContentDialog
                {
                    Title = $"Block {name}?",
                    Content = $"{name} is part of Windows. Blocking it can stop updates, or the internet connection for every app. You can unblock it here afterwards.",
                    PrimaryButtonText = "Block",
                    CloseButtonText = "Cancel",
                    DefaultButton = ContentDialogButton.Close,
                    RequestedTheme = ActualTheme,
                    XamlRoot = this.XamlRoot
                };
                if (await dialog.ShowAsync() != ContentDialogResult.Primary || ViewModel.AppDetailName != name) return;
            }

            await actions.ToggleBlockAsync();
        }

        private async void ToggleAddressBlock_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e) =>
            await ViewModel.BlockedSites.SetBlockedAsync(ViewModel.DomainDetailIp, !ViewModel.IsSelectedAddressBlocked);

        private void OpenFileLocation_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e) => ViewModel.Actions.OpenFileLocation();

        private void Application_ItemClick(object sender, ItemClickEventArgs e) => ViewModel.SelectedApplication = (NetworkApplication)e.ClickedItem;

        private void Domain_ItemClick(object sender, ItemClickEventArgs e) => ViewModel.SelectedDomain = (DomainTraffic)e.ClickedItem;
    }
}
