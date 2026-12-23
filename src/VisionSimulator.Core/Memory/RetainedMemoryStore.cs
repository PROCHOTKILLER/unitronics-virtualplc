using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Memory;

/// <summary>Retained memory file (JSON), separate for each project path.</summary>
public static class RetainedMemoryStore
{
    public const long MaxFileBytes = 16L * 1024 * 1024;

    private const int MaxNameLength = 60;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        RespectNullableAnnotations = true,

        // [ERROR HANDLING AND EDGE CASES]
        // An MF register can contain NaN or infinity (e.g. division by 0); without this option saving ends with an exception.
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary>Path of the memory file for a project: the project name and a hash of its full path.</summary>
    public static string GetFilePath(string directory, string projectPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);

        // [INTENT AND RATIONALE]
        // Project copies in different directories often have the same name, but they are separate controllers.
        // The path hash separates their memory; letter case is ignored because the Windows file system ignores it.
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

    /// <exception cref="InvalidDataException">The content is not a valid memory copy or has an unknown format version.</exception>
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
            throw new InvalidDataException(TextFormat.Format(CoreText.Memory_FileInvalid, ex.Message), ex);
        }

        if (snapshot is null)
        {
            throw new InvalidDataException(CoreText.Memory_FileEmpty);
        }

        return snapshot.Format == RetainedMemorySnapshot.CurrentFormat
            ? snapshot
            : throw new InvalidDataException(TextFormat.Format(CoreText.Memory_FileVersion, snapshot.Format));
    }

    /// <summary>Reads the memory copy or returns null when the file does not exist.</summary>
    /// <exception cref="InvalidDataException">The file is damaged, too large or has an unknown format version.</exception>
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
            : throw new InvalidDataException(CoreText.Memory_FileTooLarge);
    }

    /// <summary>Saves the content from <see cref="Serialize"/>; an interrupted save does not damage the previous file.</summary>
    public static void Save(string path, string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(json);

        if (Path.GetDirectoryName(Path.GetFullPath(path)) is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
        }

        // [WARNINGS AND CONSEQUENCES]
        // The temporary file name contains the process number, because two simulators can have the same project open.
        // The last save then wins, but the file never mixes the content of both processes.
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
