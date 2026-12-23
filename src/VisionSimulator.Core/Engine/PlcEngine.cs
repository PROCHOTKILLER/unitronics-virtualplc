using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Engine;

public enum PlcRunState
{
    Stop,
    Run,
}

/// <summary>The controller scan cycle: system bits first, then the steps in registration order.</summary>
public sealed class PlcEngine
{
    private static readonly OperandAddress AlwaysOff = new(OperandType.SB, 0);
    private static readonly OperandAddress AlwaysOn = new(OperandType.SB, 1);
    private static readonly OperandAddress PowerUpBit = new(OperandType.SB, 2);

    private readonly IReadOnlyList<IScanStep> _steps;
    private bool _firstScanPending = true;
    private bool _memoryRetained;

    public PlcEngine(PlcMemory memory, IEnumerable<IScanStep> steps)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(steps);
        Memory = memory;
        _steps = steps.ToList();
    }

    public PlcMemory Memory { get; }

    public PlcRunState State { get; private set; } = PlcRunState.Stop;

    public long ScanCount { get; private set; }

    public event EventHandler? ScanCompleted;

    public void Run() => State = PlcRunState.Run;

    public void Stop() => State = PlcRunState.Stop;

    /// <summary>Cold start: clears the memory and sets the first scan bit (SB 2) again.</summary>
    public void Reset()
    {
        Stop();
        Memory.Clear();
        ScanCount = 0;
        _firstScanPending = true;
        _memoryRetained = false;
    }

    /// <summary>
    /// Power failure and return: battery-backed retained memory is kept, the rest is cleared, and the next scan is
    /// the first one (SB 2). The controller stays in STOP until <see cref="Run"/> is called.
    /// </summary>
    public void PowerCycle()
    {
        Stop();
        Memory.ClearVolatile();
        ScanCount = 0;
        _firstScanPending = true;
        _memoryRetained = true;
    }

    public void Scan(TimeSpan elapsed)
    {
        if (State != PlcRunState.Run)
        {
            return;
        }

        // [INTENT AND RATIONALE]
        // SB 0 = always 0, SB 1 = always 1, SB 2 = only the first scan after start (initialization in LAD).
        Memory.SetBit(AlwaysOff, false);
        Memory.SetBit(AlwaysOn, true);
        Memory.SetBit(PowerUpBit, _firstScanPending);

        var context = new ScanContext(elapsed, ScanCount, _firstScanPending, _memoryRetained);
        foreach (var step in _steps)
        {
            step.Execute(Memory, context);
        }

        _firstScanPending = false;
        ScanCount++;
        ScanCompleted?.Invoke(this, EventArgs.Empty);
    }
}
