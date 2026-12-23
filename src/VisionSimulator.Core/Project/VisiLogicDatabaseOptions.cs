using System.Data.OleDb;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Project;

/// <summary>Access to the Jet 4.0 databases inside VisiLogic files (the <c>VisiLogicDatabase</c> section).</summary>
public sealed class VisiLogicDatabaseOptions
{
    public const string SectionName = "VisiLogicDatabase";
    public const string JetProvider = "Microsoft.Jet.OLEDB.4.0";
    public const string AceProvider = "Microsoft.ACE.OLEDB.16.0";

    // [ARCHITECTURE AND ADR]
    // Fixed vendor password: VisiLogic protects Jet databases with it in every installation, so it is not a secret
    // of a particular project (user decision 2026-11-25). Configuration can override it.
    public const string DefaultPassword = "UniOpenSesame";

    /// <summary>Password override (appsettings.Local.json / VisiLogicDatabase__Password); empty = <see cref="DefaultPassword"/>.</summary>
    public string? Password { get; set; }

    public bool IsPasswordOverridden => !string.IsNullOrEmpty(Password);

    public string EffectivePassword => IsPasswordOverridden ? Password! : DefaultPassword;

    /// <summary>OLE DB provider name; empty = chosen by process architecture (x86 → Jet 4.0, x64 → ACE 16.0).</summary>
    public string? Provider { get; set; }

    public string ResolveProvider() => ResolveProvider(Provider, Environment.Is64BitProcess);

    // [ARCHITECTURE AND ADR]
    // Jet 4.0 is built into Windows, but only as 32-bit. In x64 the same .mdb/.udb format is read by ACE
    // (Microsoft Access Database Engine 2016 Redistributable x64), which must be installed on the station.
    // The provider name is configurable (e.g. ACE.OLEDB.12.0), so that no particular ACE version is forced.
    public static string ResolveProvider(string? configured, bool is64BitProcess)
    {
        if (string.IsNullOrWhiteSpace(configured))
        {
            return is64BitProcess ? AceProvider : JetProvider;
        }

        var provider = configured.Trim();
        if (is64BitProcess && provider.StartsWith("Microsoft.Jet.", StringComparison.OrdinalIgnoreCase))
        {
            throw new PlatformNotSupportedException(TextFormat.Format(CoreText.Provider_X86Only, provider));
        }

        return provider;
    }

    public OleDbConnection CreateConnection(string databasePath, bool readOnly = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);

        var builder = new OleDbConnectionStringBuilder
        {
            Provider = ResolveProvider(),
            DataSource = databasePath,
        };
        builder["Mode"] = readOnly ? "Share Deny None" : "Share Exclusive";

        // Jet and ACE use the same property name for the database password.
        builder["Jet OLEDB:Database Password"] = EffectivePassword;

        return new OleDbConnection(builder.ConnectionString);
    }

    /// <summary>Creates and opens a connection; turns a missing provider into a readable <see cref="PlatformNotSupportedException"/>.</summary>
    public OleDbConnection OpenConnection(string databasePath, bool readOnly = true)
    {
        var connection = CreateConnection(databasePath, readOnly);
        try
        {
            connection.Open();
            return connection;
        }
        catch (InvalidOperationException ex)
        {
            // [ERROR HANDLING AND EDGE CASES]
            // OleDbConnection.Open() throws InvalidOperationException when the provider is not registered
            // for the process architecture (typically: x64 without ACE installed).
            connection.Dispose();
            var architecture = Environment.Is64BitProcess ? "x64" : "x86";
            throw new PlatformNotSupportedException(
                TextFormat.Format(CoreText.Provider_NotInstalled, ResolveProvider(), architecture),
                ex);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}
