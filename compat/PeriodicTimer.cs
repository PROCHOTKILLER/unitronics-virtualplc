namespace System.Threading;

/// <summary>Timer with asynchronous waiting for the next tick, for one consumer at a time.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// .NET Framework 4.8 has no <c>PeriodicTimer</c>. This one keeps the behaviour that the program relies on: ticks that
/// come while the consumer is busy merge into one, and cancelling a wait throws <see cref="OperationCanceledException"/>.
/// </remarks>
[Microsoft.CodeAnalysis.Embedded]
internal sealed class PeriodicTimer : IDisposable
{
    private readonly SemaphoreSlim _tick = new(0, 1);
    private readonly Timer _timer;
    private volatile bool _disposed;

    public PeriodicTimer(TimeSpan period)
    {
        if (period < TimeSpan.FromMilliseconds(1))
        {
            throw new ArgumentOutOfRangeException(nameof(period));
        }

        _timer = new Timer(static state => ((PeriodicTimer)state!).Signal(), this, period, period);
    }

    /// <summary>Waits for the next tick; false means that the timer has been disposed.</summary>
    public async ValueTask<bool> WaitForNextTickAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return false;
        }

        await _tick.WaitAsync(cancellationToken).ConfigureAwait(false);
        return !_disposed;
    }

    public void Dispose()
    {
        // [ERROR HANDLING AND EDGE CASES]
        // The semaphore is not disposed: a last callback of the timer may still run, and a waiting consumer must wake up.
        _disposed = true;
        _timer.Dispose();
        Signal();
    }

    private void Signal()
    {
        try
        {
            if (_tick.CurrentCount == 0)
            {
                _tick.Release();
            }
        }
        catch (SemaphoreFullException)
        {
            // [ERROR HANDLING AND EDGE CASES]
            // Two signals at the same moment merge into one tick.
        }
    }
}
