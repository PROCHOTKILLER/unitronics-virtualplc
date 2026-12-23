namespace VisionSimulator.Core.Memory;

/// <summary>Number of operands of each type for the given controller model.</summary>
public sealed record PlcMemoryLayout(
    string Model,
    int Inputs,
    int Outputs,
    int MemoryBits,
    int SystemBits,
    int FastBits,
    int MemoryIntegers,
    int SystemIntegers,
    int FastIntegers,
    int MemoryLongs,
    int SystemLongs,
    int FastLongs,
    int DoubleWords,
    int SystemDoubleWords,
    int FastDoubleWords,
    int MemoryFloats,
    int Timers,
    int Counters)
{
    // [TODO]
    // Verify the counts against the V350-35-RA22 technical documentation (Unitronics reference materials on the desktop)
    // and the Hardware Configuration window in VisiLogic before implementing PCOM (read/write ranges).
    public static PlcMemoryLayout V350 { get; } = new(
        Model: "V350",
        Inputs: 544,
        Outputs: 544,
        MemoryBits: 8192,
        SystemBits: 512,
        FastBits: 1024,
        MemoryIntegers: 4096,
        SystemIntegers: 512,
        FastIntegers: 512,
        MemoryLongs: 512,
        SystemLongs: 56,
        FastLongs: 256,
        DoubleWords: 256,
        SystemDoubleWords: 64,
        FastDoubleWords: 64,
        MemoryFloats: 24,
        Timers: 384,
        Counters: 32);
}
