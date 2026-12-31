using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using NetVanguard.App.Services;
using NetVanguard.Core.Models;
using NetVanguard.Core.Storage;
using System.Collections.ObjectModel;

namespace NetVanguard.App.ViewModels;

public partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsService _settingsService;

    public ObservableCollection<string> AvailableThemes { get; } = new ObservableCollection<string>
    {
        "System Default",
        "Light",
        "Dark"
    };

    private string _selectedThemeString;
    public string SelectedThemeString
    {
        get => _selectedThemeString;
        set
        {
            if (SetProperty(ref _selectedThemeString, value))
            {
                OnSelectedThemeStringChanged(value);
            }
        }
    }

    /// <summary>In the order of <see cref="DataUnits"/>.</summary>
    public IReadOnlyList<string> AvailableUnits { get; } =
    [
        "KB, MB, GB (1 MB = 1,000,000 bytes)",
        "KiB, MiB, GiB (1 MiB = 1,048,576 bytes)"
    ];

    public int SelectedUnitsIndex
    {
        get => (int)_settingsService.Units;
        set
        {
            _settingsService.Units = (DataUnits)value;
            OnPropertyChanged();
        }
    }

    public bool KeepRunningInTray
    {
        get => _settingsService.KeepRunningInTray;
        set
        {
            _settingsService.KeepRunningInTray = value;
            OnPropertyChanged();
        }
    }

    /// <summary>Without the commit, which the build adds after a plus sign.</summary>
    public string VersionText { get; } = "Version: " +
        typeof(SettingsViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    private bool _startsWithWindows;
    public bool StartsWithWindows
    {
        get => _startsWithWindows;
        set
        {
            if (SetProperty(ref _startsWithWindows, value)) _ = ChangeStartsWithWindowsAsync(value);
        }
    }

    /// <summary>False while Windows is being asked, so changes cannot overlap.</summary>
    [ObservableProperty]
    public partial bool CanChangeStartsWithWindows { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStartupProblem))]
    public partial string StartupProblem { get; private set; } = string.Empty;

    public bool HasStartupProblem => StartupProblem.Length > 0;
    public bool IsStartupUnprotected { get; } = !StartupTask.IsInProtectedFolder;

    private async Task ChangeStartsWithWindowsAsync(bool enabled)
    {
        CanChangeStartsWithWindows = false;
        var problem = await StartupTask.SetEnabledAsync(enabled);
        StartupProblem = problem == null ? string.Empty : $"Windows did not save this setting. {problem}";
        await ReadStartsWithWindowsAsync();
    }

    /// <summary>Shows what Windows will really do, whatever was asked for.</summary>
    private async Task ReadStartsWithWindowsAsync()
    {
        _startsWithWindows = await StartupTask.IsEnabledAsync();
        OnPropertyChanged(nameof(StartsWithWindows));
        CanChangeStartsWithWindows = true;
    }

    public string DataFolderPath { get; } = DataFolder.Current.Root;
    public bool IsPortable { get; } = DataFolder.Current.IsPortable;
    public bool CanMoveData => !IsPortable;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMoveProblem))]
    public partial string MoveProblem { get; private set; } = string.Empty;

    public bool HasMoveProblem => MoveProblem.Length > 0;

    /// <summary>Returns the folder the data would move to, or null after explaining why it cannot.</summary>
    public DataFolder? CheckNewDataFolder(string chosenFolder)
    {
        var folder = DataFolder.Inside(chosenFolder);
        MoveProblem = DataMove.FindProblem(DataFolder.Current, folder) ?? string.Empty;
        return HasMoveProblem ? null : folder;
    }

    [RelayCommand]
    private void OpenLogs() => App.Current.OpenLogsFolder();

    [RelayCommand]
    private void OpenData() => App.Current.OpenDataFolder();

    public SettingsViewModel()
    {
        _settingsService = App.AppSettings;
        
        _selectedThemeString = _settingsService.Theme switch
        {
            ElementTheme.Light => "Light",
            ElementTheme.Dark => "Dark",
            _ => "System Default"
        };
        _ = ReadStartsWithWindowsAsync();
    }

    private void OnSelectedThemeStringChanged(string value)
    {
        var theme = value switch
        {
            "Light" => ElementTheme.Light,
            "Dark" => ElementTheme.Dark,
            _ => ElementTheme.Default
        };

        if (_settingsService.Theme != theme)
        {
            _settingsService.Theme = theme;
        }
    }
}
