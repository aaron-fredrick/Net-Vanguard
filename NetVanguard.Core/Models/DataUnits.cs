namespace NetVanguard.Core.Models
{
    public enum DataUnits
    {
        /// <summary>KB, MB and GB, in steps of 1000.</summary>
        Decimal,

        /// <summary>KiB, MiB and GiB, in steps of 1024.</summary>
        Binary
    }

    public static class DataUnitsExtensions
    {
        private static readonly string[] DecimalNames = ["B", "KB", "MB", "GB", "TB"];
        private static readonly string[] BinaryNames = ["B", "KiB", "MiB", "GiB", "TiB"];

        public static string FormatSize(this DataUnits units, double bytes)
        {
            var names = units == DataUnits.Binary ? BinaryNames : DecimalNames;
            int index = 0;
            while (index < names.Length - 1 && bytes >= units.Kilo())
            {
                bytes /= units.Kilo();
                index++;
            }
            return $"{(index == 0 ? Math.Round(bytes) : bytes):0.#} {names[index]}";
        }

        public static string FormatSpeed(this DataUnits units, double bytesPerSecond) => $"{units.FormatSize(bytesPerSecond)}/s";

        public static string KiloName(this DataUnits units) => units == DataUnits.Binary ? "KiB" : "KB";
        public static string MegaName(this DataUnits units) => units == DataUnits.Binary ? "MiB" : "MB";
        public static double Kilo(this DataUnits units) => units == DataUnits.Binary ? 1024 : 1000;
        public static double Mega(this DataUnits units) => units.Kilo() * units.Kilo();

        /// <summary>
        /// The distance between chart gridlines so that <paramref name="gridlineCount"/> of them cover the peak,
        /// chosen so the labels are round numbers in these units.
        /// </summary>
        public static double GetGridlineStep(this DataUnits units, double peakBytesPerSecond, int gridlineCount)
        {
            double[] multipliers = units == DataUnits.Binary ? [1, 2, 4, 8, 16, 32, 64, 128, 256, 512] : [1, 2, 5, 10, 20, 50, 100, 200, 500];

            for (double unit = units.Kilo(); ; unit *= units.Kilo())
            {
                foreach (double multiplier in multipliers)
                {
                    if (unit * multiplier * gridlineCount >= peakBytesPerSecond) return unit * multiplier;
                }
            }
        }
    }
}
