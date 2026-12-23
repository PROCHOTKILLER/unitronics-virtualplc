using System.ComponentModel;
using System.Data;
using System.Data.OleDb;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Project;

/// <summary>Result of the Access Database Engine installer (Windows Installer exit code).</summary>
public enum AceInstallResult
{
    Installed,
    InstalledRebootRequired,
    Failed,
}

/// <summary>
/// Detection of the ACE provider and installation of Microsoft Access Database Engine 2016 Redistributable (x64)
/// from the <c>redist</c> directory next to the program.
/// </summary>
public static class AceProviderInstaller
{
    public const string RedistDirectory = "redist";
    public const string InstallerFileName = "accessdatabaseengine_X64.exe";
    public const string ExpectedPublisher = "Microsoft Corporation";

    private const int ErrorSuccess = 0;
    private const int ErrorSuccessRebootRequired = 3010;
    private const int ErrorCancelled = 1223;

    public static string DefaultInstallerPath => Path.Combine(AppContext.BaseDirectory, RedistDirectory, InstallerFileName);

    // [ARCHITECTURE AND ADR]
    // The installer in redist exists only as x64 and applies only to ACE providers; the x86 version uses Jet from Windows.
    public static bool IsInstallerApplicable(string provider, bool is64BitProcess) =>
        is64BitProcess && provider.StartsWith("Microsoft.ACE.", StringComparison.OrdinalIgnoreCase);

    public static AceInstallResult InterpretExitCode(int exitCode) => exitCode switch
    {
        ErrorSuccess => AceInstallResult.Installed,
        ErrorSuccessRebootRequired => AceInstallResult.InstalledRebootRequired,
        _ => AceInstallResult.Failed,
    };

    public static bool IsCancelledByUser(Win32Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception.NativeErrorCode == ErrorCancelled;
    }

    /// <summary>Checks whether the OLE DB provider is registered for the architecture of the current process.</summary>
    public static bool IsProviderRegistered(string provider)
    {
        try
        {
            using var sources = new OleDbEnumerator().GetElements();
            return sources.Rows
                .Cast<DataRow>()
                .Any(r => string.Equals(
                    Convert.ToString(r["SOURCES_NAME"], CultureInfo.InvariantCulture),
                    provider,
                    StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is OleDbException or InvalidOperationException or COMException)
        {
            // [ERROR HANDLING AND EDGE CASES]
            // Damaged provider registry: treated as missing; the attempt to open the database shows the real error.
            return false;
        }
    }

    /// <summary>
    /// Verifies the Authenticode signature of the installer (trusted chain + Microsoft publisher) and runs it
    /// with elevated privileges in <c>/quiet</c> mode.
    /// </summary>
    /// <exception cref="FileNotFoundException">The installer file is missing.</exception>
    /// <exception cref="InvalidDataException">Invalid signature or a publisher other than Microsoft.</exception>
    /// <exception cref="Win32Exception">UAC refusal (<see cref="IsCancelledByUser"/>) or a start error.</exception>
    public static async Task<(AceInstallResult Result, int ExitCode)> InstallAsync(string installerPath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(installerPath);
        if (!File.Exists(installerPath))
        {
            throw new FileNotFoundException(CoreText.Provider_InstallerMissing, installerPath);
        }

        VerifyPublisherSignature(installerPath);

        // [WARNINGS AND CONSEQUENCES]
        // /quiet is required: with 32-bit Office installed, the x64 installer refuses to install in interactive mode.
        // Starting with "runas" triggers UAC — without administrator consent the driver is not installed.
        var startInfo = new ProcessStartInfo(installerPath, "/quiet")
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = Path.GetDirectoryName(installerPath) ?? AppContext.BaseDirectory,
        };

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException(CoreText.Provider_InstallerNotStarted);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        return (InterpretExitCode(process.ExitCode), process.ExitCode);
    }

    private static void VerifyPublisherSignature(string path)
    {
        // [INTENT AND RATIONALE]
        // A file run with administrator privileges must have a valid Microsoft signature; otherwise swapping the file
        // in the redist directory would allow running arbitrary code as administrator.
        var trust = NativeMethods.VerifyFile(path);
        if (trust != 0)
        {
            throw new InvalidDataException(
                TextFormat.Format(CoreText.Provider_InstallerUnsigned, Path.GetFileName(path), trust));
        }

#pragma warning disable SYSLIB0057 // X509CertificateLoader has no replacement for Authenticode signatures.
        using var signature = X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
        using var signer = new X509Certificate2(signature);
        var publisher = signer.GetNameInfo(X509NameType.SimpleName, forIssuer: false);
        if (!string.Equals(publisher, ExpectedPublisher, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                TextFormat.Format(CoreText.Provider_InstallerPublisher, Path.GetFileName(path), publisher, ExpectedPublisher));
        }
    }

    private static class NativeMethods
    {
        private const uint WtdUiNone = 2;
        private const uint WtdRevokeNone = 0;
        private const uint WtdChoiceFile = 1;
        private const uint WtdStateActionVerify = 1;
        private const uint WtdStateActionClose = 2;

        // WINTRUST_ACTION_GENERIC_VERIFY_V2
        private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

        [StructLayout(LayoutKind.Sequential)]
        private struct WinTrustFileInfo
        {
            public uint CbStruct;
            public IntPtr FilePath;
            public IntPtr File;
            public IntPtr KnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WinTrustData
        {
            public uint CbStruct;
            public IntPtr PolicyCallbackData;
            public IntPtr SipClientData;
            public uint UiChoice;
            public uint RevocationChecks;
            public uint UnionChoice;
            public IntPtr FileInfo;
            public uint StateAction;
            public IntPtr StateData;
            public IntPtr UrlReference;
            public uint ProvFlags;
            public uint UiContext;
            public IntPtr SignatureSettings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true)]
        private static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref WinTrustData data);

        /// <summary>Returns 0 when the Authenticode signature of the file is valid and the chain is trusted.</summary>
        public static int VerifyFile(string path)
        {
            // [WARNINGS AND CONSEQUENCES]
            // No certificate revocation check (WTD_REVOKE_NONE): workshop stations are sometimes offline,
            // and a CRL check would then fail even though the signature is correct.
            var filePath = Marshal.StringToHGlobalUni(path);
            var fileInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
            try
            {
                var fileInfo = new WinTrustFileInfo { CbStruct = (uint)Marshal.SizeOf<WinTrustFileInfo>(), FilePath = filePath };
                Marshal.StructureToPtr(fileInfo, fileInfoPtr, fDeleteOld: false);

                var data = new WinTrustData
                {
                    CbStruct = (uint)Marshal.SizeOf<WinTrustData>(),
                    UiChoice = WtdUiNone,
                    RevocationChecks = WtdRevokeNone,
                    UnionChoice = WtdChoiceFile,
                    FileInfo = fileInfoPtr,
                    StateAction = WtdStateActionVerify,
                };

                var action = GenericVerifyV2;
                var noWindow = new IntPtr(-1);
                var result = WinVerifyTrust(noWindow, ref action, ref data);

                data.StateAction = WtdStateActionClose;
                _ = WinVerifyTrust(noWindow, ref action, ref data);
                return result;
            }
            finally
            {
                Marshal.FreeHGlobal(fileInfoPtr);
                Marshal.FreeHGlobal(filePath);
            }
        }
    }
}
