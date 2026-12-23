namespace VisionSimulator.Core.Pcom;

/// <summary>Request to control the operation of the simulated controller, raised by the ST and CC* commands.</summary>
public enum PcomControlCommand
{
    /// <summary>Stops the program.</summary>
    Stop = 0,

    /// <summary>Starts the program.</summary>
    Run = 1,

    /// <summary>Initialization (<c>CCI</c>): also clears retained memory.</summary>
    Reset = 2,

    /// <summary>Restart (<c>CCE</c>): the program starts from the beginning, retained memory is kept.</summary>
    Restart = 3,
}
