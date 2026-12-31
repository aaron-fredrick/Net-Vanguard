using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetVanguard.App.Services;
using NetVanguard.Core.Models;

namespace NetVanguard.App.ViewModels
{
    public partial class FirewallViewModel : ObservableObject
    {
        private readonly ICommandClientService _commandClient;

        public SearchableList<FirewallRuleModel> InboundRules { get; } = new(GetSearchTexts);
        public SearchableList<FirewallRuleModel> OutboundRules { get; } = new(GetSearchTexts);
        public BlockedSitesViewModel BlockedSites { get; } = new();

        [ObservableProperty]
        public partial string SearchText { get; set; } = string.Empty;

        partial void OnSearchTextChanged(string value)
        {
            var query = new SearchQuery(value);
            InboundRules.Search(query);
            OutboundRules.Search(query);
            BlockedSites.Sites.Search(query);
        }

        private bool _isLoading;
        public bool IsLoading
        {
            get => _isLoading;
            set => SetProperty(ref _isLoading, value);
        }

        public FirewallViewModel()
        {
            _commandClient = new CommandClientService();
            _ = LoadRulesAsync();
        }

        [RelayCommand]
        public async Task LoadRulesAsync()
        {
            IsLoading = true;
            try
            {
                var rules = await _commandClient.GetAllRulesAsync();
                
                InboundRules.ReplaceAll(rules.Where(r => r.Direction == FirewallDirection.Inbound));
                OutboundRules.ReplaceAll(rules.Where(r => r.Direction == FirewallDirection.Outbound));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error loading firewall rules: {ex.Message}");
            }
            finally
            {
                IsLoading = false;
            }
        }

        [RelayCommand]
        public async Task ToggleRuleAsync(FirewallRuleModel rule)
        {
            if (rule == null) return;
            
            bool newState = !rule.Enabled;
            bool success = await _commandClient.SetRuleEnabledAsync(rule.Name, newState);
            
            if (success)
            {
                rule.Enabled = newState;
                var list = GetList(rule).Matches;
                var index = list.IndexOf(rule);
                if (index != -1)
                {
                    list[index] = rule;
                }
            }
        }

        [RelayCommand]
        public async Task AddRuleAsync(FirewallRuleModel rule)
        {
            if (rule == null) return;
            
            bool success = await _commandClient.AddRuleAsync(rule);
            if (success)
            {
                SearchText = string.Empty; // Otherwise the search could hide the new rule.
                GetList(rule).Add(rule);
            }
        }

        [RelayCommand]
        public async Task DeleteRuleAsync(FirewallRuleModel rule)
        {
            if (rule == null) return;

            bool success = await _commandClient.DeleteRuleAsync(rule.Name);
            if (success)
            {
                GetList(rule).Remove(rule);
            }
        }

        private SearchableList<FirewallRuleModel> GetList(FirewallRuleModel rule) =>
            rule.Direction == FirewallDirection.Inbound ? InboundRules : OutboundRules;

        // Only what a row shows, so that it is clear why a rule was found.
        private static string?[] GetSearchTexts(FirewallRuleModel rule) => [rule.Name, rule.Description, rule.ApplicationName];
    }
}
