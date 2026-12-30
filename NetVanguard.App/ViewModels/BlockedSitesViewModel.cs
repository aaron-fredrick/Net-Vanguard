using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using NetVanguard.App.Services;

namespace NetVanguard.App.ViewModels;

/// <summary>The domains and addresses blocked for every app.</summary>
public partial class BlockedSitesViewModel : ObservableObject
{
    private readonly ICommandClientService _commands = new CommandClientService();

    public ObservableCollection<string> Sites { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChange))]
    public partial bool IsBusy { get; private set; }

    public bool CanChange => !IsBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string Problem { get; private set; } = string.Empty;

    public bool HasProblem => Problem.Length > 0;

    public async Task LoadAsync()
    {
        var (sites, problem) = await _commands.GetBlockedSitesAsync();
        Problem = problem ?? string.Empty;
        if (sites == null) return; // Keep the last known list rather than suggest that nothing is blocked.

        Sites.Clear();
        foreach (var site in sites.Order()) Sites.Add(site);
    }

    /// <summary>Returns whether the change was made. When it was not, <see cref="Problem"/> says why.</summary>
    public async Task<bool> SetBlockedAsync(string site, bool blocked)
    {
        if (IsBusy) return false;

        IsBusy = true;
        string? problem = await _commands.SetSiteBlockedAsync(site, blocked);
        if (problem == null) await LoadAsync();
        else Problem = problem;
        IsBusy = false;
        return problem == null;
    }
}
