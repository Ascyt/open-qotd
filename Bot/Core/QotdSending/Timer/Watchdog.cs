namespace OpenQotd.Core.QotdSending.Timer
{
    /// <summary>
    /// Detects when the QOTD sending loop has stopped making progress.
    /// </summary>
    internal sealed class Watchdog(int maxChecksWithoutProgress, Action onStalled)
    {
        private const int CHECKS_PER_TIMEOUT = 20;

        private long _progress = 0;
        private long _lastSeenProgress = 0;
        private int _checksWithoutProgress = 0;

        public void ReportProgress() 
            => Interlocked.Increment(ref _progress);

        /// <summary>
        /// Calls the stalled action if there was no progress for too many checks in a row.
        /// </summary>
        /// <remarks>
        /// Counts checks instead of comparing timestamps, as otherwise the host resuming from sleep would look like a stall.
        /// </remarks>
        internal void Check()
        {
            long progress = Interlocked.Read(ref _progress);
            if (progress != _lastSeenProgress)
            {
                _lastSeenProgress = progress;
                _checksWithoutProgress = 0;
                return;
            }

            _checksWithoutProgress++;
            if (_checksWithoutProgress >= maxChecksWithoutProgress)
                onStalled();
        }

        /// <summary>
        /// Starts a watchdog which terminates the process if it stalls, so that it gets restarted by Docker.
        /// </summary>
        public static Watchdog Start(TimeSpan timeout, CancellationToken ct)
        {
            Watchdog watchdog = new(CHECKS_PER_TIMEOUT, () =>
            {
                string message = $"[{DateTime.UtcNow:O}] QOTD sending made no progress for {timeout.TotalMinutes:0.#} minutes, exiting so that the bot gets restarted.";
                Console.WriteLine(message);
                // Unlike Environment.Exit, does not run shutdown handlers that could get stuck as well
                Environment.FailFast(message);
            });

            // Dedicated thread, so that it still runs if the thread pool is exhausted
            new Thread(() =>
            {
                while (!ct.WaitHandle.WaitOne(timeout / CHECKS_PER_TIMEOUT))
                    watchdog.Check();
            })
            {
                IsBackground = true,
                Name = "QOTD sending watchdog"
            }.Start();

            return watchdog;
        }
    }
}
