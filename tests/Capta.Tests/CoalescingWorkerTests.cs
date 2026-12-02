using Capta.Services;

namespace Capta.Tests;

public class CoalescingWorkerTests
{
    [Fact]
    public async Task RequestsMadeWhileWorkingRunTheWorkOnceMore()
    {
        var gate = new TaskCompletionSource();
        var runs = 0;
        var worker = new CoalescingWorker(async () =>
        {
            if (++runs == 1) await gate.Task;
        });

        worker.Request(); // starts pass 1, which waits on the gate
        for (var i = 0; i < 5; i++) worker.Request();
        Assert.Equal(1, runs);

        gate.SetResult();
        await worker.FlushAsync();

        Assert.Equal(2, runs); // five requests folded into one more pass
    }

    [Fact]
    public async Task RequestsWhileIdleEachRun()
    {
        var runs = 0;
        var worker = new CoalescingWorker(() =>
        {
            runs++;
            return Task.CompletedTask;
        });

        worker.Request();
        await worker.FlushAsync();
        worker.Request();
        await worker.FlushAsync();

        Assert.Equal(2, runs);
    }

    [Fact]
    public async Task FlushWithNothingRequestedCompletes()
    {
        var worker = new CoalescingWorker(() => Task.CompletedTask);
        await worker.FlushAsync();
    }

    [Fact]
    public async Task AFailedPassIsReportedAndLaterRequestsStillRun()
    {
        var runs = 0;
        var errors = new List<Exception>();
        var worker = new CoalescingWorker(() =>
        {
            if (++runs == 1) throw new IOException("disk full");
            return Task.CompletedTask;
        }, errors.Add);

        worker.Request();
        await worker.FlushAsync();
        worker.Request();
        await worker.FlushAsync();

        Assert.Equal(2, runs);
        Assert.IsType<IOException>(Assert.Single(errors));
    }

    [Fact]
    public async Task FlushCoversWorkRequestedDuringAPass()
    {
        var gate = new TaskCompletionSource();
        var finished = new List<int>();
        var runs = 0;
        var worker = new CoalescingWorker(async () =>
        {
            var n = ++runs;
            if (n == 1) await gate.Task;
            finished.Add(n);
        });

        worker.Request();
        worker.Request(); // arrives mid-pass
        var flush = worker.FlushAsync();
        gate.SetResult();
        await flush;

        Assert.Equal(new List<int> { 1, 2 }, finished);
    }
}
