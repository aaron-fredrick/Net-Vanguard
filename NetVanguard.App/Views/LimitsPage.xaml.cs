using Microsoft.UI.Xaml.Controls;
using NetVanguard.App.Helpers;
using NetVanguard.App.ViewModels;

namespace NetVanguard.App.Views
{
    public sealed partial class LimitsPage : Page
    {
        public LimitsViewModel ViewModel { get; }

        public LimitsPage()
        {
            ViewModel = new LimitsViewModel();
            this.InitializeComponent();
            this.DataContext = ViewModel;
            _ = ViewModel.LoadAsync();
        }

        private async void AddLimit_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
        {
            var txtName = new TextBox { Header = "App", PlaceholderText = "chrome.exe" };
            var limits = new LimitInputs();

            var panel = new StackPanel { Spacing = 12 };
            panel.Children.Add(txtName);
            panel.Children.Add(limits.Quota);
            panel.Children.Add(limits.UploadSpeed);

            var dialog = new ContentDialog
            {
                Title = "Add limit",
                PrimaryButtonText = "Save",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                Content = panel,
                RequestedTheme = ActualTheme, // Dialogs do not inherit the theme chosen in Settings.
                XamlRoot = this.XamlRoot
            };

            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(txtName.Text))
            {
                await ViewModel.SetProcessLimitAsync(txtName.Text.Trim(), limits.QuotaBytes, limits.UploadBytesPerSecond);
            }
        }

        private async void Refresh_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
        {
            await ViewModel.LoadAsync();
        }

        private async void DeleteLimit_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
        {
            await ViewModel.DeleteSelectedAsync();
        }
    }
}
