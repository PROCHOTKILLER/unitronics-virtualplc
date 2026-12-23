using System.Net;

namespace VisionSimulator.Core.Modbus;

/// <summary>Modbus TCP address of a slave that the master blocks of the program may reach.</summary>
public sealed class ProgramModbusSlave
{
    /// <summary>Slave ID used by the program; for the MODBUS IP blocks the position in the slave list, counted from 0.</summary>
    public int SlaveId { get; set; }

    // [WARNINGS AND CONSEQUENCES]
    // The program under test writes to this address. An address of a real device is set only deliberately.
    public string Host { get; set; } = "127.0.0.1";

    public int Port { get; set; } = 502;

    /// <summary>Unit number of the frames; empty means the Slave ID, and 255 for the MODBUS IP blocks.</summary>
    public int? UnitId { get; set; }

    internal bool IsValid =>
        !string.IsNullOrWhiteSpace(Host)
        && Port is > IPEndPoint.MinPort and <= IPEndPoint.MaxPort
        && UnitId is null or (>= byte.MinValue and <= byte.MaxValue);
}
