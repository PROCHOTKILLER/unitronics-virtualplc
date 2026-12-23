namespace VisionSimulator.Core.Hmi;

/// <summary>Default HMI display colors in ARGB (<see cref="uint"/>); <see cref="HmiPalette"/> converts project codes.</summary>
public static class HmiColor
{
    /// <summary>Default display background when the project gives no color.</summary>
    public const uint DefaultBackground = 0xFFE6EBF0;

    /// <summary>Default text and outline color.</summary>
    public const uint DefaultForeground = 0xFF1E232D;

    /// <summary>No fill.</summary>
    public const uint Transparent = 0x00000000;
}
