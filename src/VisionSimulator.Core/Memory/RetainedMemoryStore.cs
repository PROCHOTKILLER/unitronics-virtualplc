using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VisionSimulator.Core.Memory;

/// <summary>Plik pamięci podtrzymywanej (JSON), osobny dla każdej ścieżki projektu.</summary>
public static class RetainedMemoryStore
{
    public const long MaxFileBytes = 16L * 1024 * 1024;

    private const int MaxNameLength = 60;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        RespectNullableAnnotations = true,

        // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
        // Rejestr MF może zawierać NaN lub nieskończoność (np. dzielenie przez 0); bez tej opcji zapis kończy się wyjątkiem.
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary>Ścieżka pliku pamięci dla projektu: nazwa projektu i skrót jego pełnej ścieżki.</summary>
    public static string GetFilePath(string directory, string projectPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);

        // [INTENCJA I POWÓD DZIAŁANIA]
        // Kopie projektu w różnych katalogach mają często tę samą nazwę, a są osobnymi sterownikami.
        // Skrót ścieżki rozdziela ich pamięć; wielkość liter pomijamy, bo system plików Windows jej nie rozróżnia.
        var fullPath = Path.GetFullPath(projectPath);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(fullPath.ToUpperInvariant()));
        var name = new StringBuilder(MaxNameLength);
        foreach (var character in Path.GetFileNameWithoutExtension(fullPath))
        {
            if (name.Length == MaxNameLength)
            {
                break;
            }

            name.Append(char.IsAsciiLetterOrDigit(character) || character is '-' or '_' ? character : '_');
        }

        return Path.Combine(directory, $"{name}-{Convert.ToHexString(hash, 0, 8)}.json");
    }

    public static string Serialize(RetainedMemorySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return JsonSerializer.Serialize(snapshot, JsonOptions);
    }

    /// <exception cref="InvalidDataException">Treść nie jest poprawną kopią pamięci albo ma nieznaną wersję formatu.</exception>
    public static RetainedMemorySnapshot Deserialize(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        RetainedMemorySnapshot? snapshot;
        try
        {
            snapshot = JsonSerializer.Deserialize<RetainedMemorySnapshot>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Niepoprawny plik pamięci: {ex.Message}", ex);
        }

        if (snapshot is null)
        {
            throw new InvalidDataException("Plik pamięci jest pusty.");
        }

        return snapshot.Format == RetainedMemorySnapshot.CurrentFormat
            ? snapshot
            : throw new InvalidDataException(
                $"Nieobsługiwana wersja pliku pamięci: {snapshot.Format.ToString(CultureInfo.InvariantCulture)}.");
    }

    /// <summary>Odczytuje kopię pamięci albo zwraca null, gdy plik nie istnieje.</summary>
    /// <exception cref="InvalidDataException">Plik jest uszkodzony, za duży albo ma nieznaną wersję formatu.</exception>
    public static RetainedMemorySnapshot? Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var info = new FileInfo(path);
        if (!info.Exists)
        {
            return null;
        }

        return info.Length <= MaxFileBytes
            ? Deserialize(File.ReadAllText(path))
            : throw new InvalidDataException("Plik pamięci przekracza dozwolony rozmiar.");
    }

    /// <summary>Zapisuje treść z <see cref="Serialize"/>; przerwany zapis nie uszkadza poprzedniego pliku.</summary>
    public static void Save(string path, string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(json);

        if (Path.GetDirectoryName(Path.GetFullPath(path)) is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
        }

        // [OSTRZEŻENIA I KONSEKWENCJE]
        // Nazwa pliku tymczasowego zawiera numer procesu, bo dwa symulatory mogą mieć otwarty ten sam projekt.
        // Zostaje wtedy ostatni zapis, ale plik nigdy nie miesza treści obu procesów.
        var temporary = $"{path}.{Environment.ProcessId.ToString(CultureInfo.InvariantCulture)}.tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(Encoding.UTF8.GetBytes(json));
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }
}
