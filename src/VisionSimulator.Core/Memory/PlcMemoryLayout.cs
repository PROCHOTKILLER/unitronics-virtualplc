namespace VisionSimulator.Core.Memory;

/// <summary>Number of operands of each type for the given controller model.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// The counts come from the technical specifications of the controllers and the operand tables of the VisiLogic help.
/// The models form four groups: Enhanced (color Vision), V130, Standard (older monochrome Vision, without the
/// X operands) and Samba.
/// </remarks>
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
    /// <summary>Enhanced group and the default layout of the simulator.</summary>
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
        MemoryFloats: 64,
        Timers: 384,
        Counters: 32);

    /// <summary>V130: the X operands of the Enhanced group with the smaller memory of the Standard group.</summary>
    public static PlcMemoryLayout V130 { get; } = V350 with
    {
        Model = "V130",
        MemoryBits = 4096,
        MemoryIntegers = 2048,
        MemoryLongs = 256,
        DoubleWords = 64,
        MemoryFloats = 24,
        Timers = 192,
        Counters = 24,
    };

    /// <summary>Standard group: the memory of the V130 without the X operands.</summary>
    public static PlcMemoryLayout V120 { get; } = V130 with
    {
        Model = "V120",
        FastBits = 0,
        FastIntegers = 0,
        FastLongs = 0,
        FastDoubleWords = 0,
    };

    // [WARNINGS AND CONSEQUENCES]
    // The specifications of the Samba controllers do not give the number of I/O and system operands. The counts of the
    // Vision controllers are kept, so that an operand that may exist is not reported as missing.
    public static PlcMemoryLayout SM35 { get; } = V350 with
    {
        Model = "SM35",
        MemoryBits = 512,
        FastBits = 64,
        MemoryIntegers = 256,
        FastIntegers = 32,
        MemoryLongs = 32,
        FastLongs = 16,
        DoubleWords = 32,
        FastDoubleWords = 16,
        MemoryFloats = 24,
        Timers = 32,
        Counters = 16,
    };

    // [WARNINGS AND CONSEQUENCES]
    // The longer name must stand before the shorter one: the V290 exists as a monochrome controller of the Standard group
    // (V290-19-B20) and as a color one of the Enhanced group. Static initializers run in the textual order, so the list
    // must stay below the layouts it uses.
    private static readonly PlcMemoryLayout[] Models =
    [
        V120,
        V130,
        V120 with { Model = "V230" },
        V120 with { Model = "V260" },
        V120 with { Model = "V280" },
        V120 with { Model = "V290-19-B20" },
        V350 with { Model = "V290" },
        V350 with { Model = "V-Color" },
        V350,
        V350 with { Model = "V430" },
        V120 with { Model = "V530" },
        V350 with { Model = "V560" },
        V350 with { Model = "V570" },
        V350 with { Model = "V700" },
        V350 with { Model = "V1040" },
        V350 with { Model = "V1210" },
        SM35,
        SM35 with { Model = "SM43" },
        SM35 with { Model = "SM70" },
    ];

    /// <summary>Layouts of all known models.</summary>
    public static IReadOnlyList<PlcMemoryLayout> KnownModels => Models;

    /// <summary>Layout of the given controller, or null for an unknown model.</summary>
    /// <param name="controllerModel">Model from the hardware configuration, e.g. "V350-35-RA22" or "V-1040"; may be empty.</param>
    public static PlcMemoryLayout? ForController(string? controllerModel)
    {
        var name = Compact(controllerModel ?? string.Empty);
        return Array.Find(Models, layout => name.StartsWith(Compact(layout.Model), StringComparison.OrdinalIgnoreCase));
    }

    private static string Compact(string model) => model
        .Replace("-", string.Empty, StringComparison.Ordinal)
        .Replace(" ", string.Empty, StringComparison.Ordinal);
}
