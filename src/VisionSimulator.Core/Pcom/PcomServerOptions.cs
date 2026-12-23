using System.Net;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Pcom;

/// <summary>PCOM server settings (the <c>Pcom</c> section in appsettings.json).</summary>
public sealed class PcomServerOptions
{
    public const string SectionName = "Pcom";

    /// <summary>Whether the PCOM server is started together with the application.</summary>
    public bool Enabled { get; set; } = true;

    // [WARNINGS AND CONSEQUENCES]
    // PCOM has no authentication: anyone who can reach the port reads and writes the simulator memory.
    // By default it listens only on loopback; a LAN address is set deliberately in appsettings.Local.json.
    public string BindAddress { get; set; } = "127.0.0.1";

    /// <summary>Maximum PCOM frame length (bytes); a longer frame ends the connection.</summary>
    public const int MaxFrameLength = 4096;

    /// <summary>TCP port; 0 means a port assigned by the system (read it from <c>PcomServer.LocalEndPoint</c>).</summary>
    public int Port { get; set; } = 20256;

    /// <summary>Maximum number of concurrent clients; further connections are closed immediately.</summary>
    public int MaxClients { get; set; } = 4;

    /// <summary>Connection idle time in seconds after which the server closes it; 0 disables the limit.</summary>
    public int IdleTimeoutSeconds { get; set; } = 60;

    /// <summary>
    /// Fixed data of the <c>ID</c> response; empty = by the model from the loaded project, and without one <c>virtual</c>.
    /// </summary>
    public string? PlcName { get; set; }

    public IPEndPoint ToEndPoint()
    {
        if (!IPAddress.TryParse(BindAddress, out var address))
        {
            throw new InvalidOperationException(TextFormat.Format(CoreText.Net_BindAddressInvalid, "Pcom:BindAddress", BindAddress));
        }

        if (Port is < 0 or > 65535)
        {
            throw new InvalidOperationException(TextFormat.Format(CoreText.Net_OptionOutOfRange, "Pcom:Port", Port, 65535));
        }

        return new IPEndPoint(address, Port);
    }
}
