using System.Net;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Modbus;

/// <summary>
/// Settings of the Modbus TCP port served by the MODBUS function blocks of the ladder program (the <c>ProgramModbus</c>
/// section in appsettings.json).
/// </summary>
public sealed class ProgramModbusOptions
{
    public const string SectionName = "ProgramModbus";

    /// <summary>Whether the port is opened together with the application.</summary>
    public bool Enabled { get; set; } = true;

    // [WARNINGS AND CONSEQUENCES]
    // Modbus TCP has no authentication: anyone who can reach the port reads and writes the simulator memory.
    // By default it listens only on loopback; a LAN address is set deliberately in appsettings.Local.json.
    public string BindAddress { get; set; } = "127.0.0.1";

    // [INTENT AND RATIONALE]
    // The controller uses port 502, which the server with the I/O terminals takes by default. The two address maps are
    // different, so they need separate ports.
    /// <summary>TCP port; 0 means a port assigned by the system (read it from <c>ProgramModbusServer.LocalEndPoint</c>).</summary>
    public int Port { get; set; } = 503;

    /// <summary>Maximum number of concurrent clients; further connections are closed immediately.</summary>
    public int MaxClients { get; set; } = 4;

    /// <summary>Connection idle time in seconds after which the server closes it; 0 disables the limit.</summary>
    public int IdleTimeoutSeconds { get; set; }

    /// <summary>How long a request waits for the program to execute a Scan block; afterwards it is dropped.</summary>
    public int AnswerTimeoutMs { get; set; } = 1000;

    // [ARCHITECTURE AND ADR]
    // Empty by default: the simulator does not connect to the addresses stored in a project, which usually belong to
    // real devices.
    /// <summary>Slaves that the master blocks of the program may reach.</summary>
    public IList<ProgramModbusSlave> Slaves { get; } = [];

    public IPEndPoint ToEndPoint()
    {
        if (!IPAddress.TryParse(BindAddress, out var address))
        {
            throw new InvalidOperationException(TextFormat.Format(CoreText.Net_BindAddressInvalid, "ProgramModbus:BindAddress", BindAddress));
        }

        if (Port is < 0 or > 65535)
        {
            throw new InvalidOperationException(TextFormat.Format(CoreText.Net_OptionOutOfRange, "ProgramModbus:Port", Port, 65535));
        }

        if (AnswerTimeoutMs is < 0 or > 60_000)
        {
            throw new InvalidOperationException(TextFormat.Format(CoreText.Net_OptionOutOfRange, "ProgramModbus:AnswerTimeoutMs", AnswerTimeoutMs, 60_000));
        }

        return new IPEndPoint(address, Port);
    }
}
