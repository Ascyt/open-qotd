using Microsoft.Extensions.Configuration;
using OpenQotd;
using OpenQotd.Core.QotdSending.Timer;
using System.Globalization;

namespace Tests.QotdSending
{
    public class DailyRestartTests
    {
        [Theory]
        [InlineData("2026-12-17T18:00:00Z", "2026-12-18T00:17:00Z")]
        [InlineData("2026-12-17T00:17:30Z", "2026-12-18T00:17:00Z")] // just restarted
        [InlineData("2026-12-17T00:16:59Z", "2026-12-18T00:17:00Z")] // clock adjusted backwards
        [InlineData("2026-12-17T23:00:00Z", "2026-12-18T00:17:00Z")]
        [InlineData("2026-12-17T23:30:00Z", "2026-12-19T00:17:00Z")] // less than the minimum uptime
        public void GetNextRestartTime_ReturnsExpected(string started, string expected)
        {
            Assert.Equal(Parse(expected), DailyRestart.GetNextRestartTime(Parse(started), new TimeOnly(0, 17)));
        }

        [Theory]
        [InlineData(null, "00:17")]
        [InlineData("05:30", "05:30")]
        public void Setting_BindsFromConfiguration(string? configured, string expected)
        {
            Dictionary<string, string?> values = [];
            if (configured is not null)
                values["DailyRestartTimeUtc"] = configured;

            AppSettings settings = new();
            new ConfigurationBuilder().AddInMemoryCollection(values).Build().Bind(settings);

            Assert.Equal(TimeOnly.Parse(expected, CultureInfo.InvariantCulture), settings.DailyRestartTimeUtc);
        }

        private static DateTime Parse(string value)
            => DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal);
    }
}
