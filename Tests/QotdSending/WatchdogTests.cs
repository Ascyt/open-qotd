using OpenQotd.Core.QotdSending.Timer;

namespace Tests.QotdSending
{
    public class WatchdogTests
    {
        [Fact]
        public void NoProgress_TriggersOnlyAfterMaxChecks()
        {
            int stalls = 0;
            Watchdog watchdog = new(3, () => stalls++);

            watchdog.Check();
            watchdog.Check();
            Assert.Equal(0, stalls);

            watchdog.Check();
            Assert.Equal(1, stalls);
        }

        [Fact]
        public void Progress_ResetsChecks()
        {
            int stalls = 0;
            Watchdog watchdog = new(3, () => stalls++);

            for (int i = 0; i < 10; i++)
            {
                watchdog.Check();
                watchdog.Check();
                watchdog.ReportProgress();
                watchdog.Check();
            }

            Assert.Equal(0, stalls);
        }
    }
}
