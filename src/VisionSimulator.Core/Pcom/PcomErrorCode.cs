namespace VisionSimulator.Core.Pcom;

/// <summary>Error codes returned in the <c>/E</c> response of the PCOM server (two hex digits).</summary>
public enum PcomErrorCode : byte
{
    None = 0,
    BadFrame = 1,
    BadChecksum = 2,
    UnknownCommand = 3,
    Unsupported = 4,
    BadParameters = 5,
    AddressOutOfRange = 6,
}
