using System.Buffers.Binary;
using System.IO.Compression;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Project;

/// <summary>Reads the Data Tables blocks of a VisiLogic project (PLC_DB_Blocks table, little-endian).</summary>
/// <remarks>
/// [ALGORITHM AND MATH]
/// Row 1 = definitions: 0x00, raw deflate, Adler-32 of the decompressed data, one 0x00 when the length would be odd.
/// Decompressed: a header of 10 bytes, 4 bytes per table (record offset and length), table records, then texts.
/// Row 2 = uncompressed cells: table → row → column, ordinary and "Part of Project" columns in column order.
/// </remarks>
internal static class DataTableBlock
{
    /// <summary>Limit of the decompressed definitions and of all cells; the largest controller has about 0.4 MB.</summary>
    public const int MaxBytes = 1024 * 1024;

    private const int HeaderSize = 10;
    private const int TableEntrySize = 4;
    private const int TableHeaderSize = 8;
    private const int ColumnSize = 26;
    private const int ColumnTailSize = 2;
    private const int TrailerSize = 4;

    /// <summary>Builds the tables from the stored rows 1 (definitions) and 2 (cells).</summary>
    /// <param name="storedDefinitions">Content of row 1.</param>
    /// <param name="storedCells">Content of row 2.</param>
    /// <param name="cellsMatch">False when row 2 does not fit the definitions; the cells are then zeros.</param>
    /// <exception cref="InvalidDataException">The definitions are damaged or the tables are too large.</exception>
    public static DataTableSet Read(byte[] storedDefinitions, byte[] storedCells, out bool cellsMatch)
    {
        var data = Decompress(storedDefinitions);
        Require(data.Length >= HeaderSize);
        var tableCount = data[0];
        int headerLength = ReadUInt16(data, 1);
        var fingerprint = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(5));
        var position = HeaderSize + (TableEntrySize * tableCount);
        Require(headerLength >= position && headerLength <= data.Length);

        var tables = new List<DataTable>(tableCount);
        long cellBytes = 0;
        long projectBytes = 0;
        for (var t = 0; t < tableCount; t++)
        {
            var entry = HeaderSize + (TableEntrySize * t);
            int length = ReadUInt16(data, entry + 2);
            Require(ReadUInt16(data, entry) == position && length >= TableHeaderSize && position + length <= headerLength);

            var table = ReadTable(data.AsSpan(position, length), (int)cellBytes, (int)projectBytes, out var rows);

            // [ERROR HANDLING AND EDGE CASES]
            // The row count is a 32-bit number from a file, so the sizes are added as 64-bit numbers and the limit is
            // checked before anything is allocated.
            cellBytes += rows * table.RowBytes;
            projectBytes += rows * table.ProjectRowBytes;
            if (rows > MaxBytes || cellBytes + projectBytes > MaxBytes)
            {
                throw new InvalidDataException(TextFormat.Format(CoreText.Project_DataTablesTooLarge, MaxBytes));
            }

            tables.Add(table);
            position += length;
        }

        Require(position == headerLength);

        var cells = new byte[cellBytes];
        var projectCells = new byte[projectBytes];
        cellsMatch = storedCells.Length == cells.Length + projectCells.Length;
        if (cellsMatch)
        {
            SplitCells(tables, storedCells, cells, projectCells);
        }

        return new DataTableSet(tables, fingerprint, cells, projectCells);
    }

    private static DataTable ReadTable(ReadOnlySpan<byte> record, int start, int projectStart, out long rows)
    {
        int columnCount = BinaryPrimitives.ReadUInt16LittleEndian(record);
        int id = BinaryPrimitives.ReadUInt16LittleEndian(record[2..]);
        rows = BinaryPrimitives.ReadUInt32LittleEndian(record[4..]);

        // The last column record has no two final bytes.
        Require(columnCount > 0 && record.Length == TableHeaderSize + (ColumnSize * columnCount) - ColumnTailSize);

        var columns = new DataTableColumn[columnCount];
        var rowBytes = 0;
        var projectRowBytes = 0;
        for (var c = 0; c < columnCount; c++)
        {
            var column = record[(TableHeaderSize + (ColumnSize * c))..];
            int byteSize = BinaryPrimitives.ReadUInt16LittleEndian(column[2..]);
            var partOfProject = column[11] != 0;
            columns[c] = new DataTableColumn(
                BinaryPrimitives.ReadUInt16LittleEndian(column[6..]),
                BinaryPrimitives.ReadUInt16LittleEndian(column),
                byteSize,
                BinaryPrimitives.ReadUInt16LittleEndian(column[4..]),
                partOfProject,
                partOfProject ? projectRowBytes : rowBytes);
            if (partOfProject)
            {
                projectRowBytes += byteSize;
            }
            else
            {
                rowBytes += byteSize;
            }
        }

        return new DataTable(id, (int)Math.Min(rows, int.MaxValue), columns, rowBytes, projectRowBytes, start, projectStart);
    }

    private static void SplitCells(List<DataTable> tables, byte[] stored, byte[] cells, byte[] projectCells)
    {
        var source = 0;
        var target = 0;
        var projectTarget = 0;
        foreach (var table in tables)
        {
            for (var row = 0; row < table.RowCount; row++)
            {
                foreach (var column in table.Columns)
                {
                    var cell = stored.AsSpan(source, column.ByteSize);
                    source += column.ByteSize;
                    if (column.PartOfProject)
                    {
                        cell.CopyTo(projectCells.AsSpan(projectTarget));
                        projectTarget += column.ByteSize;
                    }
                    else
                    {
                        cell.CopyTo(cells.AsSpan(target));
                        target += column.ByteSize;
                    }
                }
            }
        }
    }

    // [ERROR HANDLING AND EDGE CASES]
    // The block comes from a file: the output is limited, so a small damaged block cannot fill the memory.
    private static byte[] Decompress(byte[] stored)
    {
        Require(stored.Length > 1 + TrailerSize && stored[0] == 0);
        using var output = new MemoryStream();
        try
        {
            using var input = new MemoryStream(stored, 1, stored.Length - 1, writable: false);
            using var deflate = new DeflateStream(input, CompressionMode.Decompress);
            var buffer = new byte[4096];
            int read;
            while ((read = deflate.Read(buffer, 0, buffer.Length)) > 0)
            {
                Require(output.Length + read <= MaxBytes);
                output.Write(buffer, 0, read);
            }
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException(CoreText.Project_DataTablesDamaged, ex);
        }

        var data = output.ToArray();
        Require(HasValidTrailer(stored, data));
        return data;
    }

    private static bool HasValidTrailer(byte[] stored, byte[] data)
    {
        var expected = ComputeAdler32(data);
        var end = stored.Length - TrailerSize;
        return BinaryPrimitives.ReadUInt32LittleEndian(stored.AsSpan(end)) == expected
            || (stored[^1] == 0 && BinaryPrimitives.ReadUInt32LittleEndian(stored.AsSpan(end - 1)) == expected);
    }

    // [ALGORITHM AND MATH]
    // Adler-32 as in RFC 1950, but VisiLogic stores the value little-endian.
    internal static uint ComputeAdler32(ReadOnlySpan<byte> data)
    {
        const uint Modulus = 65521;
        uint low = 1;
        uint high = 0;
        foreach (var value in data)
        {
            low = (low + value) % Modulus;
            high = (high + low) % Modulus;
        }

        return (high << 16) | low;
    }

    private static ushort ReadUInt16(byte[] data, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset));

    private static void Require(bool condition)
    {
        if (!condition)
        {
            throw new InvalidDataException(CoreText.Project_DataTablesDamaged);
        }
    }
}
