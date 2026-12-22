namespace VisionSimulator.Core.Hmi;

/// <summary>Kolory domyślne ekranu HMI w ARGB (<see cref="uint"/>); kody z projektu zamienia <see cref="HmiPalette"/>.</summary>
public static class HmiColor
{
    /// <summary>Domyślne tło ekranu, gdy projekt nie podaje koloru.</summary>
    public const uint DefaultBackground = 0xFFE6EBF0;

    /// <summary>Domyślny kolor tekstu i obrysu.</summary>
    public const uint DefaultForeground = 0xFF1E232D;

    /// <summary>Brak wypełnienia.</summary>
    public const uint Transparent = 0x00000000;
}
