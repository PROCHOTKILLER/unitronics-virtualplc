namespace VisionSimulator.Core.Pcom;

/// <summary>Dane odpowiedzi na polecenie <c>ID</c> wyznaczone z modelu sterownika zapisanego w projekcie.</summary>
/// <remarks>
/// [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
/// Układ: kod modelu (dla V350 dopełniony spacjami do 6 znaków, <c>49C3</c> bez dopełnienia), rewizja sprzętu
/// (1 znak), wpis firmware <c>MMMmmmbbT</c> (wersja główna 3, poboczna 3, kompilacja 2, typ; B = system operacyjny).
/// [OSTRZEŻENIA I KONSEKWENCJE]
/// Na sterowniku potwierdzono początek <c>35R34 B004014</c> oraz kod <c>49C3</c>. Numer kompilacji, brak pozostałych
/// wpisów (Boot, BinLib) i kody innych wersji V350 są przyjęte.
/// </remarks>
public static class PcomIdentity
{
    private const string V350Prefix = "V350-35-";
    private const int V350CodeLength = 6;
    private const string HardwareRevision = "B";
    private const string FirmwareVersion = "004014";
    private const string FirmwareBuild = "00";
    private const string OperatingSystemType = "B";

    /// <summary>Dane odpowiedzi <c>ID</c> albo <c>null</c> dla modelu o nieznanym kodzie.</summary>
    public static string? FromModel(string? controllerModel)
    {
        if (string.IsNullOrWhiteSpace(controllerModel))
        {
            return null;
        }

        var code = CodeOf(controllerModel.Trim().ToUpperInvariant());
        return code is null ? null : code + HardwareRevision + FirmwareVersion + FirmwareBuild + OperatingSystemType;
    }

    private static string? CodeOf(string model)
    {
        if (model is "V570-57-C30" or "V290-19-C30")
        {
            return "49C3";
        }

        if (!model.StartsWith(V350Prefix, StringComparison.Ordinal))
        {
            return null;
        }

        var suffix = model[V350Prefix.Length..];
        var code = "35" + suffix;
        return suffix.Length > 0 && code.Length <= V350CodeLength && suffix.All(char.IsAsciiLetterOrDigit)
            ? code.PadRight(V350CodeLength)
            : null;
    }
}
