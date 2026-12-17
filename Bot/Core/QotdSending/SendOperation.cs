using System.Diagnostics;

namespace OpenQotd.Core.QotdSending
{
    /// <summary>
    /// Thrown when a QOTD send did not finish in time and is no longer being waited for.
    /// </summary>
    internal sealed class SendTimedOutException(string stage, TimeSpan timeout, bool isLastSentRecorded)
        : Exception($"Timed out after {timeout.TotalSeconds:0.#}s while stuck at stage \"{stage}\"")
    {
        public string Stage { get; } = stage;

        /// <summary>
        /// Whether the config's last sent timestamp was already updated, meaning today's QOTD counts as sent.
        /// </summary>
        public bool IsLastSentRecorded { get; } = isLastSentRecorded;
    }

    /// <summary>
    /// Tracks which stage an automatic QOTD send is at, and limits how long it is waited for.
    /// </summary>
    /// <remarks>
    /// The static methods do nothing outside of <see cref="RunAsync"/>, such as when sending using /trigger.
    /// </remarks>
    internal sealed class SendOperation
    {
        private static readonly AsyncLocal<SendOperation?> _current = new();

        private volatile string _stage = "starting";
        private volatile bool _isLastSentRecorded = false;
        private volatile bool _isAbandoned = false;

        /// <summary>
        /// Marks the start of a stage that takes place before the QOTD message is sent.
        /// </summary>
        /// <exception cref="OperationCanceledException">
        /// The send already timed out. Stops it from sending a late or duplicate QOTD if it gets unstuck.
        /// </exception>
        public static void EnterStageBeforeMessage(string stage)
        {
            if (_current.Value is { _isAbandoned: true })
                throw new OperationCanceledException($"Send was abandoned before stage \"{stage}\"");

            EnterStage(stage);
        }

        /// <summary>
        /// Marks the start of a stage that should still run after a timeout, such as saving that a message was sent.
        /// </summary>
        public static void EnterStage(string stage)
        {
            if (_current.Value is { } operation)
                operation._stage = stage;
        }

        public static void MarkLastSentRecorded()
        {
            if (_current.Value is { } operation)
                operation._isLastSentRecorded = true;
        }

        /// <summary>
        /// Runs the send, and stops waiting for it once the timeout has passed.
        /// </summary>
        /// <remarks>
        /// DSharpPlus requests can't be cancelled, so a timed out send keeps existing in the background. Its eventual outcome is logged.
        /// </remarks>
        /// <exception cref="SendTimedOutException"></exception>
        public static async Task RunAsync(Func<Task> send, TimeSpan timeout, string description)
        {
            SendOperation operation = new();
            Stopwatch stopwatch = Stopwatch.StartNew();

            // Task.Run so that the timeout also applies if the send blocks synchronously
            Task sendTask = Task.Run(async () =>
            {
                _current.Value = operation;
                await send();
            });

            using CancellationTokenSource delayCts = new();
            if (await Task.WhenAny(sendTask, Task.Delay(timeout, delayCts.Token)) == sendTask)
            {
                delayCts.Cancel();
                await sendTask; // Propagate exceptions
                return;
            }

            operation._isAbandoned = true;
            _ = LogEventualOutcomeAsync(sendTask, stopwatch, description);

            throw new SendTimedOutException(operation._stage, timeout, operation._isLastSentRecorded);
        }

        private static async Task LogEventualOutcomeAsync(Task sendTask, Stopwatch stopwatch, string description)
        {
            string outcome = "finished";
            try
            {
                await sendTask;
            }
            catch (Exception ex)
            {
                outcome = $"ended with {ex.GetType().Name}: {ex.Message}";
            }
            Console.WriteLine($"[{DateTime.UtcNow:O}] Timed out send for {description} {outcome} (after {stopwatch.Elapsed.TotalSeconds:0}s)");
        }
    }
}
