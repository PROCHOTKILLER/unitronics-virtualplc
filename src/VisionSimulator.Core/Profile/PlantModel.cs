using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Profile;

/// <summary>Validated profile: addresses parsed and checked against the memory layout.</summary>
public sealed record PlantModel(
    string Name,
    PlcMemoryLayout Layout,
    IReadOnlyList<InitialValue> InitialValues,
    IReadOnlyList<DigitalFeedback> DigitalFeedback,
    IReadOnlyList<AnalogFollower> AnalogFollowers)
{
    /// <summary>Whether the profile contains any plant simulation or initial values.</summary>
    public bool HasBehaviour => InitialValues.Count > 0 || DigitalFeedback.Count > 0 || AnalogFollowers.Count > 0;
}

public sealed record InitialValue(OperandAddress Address, double Value);

public sealed record DigitalFeedback(OperandAddress Source, OperandAddress Target, TimeSpan OnDelay, TimeSpan OffDelay, bool Invert);

/// <summary>Compiled analog element; exactly one of <see cref="SourceBit"/> / <see cref="SourceRegister"/> is set.</summary>
public sealed record AnalogFollower(
    OperandAddress Target,
    OperandAddress? SourceBit,
    double OnValue,
    double OffValue,
    OperandAddress? SourceRegister,
    double Gain,
    double Offset,
    TimeSpan TimeConstant,
    double Min,
    double Max);
