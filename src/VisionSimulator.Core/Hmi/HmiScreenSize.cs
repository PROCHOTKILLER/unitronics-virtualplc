using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Hmi;

/// <summary>HMI panel resolution in pixels; project element coordinates are given in this system.</summary>
/// <param name="Width">Screen width.</param>
/// <param name="Height">Screen height.</param>
public readonly record struct HmiScreenSize(int Width, int Height)
{
    /// <summary>Size assumed when no project is loaded.</summary>
    public static readonly HmiScreenSize Default = new(320, 240);

    // Color panel sizes from the smallest; the screen of an unknown model is chosen from them.
    private static readonly HmiScreenSize[] StandardSizes = [Default, new(480, 272), new(800, 480), new(800, 600)];

    // Start of the model name without hyphens and spaces (e.g. "V1040", "SM70JR20").
    private static readonly (string Prefix, HmiScreenSize Size)[] Models =
    [
        ("V1210", new(800, 600)),
        ("V1040", new(800, 600)),
        ("V700", new(800, 480)),
        ("V570", Default),
        ("V560", Default),
        ("V530", Default),
        ("V430", new(480, 272)),
        ("V350", Default),
        ("V290", Default),
        ("V280", Default),
        ("V260", new(240, 64)),
        ("V230", new(128, 64)),
        ("V130", new(128, 64)),
        ("V120", new(128, 64)),
        ("VCOLOR", Default),
        ("SM70", new(800, 480)),
        ("SM43", new(480, 272)),
        ("SM35", Default),
    ];

    /// <summary>Picks the resolution by controller model, or for an unknown model by the extent of the display elements.</summary>
    /// <param name="controllerModel">Model from the hardware configuration, e.g. "V350-35-RA22" or "V-1040"; may be empty.</param>
    /// <param name="displays">Project displays.</param>
    public static HmiScreenSize Resolve(string? controllerModel, IReadOnlyList<HmiDisplay> displays)
    {
        ArgumentNullException.ThrowIfNull(displays);

        var model = (controllerModel ?? string.Empty)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal);
        foreach (var (prefix, size) in Models)
        {
            if (model.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return size;
            }
        }

        return FromElements(displays);
    }

    // [ERROR HANDLING AND EDGE CASES]
    // A file without a hardware configuration (e.g. a .vld export) gives no model: the smallest standard screen that holds all
    // elements is chosen. The extent is computed in long, because the data may be damaged.
    private static HmiScreenSize FromElements(IReadOnlyList<HmiDisplay> displays)
    {
        long right = 0;
        long bottom = 0;
        foreach (var element in displays.SelectMany(d => d.Elements))
        {
            right = Math.Max(right, (long)element.Xs + element.Dx);
            bottom = Math.Max(bottom, (long)element.Ys + element.Dy);
        }

        foreach (var size in StandardSizes)
        {
            if (right <= size.Width && bottom <= size.Height)
            {
                return size;
            }
        }

        return StandardSizes[^1];
    }
}
