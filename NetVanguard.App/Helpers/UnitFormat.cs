using NetVanguard.Core.Models;

namespace NetVanguard.App.Helpers;

/// <summary>Formats values for XAML bindings, using the units chosen in Settings.</summary>
public static class UnitFormat
{
    public static string Size(long bytes) => App.AppSettings.Units.FormatSize(bytes);

    public static string Speed(long bytesPerSecond) => App.AppSettings.Units.FormatSpeed(bytesPerSecond);

    public static string QuotaUsage(long usedBytes, long quotaBytes) => $"{Size(usedBytes)} of {Size(quotaBytes)} used";

    public static string Time(DateTime time) => time.ToString("T");
}
