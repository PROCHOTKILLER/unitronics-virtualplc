using System.Net;

namespace VisionSimulator.Core.Modbus;

/// <summary>Ustawienia serwera Modbus TCP z zaciskami I/O (sekcja <c>Modbus</c> w appsettings.json).</summary>
public sealed class ModbusServerOptions
{
    public const string SectionName = "Modbus";

    /// <summary>Czy serwer Modbus TCP ma być uruchamiany razem z aplikacją.</summary>
    public bool Enabled { get; set; } = true;

    // [OSTRZEŻENIA I KONSEKWENCJE]
    // Modbus TCP nie ma uwierzytelnienia: każdy, kto dosięgnie portu, steruje wejściami symulatora.
    // Domyślnie nasłuch tylko na pętli zwrotnej; adres LAN ustawia się świadomie w appsettings.Local.json.
    public string BindAddress { get; set; } = "127.0.0.1";

    /// <summary>Port TCP; 0 oznacza port przydzielony przez system (odczyt: <c>ModbusTcpServer.LocalEndPoint</c>).</summary>
    public int Port { get; set; } = 502;

    /// <summary>Maksymalna liczba równoczesnych klientów; kolejne połączenia są zamykane od razu.</summary>
    public int MaxClients { get; set; } = 4;

    // [INTENCJA I POWÓD DZIAŁANIA]
    // Klient może zapisywać tylko zmiany czujników, więc cisza nie oznacza zerwanego łącza, a jego zamknięcie
    // wyzerowałoby wejścia. Martwe połączenia wykrywa TCP keep-alive.
    /// <summary>Czas bezczynności połączenia w sekundach, po którym serwer je zamyka; 0 wyłącza limit.</summary>
    public int IdleTimeoutSeconds { get; set; }

    /// <summary>
    /// Wartość rejestru Modbus odpowiadająca końcowi zakresu sygnału analogowego (10 V lub 20 mA);
    /// 1000 = sygnał 0–10 V pomnożony przez 100. Wartość 0 wyłącza przeliczanie i przekazuje surową wartość rejestru.
    /// </summary>
    public int AnalogFullScale { get; set; } = 1000;

    public IPEndPoint ToEndPoint()
    {
        if (!IPAddress.TryParse(BindAddress, out var address))
        {
            throw new InvalidOperationException($"Modbus:BindAddress '{BindAddress}' nie jest adresem IP.");
        }

        if (Port is < 0 or > 65535)
        {
            throw new InvalidOperationException($"Modbus:Port {Port} poza zakresem 0..65535.");
        }

        if (AnalogFullScale is < 0 or > short.MaxValue)
        {
            throw new InvalidOperationException($"Modbus:AnalogFullScale {AnalogFullScale} poza zakresem 0..{short.MaxValue}.");
        }

        return new IPEndPoint(address, Port);
    }
}
