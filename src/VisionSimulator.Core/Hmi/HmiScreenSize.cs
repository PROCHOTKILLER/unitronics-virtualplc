using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Hmi;

/// <summary>Rozdzielczość panelu HMI w pikselach; współrzędne elementów projektu są podane w tym układzie.</summary>
/// <param name="Width">Szerokość ekranu.</param>
/// <param name="Height">Wysokość ekranu.</param>
public readonly record struct HmiScreenSize(int Width, int Height)
{
    /// <summary>Rozmiar przyjmowany bez wczytanego projektu.</summary>
    public static readonly HmiScreenSize Default = new(320, 240);

    // Rozmiary paneli kolorowych od najmniejszego; z nich dobierany jest ekran nieznanego modelu.
    private static readonly HmiScreenSize[] StandardSizes = [Default, new(480, 272), new(800, 480), new(800, 600)];

    // Początek nazwy modelu bez myślników i spacji (np. „V1040”, „SM70JR20”).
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

    /// <summary>Dobiera rozdzielczość do modelu sterownika, a dla nieznanego modelu do zasięgu elementów ekranów.</summary>
    /// <param name="controllerModel">Model z konfiguracji sprzętu, np. „V350-35-RA22” albo „V-1040”; może być pusty.</param>
    /// <param name="displays">Ekrany projektu.</param>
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

    // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
    // Plik bez konfiguracji sprzętu (np. eksport .vld) nie podaje modelu: wybieramy najmniejszy standardowy ekran,
    // w którym mieszczą się wszystkie elementy. Zasięg liczony jest w long, bo dane mogą być uszkodzone.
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
