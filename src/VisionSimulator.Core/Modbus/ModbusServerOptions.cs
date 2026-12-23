using System.Net;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Modbus;

/// <summary>Settings of the Modbus TCP server with I/O terminals (the <c>Modbus</c> section in appsettings.json).</summary>
public sealed class ModbusServerOptions
{
    public const string SectionName = "Modbus";

    /// <summary>Whether the Modbus TCP server is started together with the application.</summary>
    public bool Enabled { get; set; } = true;

    // [WARNINGS AND CONSEQUENCES]
    // Modbus TCP has no authentication: anyone who can reach the port controls the simulator inputs.
    // By default it listens only on loopback; a LAN address is set deliberately in appsettings.Local.json.
    public string BindAddress { get; set; } = "127.0.0.1";

    /// <summary>TCP port; 0 means a port assigned by the system (read it from <c>ModbusTcpServer.LocalEndPoint</c>).</summary>
    public int Port { get; set; } = 502;

    /// <summary>Maximum number of concurrent clients; further connections are closed immediately.</summary>
    public int MaxClients { get; set; } = 4;

    // [INTENT AND RATIONALE]
    // A client may write only sensor changes, so silence does not mean a broken link, and closing it
    // would reset the inputs to zero. Dead connections are detected by TCP keep-alive.
    /// <summary>Connection idle time in seconds after which the server closes it; 0 disables the limit.</summary>
    public int IdleTimeoutSeconds { get; set; }

    /// <summary>
    /// Modbus register value that corresponds to the end of the analog signal range (10 V or 20 mA);
    /// 1000 = a 0–10 V signal multiplied by 100. A value of 0 disables conversion and passes the raw register value.
    /// </summary>
    public int AnalogFullScale { get; set; } = 1000;

    public IPEndPoint ToEndPoint()
    {
        if (!IPAddress.TryParse(BindAddress, out var address))
        {
            throw new InvalidOperationException(TextFormat.Format(CoreText.Net_BindAddressInvalid, "Modbus:BindAddress", BindAddress));
        }

        if (Port is < 0 or > 65535)
        {
            throw new InvalidOperationException(TextFormat.Format(CoreText.Net_OptionOutOfRange, "Modbus:Port", Port, 65535));
        }

        if (AnalogFullScale is < 0 or > short.MaxValue)
        {
            throw new InvalidOperationException(TextFormat.Format(CoreText.Net_OptionOutOfRange, "Modbus:AnalogFullScale", AnalogFullScale, short.MaxValue));
        }

        return new IPEndPoint(address, Port);
    }
}
