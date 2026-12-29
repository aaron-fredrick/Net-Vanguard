using System.Globalization;
using NetVanguard.Core.Models;

namespace NetVanguard.Tests
{
    public class DataUnitsTests
    {
        public DataUnitsTests() => CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        [Theory]
        [InlineData(DataUnits.Decimal, 999, "999 B")]
        [InlineData(DataUnits.Decimal, 1_500_000, "1.5 MB")]
        [InlineData(DataUnits.Decimal, 1_048_576, "1 MB")]
        [InlineData(DataUnits.Decimal, 2_000_000_000, "2 GB")]
        [InlineData(DataUnits.Binary, 1023, "1023 B")]
        [InlineData(DataUnits.Binary, 1_048_576, "1 MiB")]
        [InlineData(DataUnits.Binary, 1_500_000, "1.4 MiB")]
        public void Sizes_are_named_after_the_unit_they_are_measured_in(DataUnits units, double bytes, string expected)
        {
            Assert.Equal(expected, units.FormatSize(bytes));
            Assert.Equal(expected + "/s", units.FormatSpeed(bytes));
        }

        [Theory]
        [InlineData(DataUnits.Decimal, 0, 1000)]
        [InlineData(DataUnits.Decimal, 2_100_000, 1_000_000)]
        [InlineData(DataUnits.Decimal, 4_000_001, 2_000_000)]
        [InlineData(DataUnits.Binary, 0, 1024)]
        [InlineData(DataUnits.Binary, 4097, 2048)]
        [InlineData(DataUnits.Binary, 3 * 1024 * 1024, 1024 * 1024)]
        public void Gridlines_are_round_and_cover_the_peak(DataUnits units, double peak, double expectedStep)
        {
            Assert.Equal(expectedStep, units.GetGridlineStep(peak, gridlineCount: 4));
        }
    }
}
