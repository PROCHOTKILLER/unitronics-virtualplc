namespace VisionSimulator.Core.Pcom;

/// <summary>Data of the response to the <c>ID</c> command, derived from the controller model stored in the project.</summary>
/// <remarks>
/// [ALGORITHM AND MATH]
/// Layout: model code (for V350 padded with spaces to 6 characters, <c>49C3</c> without padding), hardware revision
/// (1 character), firmware entry <c>MMMmmmbbT</c> (major version 3, minor 3, build 2, type; B = operating system).
/// [WARNINGS AND CONSEQUENCES]
/// The beginning <c>35R34 B004014</c> and the code <c>49C3</c> were confirmed on a controller. The build number, the absence
/// of other entries (Boot, BinLib) and the codes of other V350 versions are assumed.
/// </remarks>
public static class PcomIdentity
{
    private const string V350Prefix = "V350-35-";
    private const int V350CodeLength = 6;
    private const string HardwareRevision = "B";
    private const string FirmwareVersion = "004014";
    private const string FirmwareBuild = "00";
    private const string OperatingSystemType = "B";

    /// <summary>Data of the <c>ID</c> response, or <c>null</c> for a model with an unknown code.</summary>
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
