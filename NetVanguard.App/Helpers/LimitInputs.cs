using NetVanguard.Core.Models;

namespace NetVanguard.App.Helpers;

/// <summary>The quota and upload speed fields shared by the limit dialogs, in the units chosen in Settings.</summary>
public sealed class LimitInputs
{
    private readonly DataUnits _units = App.AppSettings.Units;

    public LimitInputs(long? quotaBytes = null, long? uploadBytesPerSecond = null)
    {
        Quota = CreateField($"Data quota ({_units.MegaName()})", quotaBytes / _units.Mega());
        UploadSpeed = CreateField($"Upload limit ({_units.KiloName()}/s). Downloads are not slowed.", uploadBytesPerSecond / _units.Kilo());
    }

    public NumberBox Quota { get; }
    public NumberBox UploadSpeed { get; }

    public long? QuotaBytes => ToBytes(Quota.Value, _units.Mega());
    public long? UploadBytesPerSecond => ToBytes(UploadSpeed.Value, _units.Kilo());

    // An empty or invalid NumberBox has the value NaN.
    private static NumberBox CreateField(string header, double? value) => new()
    {
        Header = header,
        PlaceholderText = "No limit",
        Minimum = 0,
        Maximum = 1_000_000_000,
        Value = value is { } number ? Math.Round(number, 2) : double.NaN
    };

    private static long? ToBytes(double value, double unit) => value > 0 ? (long)Math.Round(value * unit) : null;
}
