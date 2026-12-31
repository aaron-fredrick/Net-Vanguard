using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using NetVanguard.App.ViewModels;
using NetVanguard.Core.Models;
using NetVanguard.Core.Services;

namespace NetVanguard.App.Views
{
    public sealed partial class FirewallPage : Page
    {
        public FirewallViewModel ViewModel { get; }
        public BlockedSitesViewModel BlockedSites => ViewModel.BlockedSites;

        public FirewallPage()
        {
            ViewModel = new FirewallViewModel();
            this.InitializeComponent();
            this.DataContext = ViewModel;
            _ = BlockedSites.LoadAsync();
        }

        private void Search_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) =>
            args.Handled = SearchBox.Focus(FocusState.Keyboard);

        private async void BlockSite_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
        {
            if (!await BlockedSites.SetBlockedAsync(SiteInput.Text, true)) return;

            SiteInput.Text = string.Empty;
            ViewModel.SearchText = string.Empty; // Otherwise the search could hide the new entry.
        }

        private async void UnblockSite_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e) =>
            await BlockedSites.SetBlockedAsync((string)((Button)sender).DataContext, false);

        private async void AddNewRule_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
        {
            RuleNameInput.Text = string.Empty;
            AppPathInput.Text = string.Empty;
            AllAppsInput.IsChecked = false;
            ActionInput.SelectedIndex = 0; // Block
            DirectionInput.SelectedIndex = 1; // Outbound
            RefreshRuleProblem();

            NewRuleDialog.RequestedTheme = ActualTheme; // Dialogs do not inherit the theme chosen in Settings.
            NewRuleDialog.XamlRoot = this.XamlRoot;
            await NewRuleDialog.ShowAsync();
        }

        private void RuleInput_TextChanged(object sender, TextChangedEventArgs e)
        {
            RefreshRuleProblem();
        }

        private void AllAppsInput_Changed(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
        {
            AppPathInput.IsEnabled = AllAppsInput.IsChecked != true;
            RefreshRuleProblem();
        }

        private void RefreshRuleProblem()
        {
            var problem = FirewallRuleValidator.FindProblem(CreateRuleFromInputs());
            NewRuleDialog.IsPrimaryButtonEnabled = problem is null;
            RuleProblemText.Text = problem
                ?? (AllAppsInput.IsChecked == true ? "This rule will affect every app on this PC." : string.Empty);
        }

        private FirewallRuleModel CreateRuleFromInputs()
        {
            bool appliesToAllApplications = AllAppsInput.IsChecked == true;

            // Windows' "Copy as path" wraps the path in quotes.
            var applicationPath = AppPathInput.Text.Trim().Trim('"');

            return new FirewallRuleModel
            {
                Name = RuleNameInput.Text.Trim(),
                ApplicationName = appliesToAllApplications || applicationPath.Length == 0 ? null : applicationPath,
                AppliesToAllApplications = appliesToAllApplications,
                Action = ActionInput.SelectedIndex == 0 ? FirewallAction.Block : FirewallAction.Allow,
                Direction = DirectionInput.SelectedIndex == 0 ? FirewallDirection.Inbound : FirewallDirection.Outbound,
                Enabled = true
            };
        }

        private async void NewRuleDialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
        {
            await ViewModel.AddRuleCommand.ExecuteAsync(CreateRuleFromInputs());
        }
    }
}
