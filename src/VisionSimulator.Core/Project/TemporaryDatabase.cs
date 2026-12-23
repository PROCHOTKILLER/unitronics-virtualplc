using System.IO.Compression;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Project;

internal enum ProjectContainerKind
{
    Unknown,
    Zip,
    JetDatabase,
}

/// <summary>Copy of the project Jet database in a temporary directory; deleted on Dispose.</summary>
internal sealed class TemporaryDatabase : IDisposable
{
    internal const string PreferredEntryName = "Current_OPLC.udb";
    internal const long MaxDatabaseBytes = 512L * 1024 * 1024;

    private readonly string _directory;

    private TemporaryDatabase(string directory, string path)
    {
        _directory = directory;
        FilePath = path;
    }

    public string FilePath { get; }

    // [INTENT AND RATIONALE]
    // Jet locks an open file (.ldb) and does not read from a ZIP. We always work on a private copy, so the project
    // can be open in VisiLogic at the same time, and the original is never modified.
    public static TemporaryDatabase Create(string sourcePath)
    {
        var directory = Path.Combine(Path.GetTempPath(), "VisionSimulator", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var target = Path.Combine(directory, "project.udb");

        try
        {
            using var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            switch (Detect(source))
            {
                case ProjectContainerKind.Zip:
                    ExtractDatabase(source, target);
                    break;
                case ProjectContainerKind.JetDatabase:
                    using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        source.CopyTo(output);
                    }

                    break;
                default:
                    throw new InvalidDataException(TextFormat.Format(CoreText.Project_NotVisiLogic, Path.GetFileName(sourcePath)));
            }

            return new TemporaryDatabase(directory, target);
        }
        catch
        {
            TryDeleteDirectory(directory);
            throw;
        }
    }

    public void Dispose() => TryDeleteDirectory(_directory);

    /// <summary>Recognizes the container by its signature; the stream position returns to the start.</summary>
    internal static ProjectContainerKind Detect(Stream stream)
    {
        Span<byte> header = stackalloc byte[4];
        stream.Position = 0;
        var read = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        stream.Position = 0;

        if (read < header.Length)
        {
            return ProjectContainerKind.Unknown;
        }

        return header switch
        {
            [0x50, 0x4B, 0x03, 0x04] => ProjectContainerKind.Zip,
            [0x00, 0x01, 0x00, 0x00] => ProjectContainerKind.JetDatabase,
            _ => ProjectContainerKind.Unknown,
        };
    }

    /// <summary>Selects the database entry: Current_OPLC.udb, or if missing, the first *.udb file.</summary>
    internal static ZipArchiveEntry? SelectDatabaseEntry(ZipArchive archive) =>
        archive.Entries.FirstOrDefault(e => string.Equals(e.Name, PreferredEntryName, StringComparison.OrdinalIgnoreCase))
        ?? archive.Entries.FirstOrDefault(e => e.Name.EndsWith(".udb", StringComparison.OrdinalIgnoreCase));

    private static void ExtractDatabase(Stream source, string target)
    {
        using var archive = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true);
        var entry = SelectDatabaseEntry(archive)
            ?? throw new InvalidDataException(CoreText.Project_NoDatabase);

        // [WARNINGS AND CONSEQUENCES]
        // The entry name is used only for selection; the target file has a fixed path (no Zip Slip).
        // The size limit protects against an archive that would fill the disk after extraction.
        if (entry.Length > MaxDatabaseBytes)
        {
            throw new InvalidDataException(TextFormat.Format(CoreText.Project_DatabaseTooLarge, entry.Length, MaxDatabaseBytes));
        }

        using var input = entry.Open();
        using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        input.CopyTo(output);
    }

    private static void TryDeleteDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (IOException)
        {
            // [ERROR HANDLING AND EDGE CASES]
            // Jet may hold the .ldb file for a moment after the connection closes; the system removes the rest from %TEMP%.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
