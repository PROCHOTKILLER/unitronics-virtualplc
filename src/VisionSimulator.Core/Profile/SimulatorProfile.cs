namespace VisionSimulator.Core.Profile;

/// <summary>
/// Simulator project profile (JSON file): controller model and memory layout, initial values and a simple
/// plant simulation (feedbacks from outputs to inputs and analog quantities with a first-order lag).
/// </summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// Behaviour specific to a particular machine is described only by the profile; the engine and the LAD interpreter contain
/// no conditions for any project. Operand addresses are written as text, e.g. <c>"MI 10"</c>, <c>"O 0"</c>.
/// </remarks>
public sealed record SimulatorProfile
{
    /// <summary>Profile name shown in the log.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Base model of the memory layout (a name from <see cref="VisionSimulator.Core.Memory.PlcMemoryLayout.KnownModels"/>).</summary>
    public string Model { get; init; } = "V350";

    /// <summary>Optional override of the operand counts of the base model.</summary>
    public MemoryLayoutOverrides? Memory { get; init; }

    /// <summary>Values written in the first scan after a cold start (RESET), before the ladder.</summary>
    public IReadOnlyList<InitialValueDefinition> InitialValues { get; init; } = [];

    /// <summary>Bit feedbacks with a delay, e.g. contactor output → confirmation input.</summary>
    public IReadOnlyList<DigitalFeedbackDefinition> DigitalFeedback { get; init; } = [];

    /// <summary>Analog quantities approaching a setpoint with a first-order lag (temperature, pressure, AO → AI).</summary>
    public IReadOnlyList<AnalogFollowerDefinition> AnalogFollowers { get; init; } = [];
}

/// <summary>Operand count overrides; an empty field = the base model value.</summary>
public sealed record MemoryLayoutOverrides
{
    public int? Inputs { get; init; }

    public int? Outputs { get; init; }

    public int? MemoryBits { get; init; }

    public int? SystemBits { get; init; }

    public int? FastBits { get; init; }

    public int? MemoryIntegers { get; init; }

    public int? SystemIntegers { get; init; }

    public int? FastIntegers { get; init; }

    public int? MemoryLongs { get; init; }

    public int? SystemLongs { get; init; }

    public int? FastLongs { get; init; }

    public int? DoubleWords { get; init; }

    public int? SystemDoubleWords { get; init; }

    public int? FastDoubleWords { get; init; }

    public int? MemoryFloats { get; init; }

    public int? Timers { get; init; }

    public int? Counters { get; init; }
}

/// <summary>Initial operand value (bit: 0/1, register: number, MF: floating-point number).</summary>
public sealed record InitialValueDefinition
{
    public string Address { get; init; } = string.Empty;

    public double Value { get; init; }
}

/// <summary>The target bit follows the source bit after the on / off delay elapses.</summary>
public sealed record DigitalFeedbackDefinition
{
    public string Source { get; init; } = string.Empty;

    public string Target { get; init; } = string.Empty;

    public double OnDelayMs { get; init; }

    public double OffDelayMs { get; init; }

    /// <summary>Negation: target bit = NOT source (e.g. the NC contact of a limit switch).</summary>
    public bool Invert { get; init; }
}

/// <summary>
/// The target register approaches a setpoint: from a bit (<see cref="SourceBit"/>: <see cref="OnValue"/> / <see cref="OffValue"/>)
/// or from a register (<see cref="SourceRegister"/>: <c>Gain · source + Offset</c>). Exactly one source is required.
/// </summary>
public sealed record AnalogFollowerDefinition
{
    public string Target { get; init; } = string.Empty;

    public string? SourceBit { get; init; }

    public double OnValue { get; init; }

    public double OffValue { get; init; }

    public string? SourceRegister { get; init; }

    public double Gain { get; init; } = 1.0;

    public double Offset { get; init; }

    /// <summary>Lag time constant in ms; 0 = the setpoint immediately.</summary>
    public double TimeConstantMs { get; init; }

    public double? Min { get; init; }

    public double? Max { get; init; }
}
