using System.Diagnostics;

namespace VisionSimulator.Core.Engine;

/// <summary>
/// Scan loop on a separate background task: periodically calls <see cref="PlcEngine.Scan"/> with the real time
/// that has elapsed since the previous scan.
/// </summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// Every scan runs under <c>lock (engine.Memory.SyncRoot)</c>. The same lock applies to all other users of the memory:
/// the UI, the PCOM server, <see cref="PlcEngine.Reset"/> and every other access to
/// <see cref="PlcEngine.Memory"/> from outside the scan thread.
/// [WARNINGS AND CONSEQUENCES]
/// The <see cref="PlcEngine.ScanCompleted"/> event is raised from the scan thread inside the lock. Its handler
/// must not block and must not take locks in the reverse order.
/// </remarks>
public sealed class ScanLoop : IAsyncDisposable
{
    private readonly PlcEngine _engine;
    private readonly TimeSpan _interval;
    private readonly Lock _gate = new();

    private CancellationTokenSource? _cts;
    private Task? _task;
    private volatile bool _isRunning;
    private bool _disposed;

    public ScanLoop(PlcEngine engine, TimeSpan interval)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero);
        _engine = engine;
        _interval = interval;
    }

    /// <summary>Whether the scan task is running.</summary>
    public bool IsRunning => _isRunning;

    /// <summary>
    /// An exception in a scan stops the loop and the engine, and is then reported by this event
    /// (from a background thread) instead of killing the process. A handler should not wait synchronously for
    /// <see cref="StopAsync"/> (the event is raised from the task that StopAsync waits for).
    /// </summary>
    public event EventHandler<Exception>? Faulted;

    /// <summary>Switches the engine to RUN and starts the loop; further calls while running are ignored.</summary>
    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_isRunning)
            {
                return;
            }

            lock (_engine.Memory.SyncRoot)
            {
                _engine.Run();
            }

            // [ERROR HANDLING AND EDGE CASES]
            // After a failure (Faulted) the previous cancellation source was not disposed by StopAsync.
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            _isRunning = true;
            var token = _cts.Token;
            _task = Task.Run(() => RunAsync(token), CancellationToken.None);
        }
    }

    /// <summary>Stops the loop, waits for the current scan to finish and switches the engine to STOP.</summary>
    public async Task StopAsync()
    {
        Task? task;
        CancellationTokenSource? cts;
        lock (_gate)
        {
            task = _task;
            cts = _cts;
            _task = null;
            _cts = null;
        }

        if (cts is not null)
        {
            await cts.CancelAsync().ConfigureAwait(false);
        }

        if (task is not null)
        {
            await task.ConfigureAwait(false);
        }

        cts?.Dispose();
        _isRunning = false;
        lock (_engine.Memory.SyncRoot)
        {
            _engine.Stop();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await StopAsync().ConfigureAwait(false);
    }

    private async Task RunAsync(CancellationToken token)
    {
        try
        {
            using var timer = new PeriodicTimer(_interval);
            var clock = Stopwatch.StartNew();
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                var elapsed = clock.Elapsed;
                clock.Restart();
                lock (_engine.Memory.SyncRoot)
                {
                    _engine.Scan(elapsed);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // [INTENT AND RATIONALE]
            // A stop requested by StopAsync is not an error.
        }
#pragma warning disable CA1031 // [ERROR HANDLING AND EDGE CASES] Any exception from a scan must reach Faulted and not kill the process.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _isRunning = false;
            lock (_engine.Memory.SyncRoot)
            {
                _engine.Stop();
            }

            Faulted?.Invoke(this, ex);
        }
    }
}
