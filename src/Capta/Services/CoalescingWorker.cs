namespace Capta.Services;

/// <summary>
/// Runs a piece of background work (such as saving the Recent list) so that a burst of requests costs one pass
/// rather than one each: a request made while the work is running just marks it to run once more when it finishes.
/// Call <see cref="Request"/> and <see cref="FlushAsync"/> from one thread, such as the UI thread; the work itself
/// continues on whatever context it was started from.
/// </summary>
public sealed class CoalescingWorker(Func<Task> work, Action<Exception>? onError = null)
{
    private bool _dirty;
    private bool _running;
    private Task _loop = Task.CompletedTask;

    /// <summary>Asks for the work to run. Starts it if it is idle; otherwise it runs once more after the current pass.</summary>
    public void Request()
    {
        _dirty = true;
        if (_running) return;
        _running = true;
        _loop = RunAsync();
    }

    /// <summary>Completes when the work has run for every request made so far. Never faults.</summary>
    public Task FlushAsync() => _loop;

    private async Task RunAsync()
    {
        try
        {
            while (_dirty)
            {
                _dirty = false;
                try
                {
                    await work();
                }
                catch (Exception ex)
                {
                    onError?.Invoke(ex); // a failed pass must not stop later requests
                }
            }
        }
        finally
        {
            _running = false;
        }
    }
}
