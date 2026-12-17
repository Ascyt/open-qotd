using OpenQotd.Core.QotdSending;

namespace Tests.QotdSending
{
    public class SendOperationTests
    {
        private static readonly TimeSpan _short = TimeSpan.FromMilliseconds(200);
        private static readonly TimeSpan _long = TimeSpan.FromSeconds(30);

        [Fact]
        public async Task StuckSend_TimesOutWithStage()
        {
            SendTimedOutException ex = await Assert.ThrowsAsync<SendTimedOutException>(() => SendOperation.RunAsync(async () =>
            {
                SendOperation.EnterStageBeforeMessage("fetch guild");
                await Task.Delay(Timeout.Infinite, TestContext.Current.CancellationToken);
            }, _short, "test"));

            Assert.Equal("fetch guild", ex.Stage);
            Assert.False(ex.IsLastSentRecorded);
        }

        [Fact]
        public async Task SynchronouslyBlockedSend_TimesOut()
        {
            using ManualResetEventSlim release = new();

            await Assert.ThrowsAsync<SendTimedOutException>(() => SendOperation.RunAsync(() =>
            {
                release.Wait();
                return Task.CompletedTask;
            }, _short, "test"));

            release.Set();
        }

        [Fact]
        public async Task StuckAfterRecording_ReportsLastSentRecorded()
        {
            SendTimedOutException ex = await Assert.ThrowsAsync<SendTimedOutException>(() => SendOperation.RunAsync(async () =>
            {
                SendOperation.MarkLastSentRecorded();
                SendOperation.EnterStage("pin message");
                await Task.Delay(Timeout.Infinite, TestContext.Current.CancellationToken);
            }, _short, "test"));

            Assert.Equal("pin message", ex.Stage);
            Assert.True(ex.IsLastSentRecorded);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task UnstuckAfterTimeout_OnlyContinuesIfMessageWasSent(bool isBeforeMessage)
        {
            TaskCompletionSource release = new();
            TaskCompletionSource<bool> didContinue = new();

            await Assert.ThrowsAsync<SendTimedOutException>(() => SendOperation.RunAsync(async () =>
            {
                await release.Task;
                try
                {
                    if (isBeforeMessage)
                        SendOperation.EnterStageBeforeMessage("send message");
                    else
                        SendOperation.EnterStage("save sent question");
                    didContinue.SetResult(true);
                }
                catch (OperationCanceledException)
                {
                    didContinue.SetResult(false);
                    throw;
                }
            }, _short, "test"));

            release.SetResult();

            Assert.Equal(!isBeforeMessage, await didContinue.Task.WaitAsync(_long, TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task FinishedSend_DoesNotThrow_AndFailedSend_PropagatesException()
        {
            await SendOperation.RunAsync(() => Task.CompletedTask, _long, "test");

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                SendOperation.RunAsync(() => throw new InvalidOperationException(), _long, "test"));
        }

        [Fact]
        public async Task OneStuckSend_DoesNotHoldUpBatch()
        {
            int finished = 0;
            int timedOut = 0;

            await Parallel.ForEachAsync(Enumerable.Range(0, 20), TestContext.Current.CancellationToken, async (i, ct) =>
            {
                try
                {
                    await SendOperation.RunAsync(() => i == 5 ? Task.Delay(Timeout.Infinite, ct) : Task.CompletedTask, TimeSpan.FromSeconds(2), "test");
                    Interlocked.Increment(ref finished);
                }
                catch (SendTimedOutException)
                {
                    Interlocked.Increment(ref timedOut);
                }
            }).WaitAsync(_long, TestContext.Current.CancellationToken);

            Assert.Equal(19, finished);
            Assert.Equal(1, timedOut);
        }
    }
}
