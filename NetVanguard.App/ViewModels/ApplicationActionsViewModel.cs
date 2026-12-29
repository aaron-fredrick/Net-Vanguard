using CommunityToolkit.Mvvm.ComponentModel;
using NetVanguard.App.Services;
using NetVanguard.Core.Models;
using NetVanguard.Core.Services;
using System.Diagnostics;

namespace NetVanguard.App.ViewModels;

/// <summary>What the user can do with the app shown in the detail panel, and how the last action went.</summary>
public partial class ApplicationActionsViewModel : ObservableObject
{
    private readonly ICommandClientService _commands = new CommandClientService();
    private string? _path;

    /// <summary>Null while unknown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BlockButtonText), nameof(CanChangeBlock))]
    public partial bool? IsBlocked { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeBlock))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string Problem { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeBlock))]
    public partial bool HasKnownLocation { get; private set; }

    public bool HasProblem => Problem.Length > 0;
    public bool CanChangeBlock => HasKnownLocation && !IsBusy && IsBlocked != null;
    public string BlockButtonText => IsBlocked == true ? "Unblock" : "Block internet";

    public bool IsPartOfWindows => _path != null
        && _path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\", StringComparison.OrdinalIgnoreCase);

    /// <summary>Shows the actions for another app. Processes that share a file share their block too.</summary>
    public async Task ShowAsync(NetworkApplication? app)
    {
        if (app != null && app.ExecutablePath == _path) return;

        _path = app?.ExecutablePath;
        HasKnownLocation = FirewallRuleValidator.IsFullExecutablePath(_path);
        IsBlocked = null;
        IsBusy = false;
        Problem = string.Empty;
        Status = HasKnownLocation ? "Checking" : "Unavailable: app location unknown";
        if (!HasKnownLocation) return;

        string path = _path!;
        var (isBlocked, problem) = await _commands.IsApplicationBlockedAsync(path);
        if (path != _path) return; // Another app was opened meanwhile.

        ShowState(isBlocked, problem);
    }

    public async Task ToggleBlockAsync()
    {
        if (!CanChangeBlock) return;

        string path = _path!;
        bool block = IsBlocked != true;
        IsBusy = true;
        Problem = string.Empty;
        Status = block ? "Blocking" : "Unblocking";

        string? problem = await _commands.SetApplicationBlockedAsync(path, block);
        if (path != _path) return;

        IsBusy = false;
        ShowState(problem == null ? block : !block, problem);
    }

    public async Task SetLimitsAsync(string processName, long? quotaBytes, long? bytesPerSecond)
    {
        string? path = _path;
        Problem = string.Empty;
        string? problem = await _commands.SetProcessLimitAsync(processName, quotaBytes, bytesPerSecond);
        if (path == _path && problem != null) Problem = $"The limits were not saved. {problem}";
    }

    public void OpenFileLocation()
    {
        Problem = string.Empty;
        if (!File.Exists(_path))
        {
            Problem = "The app's file is no longer there.";
            return;
        }

        string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        using var _ = Process.Start(explorer, $"/select,\"{_path}\"");
    }

    private void ShowState(bool? isBlocked, string? problem)
    {
        IsBlocked = isBlocked;
        Status = isBlocked switch { true => "Blocked", false => "Not blocked by Net-Vanguard", null => "Unknown" };
        Problem = problem ?? string.Empty;
    }
}
