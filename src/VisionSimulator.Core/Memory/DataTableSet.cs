namespace VisionSimulator.Core.Memory;

/// <summary>VisiLogic field type codes of Data Table columns.</summary>
internal static class DataTableFieldTypes
{
    public const int Bit = 1;
    public const int SignedWord = 2;
    public const int SignedDoubleWord = 3;
    public const int UnsignedDoubleWord = 4;
    public const int Octet = 5;
    public const int Text = 6;
    public const int UnsignedWord = 17;
    public const int Timer = 18;
    public const int Real = 19;
}

/// <summary>Column of a Data Table.</summary>
/// <param name="Id">Column identifier; ladder blocks point to it.</param>
/// <param name="FieldType">VisiLogic field type code.</param>
/// <param name="ByteSize">Size of the whole cell in bytes, with all its elements.</param>
/// <param name="ElementCount">Number of elements in the cell (more than 1 for an array column).</param>
/// <param name="PartOfProject">The column lies in the flash memory with the project, and the ladder cannot write it.</param>
/// <param name="Offset">Position of the cell in the row of its own area (RAM or project).</param>
public sealed record DataTableColumn(int Id, int FieldType, int ByteSize, int ElementCount, bool PartOfProject, int Offset);

/// <summary>Definition of a Data Table and its position in both cell areas.</summary>
/// <param name="Id">Table identifier; ladder blocks point to it.</param>
/// <param name="RowCount">Number of rows; the first one has number 0.</param>
/// <param name="Columns">Columns in project order.</param>
/// <param name="RowBytes">Bytes of one row in the battery-backed RAM.</param>
/// <param name="ProjectRowBytes">Bytes of one row in the project (flash) area.</param>
/// <param name="Start">Position of row 0 in the RAM area.</param>
/// <param name="ProjectStart">Position of row 0 in the project area.</param>
public sealed record DataTable(
    int Id,
    int RowCount,
    IReadOnlyList<DataTableColumn> Columns,
    int RowBytes,
    int ProjectRowBytes,
    int Start,
    int ProjectStart)
{
    /// <summary>Column with the given identifier, or null.</summary>
    public DataTableColumn? FindColumn(int id)
    {
        for (var i = 0; i < Columns.Count; i++)
        {
            if (Columns[i].Id == id)
            {
                return Columns[i];
            }
        }

        return null;
    }
}

/// <summary>Data Tables of a project: definitions and the cell values stored in the project.</summary>
/// <param name="Tables">Tables in project order.</param>
/// <param name="Fingerprint">Checksum of the table structure; retained values fit only the same structure.</param>
/// <param name="InitialCells">Values of the RAM area right after the project is loaded.</param>
/// <param name="ProjectCells">Values of the "Part of Project" columns.</param>
public sealed record DataTableSet(
    IReadOnlyList<DataTable> Tables,
    uint Fingerprint,
    ReadOnlyMemory<byte> InitialCells,
    ReadOnlyMemory<byte> ProjectCells)
{
    /// <summary>A project without Data Tables.</summary>
    public static DataTableSet Empty { get; } = new([], 0, ReadOnlyMemory<byte>.Empty, ReadOnlyMemory<byte>.Empty);

    /// <summary>Table with the given identifier, or null.</summary>
    public DataTable? Find(int id)
    {
        for (var i = 0; i < Tables.Count; i++)
        {
            if (Tables[i].Id == id)
            {
                return Tables[i];
            }
        }

        return null;
    }
}
