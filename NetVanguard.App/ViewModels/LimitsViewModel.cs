using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using NetVanguard.App.Helpers;
using NetVanguard.App.Services;
using NetVanguard.Core.Models;

namespace NetVanguard.App.ViewModels
{
    public partial class LimitsViewModel : ObservableObject
    {
        private readonly ICommandClientService _commands = new CommandClientService();

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsDetailPaneVisible))]
        [NotifyPropertyChangedFor(nameof(DetailTargetName))]
        [NotifyPropertyChangedFor(nameof(DetailTargetType))]
        [NotifyPropertyChangedFor(nameof(DetailTotalBytesBlocked))]
        [NotifyPropertyChangedFor(nameof(DetailDataQuota))]
        [NotifyPropertyChangedFor(nameof(DetailUploadLimit))]
        [NotifyPropertyChangedFor(nameof(DetailEnforcementProblem))]
        [NotifyPropertyChangedFor(nameof(HasEnforcementProblem))]
        public partial TrafficLimitConfiguration? SelectedLimit { get; set; }

        /// <summary>Why the last action failed, or empty.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasProblem))]
        public partial string Problem { get; private set; } = string.Empty;

        public bool HasProblem => Problem.Length > 0;

        public bool IsDetailPaneVisible => SelectedLimit != null;

        public string DetailTargetName => SelectedLimit?.TargetName ?? string.Empty;
        public string DetailTargetType => SelectedLimit?.TargetType.ToString() ?? string.Empty;
        public string DetailTotalBytesBlocked => SelectedLimit != null ? UnitFormat.Size(SelectedLimit.TotalBytesBlocked) : "0 B";
        public string DetailDataQuota => SelectedLimit is { DataQuotaBytes: { } quota } limit ? UnitFormat.QuotaUsage(limit.QuotaUsedBytes, quota) : "No Quota";
        public string DetailUploadLimit => SelectedLimit?.UploadLimitBytesPerSecond is { } limit ? UnitFormat.Speed(limit) : "No limit";

        public string DetailEnforcementProblem => SelectedLimit?.EnforcementProblem ?? string.Empty;
        public bool HasEnforcementProblem => SelectedLimit?.EnforcementProblem != null;

        public ObservableCollection<TrafficLimitConfiguration> ActiveLimits { get; } = new();

        public async Task LoadAsync()
        {
            var (limits, problem) = await _commands.GetLimitsAsync();
            Problem = problem ?? string.Empty;
            if (limits == null) return; // Keep the last known list rather than suggest that there are no limits.

            ActiveLimits.Clear();
            foreach (var limit in limits) ActiveLimits.Add(limit);
        }

        public async Task SetProcessLimitAsync(string processName, long? quotaBytes, long? uploadBytesPerSecond) =>
            await ShowResultAsync(await _commands.SetProcessLimitAsync(processName, quotaBytes, uploadBytesPerSecond));

        public async Task DeleteSelectedAsync()
        {
            if (SelectedLimit is not { } limit) return;
            await ShowResultAsync(await _commands.DeleteLimitAsync(limit.TargetType, limit.TargetName));
        }

        private async Task ShowResultAsync(string? problem)
        {
            if (problem == null) await LoadAsync();
            else Problem = problem;
        }
    }
}
