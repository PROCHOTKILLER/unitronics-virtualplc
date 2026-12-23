using System.Text;

namespace VisionSimulator.Core.Project;

/// <summary>Font of the HMI displays from the project (the tblFonts table).</summary>
/// <param name="Family">Typeface name, e.g. "MS Sans Serif"; empty when the project gives a disallowed name.</param>
/// <param name="Size">Size (em) in controller screen pixels.</param>
/// <param name="IsBold">Bold.</param>
/// <param name="IsItalic">Italic.</param>
public sealed record HmiFont(string Family, int Size, bool IsBold, bool IsItalic)
{
    private const int MaxSize = 400;
    private const int BoldWeight = 600;

    /// <summary>Creates a font from the table values, or returns null when the size is unusable.</summary>
    /// <param name="faceName">Typeface name: single-byte characters ending with zero; further bytes are buffer garbage.</param>
    /// <param name="height">Height in Windows notation: a negative value means the em size in pixels.</param>
    /// <param name="weight">Weight 100..900.</param>
    /// <param name="isItalic">Italic.</param>
    public static HmiFont? Create(ReadOnlySpan<byte> faceName, int height, int weight, bool isItalic)
    {
        var size = Math.Abs((long)height);
        return size is 0 or > MaxSize
            ? null
            : new HmiFont(DecodeFamily(faceName), (int)size, weight >= BoldWeight, isItalic);
    }

    // [WARNINGS AND CONSEQUENCES]
    // The name goes to WPF, which reads the characters "/", "\", ":" and "#" as a font file location (also a network one),
    // and a comma as a list of typefaces. The project is external data, so only plain typeface names are accepted.
    private static string DecodeFamily(ReadOnlySpan<byte> faceName)
    {
        var end = faceName.IndexOf((byte)0);
        var name = Encoding.Latin1.GetString(end < 0 ? faceName : faceName[..end]).Trim();
        return name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.') ? name : string.Empty;
    }
}
