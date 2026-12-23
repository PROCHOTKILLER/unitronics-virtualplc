using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Engine;

/// <summary>One step of the scan cycle (timers, ladder, I/O simulation).</summary>
public interface IScanStep
{
    void Execute(PlcMemory memory, ScanContext context);
}

/// <summary>Data of the current scan cycle passed to every step.</summary>
/// <param name="Elapsed">Time since the previous scan.</param>
/// <param name="ScanNumber">Scan number since the last power-up or RESET.</param>
/// <param name="IsFirstScan">First scan after power-up or RESET (SB 2 = 1).</param>
/// <param name="MemoryRetained">Retained memory survived the last power-off; after RESET it is cleared.</param>
public sealed record ScanContext(TimeSpan Elapsed, long ScanNumber, bool IsFirstScan, bool MemoryRetained = false)
{
    /// <summary>First scan with cleared memory, that is after RESET or after the first project load.</summary>
    public bool IsColdStart => IsFirstScan && !MemoryRetained;
}
