namespace OpenQotd.Core.QotdSending.Timer
{
    /// <summary>
    /// Restarts the bot once per day by exiting the process, relying on Docker to start it again.
    /// </summary>
    internal static class DailyRestart
    {
        /// <summary>
        /// Prevents restarting multiple times in a row, such as if the clock gets adjusted slightly backwards.
        /// </summary>
        private static readonly TimeSpan _minUptime = TimeSpan.FromHours(1);

        private static readonly TimeSpan _disconnectTimeout = TimeSpan.FromSeconds(10);

        /// <summary>
        /// Gets the first occurrence of the restart time that is at least <see cref="_minUptime"/> after the start.
        /// </summary>
        public static DateTime GetNextRestartTime(DateTime startedUtc, TimeOnly restartTimeUtc)
        {
            DateTime earliest = startedUtc + _minUptime;
            DateTime restart = earliest.Date + restartTimeUtc.ToTimeSpan();

            return restart >= earliest ? restart : restart.AddDays(1);
        }

        /// <summary>
        /// Disconnects from Discord and exits the process.
        /// </summary>
        public static async Task RestartAsync()
        {
            Console.WriteLine($"[{DateTime.UtcNow:O}] Daily restart, exiting so that the bot gets restarted.");
            try
            {
                await Program.Client.DisconnectAsync().WaitAsync(_disconnectTimeout);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error disconnecting for daily restart: {ex.Message}");
            }
            Environment.Exit(0);
        }
    }
}
