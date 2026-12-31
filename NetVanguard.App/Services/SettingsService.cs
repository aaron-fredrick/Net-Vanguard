using Microsoft.UI.Xaml;
using System.Text.Json;
using NetVanguard.Core.Models;
using NetVanguard.Core.Storage;

namespace NetVanguard.App.Services;

public class AppSettings
{
    public ElementTheme Theme { get; set; } = ElementTheme.Default;
    public DataUnits Units { get; set; } = DataUnits.Decimal;
    public bool KeepRunningInTray { get; set; } = true;
    public bool HasSeenTrayNotice { get; set; }
}

public class SettingsService
{
    private static readonly string _appDataFolder = DataFolder.Current.IsPortable ? DataFolder.Current.Root : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetVanguard");
    private static readonly string _settingsFilePath = Path.Combine(_appDataFolder, "settings.json");

    private AppSettings _currentSettings;

    public ElementTheme Theme
    {
        get => _currentSettings.Theme;
        set
        {
            if (_currentSettings.Theme != value)
            {
                _currentSettings.Theme = value;
                SaveSettings();
                ThemeChanged?.Invoke(this, value);
            }
        }
    }

    public DataUnits Units
    {
        get => _currentSettings.Units;
        set
        {
            if (_currentSettings.Units == value) return;
            _currentSettings.Units = value;
            SaveSettings();
            UnitsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool KeepRunningInTray
    {
        get => _currentSettings.KeepRunningInTray;
        set
        {
            if (_currentSettings.KeepRunningInTray == value) return;
            _currentSettings.KeepRunningInTray = value;
            SaveSettings();
        }
    }

    public bool HasSeenTrayNotice
    {
        get => _currentSettings.HasSeenTrayNotice;
        set
        {
            if (_currentSettings.HasSeenTrayNotice == value) return;
            _currentSettings.HasSeenTrayNotice = value;
            SaveSettings();
        }
    }

    public event EventHandler<ElementTheme>? ThemeChanged;
    public event EventHandler? UnitsChanged;

    public SettingsService()
    {
        _currentSettings = LoadSettings();
    }

    private AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(_settingsFilePath))
            {
                var json = File.ReadAllText(_settingsFilePath);
                var settings = JsonSerializer.Deserialize<AppSettings>(json);
                return settings ?? new AppSettings();
            }
        }
        catch (Exception)
        {
            // Ignore corrupted settings
        }
        return new AppSettings();
    }

    private void SaveSettings()
    {
        try
        {
            if (!Directory.Exists(_appDataFolder))
            {
                Directory.CreateDirectory(_appDataFolder);
            }
            var json = JsonSerializer.Serialize(_currentSettings, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_settingsFilePath, json);
        }
        catch (Exception)
        {
            // In a production app, log this
        }
    }
}
