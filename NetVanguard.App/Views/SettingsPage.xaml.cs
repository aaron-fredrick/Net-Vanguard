using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using NetVanguard.App.ViewModels;

namespace NetVanguard.App.Views
{
    public sealed partial class SettingsPage : Page
    {
        public SettingsViewModel ViewModel { get; }

        public SettingsPage()
        {
            ViewModel = new SettingsViewModel();
            this.InitializeComponent();
            this.DataContext = ViewModel;
        }

        private async void OnMoveDataClick(object sender, RoutedEventArgs e)
        {
            var picker = new FolderPicker(App.Current.MainWindow!.AppWindow.Id) { CommitButtonText = "Move data here" };
            if (await picker.PickSingleFolderAsync() is not { } chosen) return;
            if (ViewModel.CheckNewDataFolder(chosen.Path) is not { } folder) return;

            var confirmation = new ContentDialog
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme,
                Title = "Move your data?",
                Content = $"Your history, limits and logs move to:\n{folder.Root}\n\nNet-Vanguard restarts to do this. Traffic is not counted until it is back.",
                PrimaryButtonText = "Move and restart",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary
            };
            if (await confirmation.ShowAsync() == ContentDialogResult.Primary) await App.Current.MoveDataAsync(folder);
        }
    }
}
