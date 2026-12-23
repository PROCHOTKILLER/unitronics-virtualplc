namespace VisionSimulator.Core.Pcom;

/// <summary>Recognized PCOM ASCII request frame: unit identifier, command and data (without the checksum).</summary>
public readonly record struct PcomRequest(string UnitId, string Command, string Data);
