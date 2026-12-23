namespace VisionSimulator.Core.Memory;

/// <summary>Cells of the Data Tables during the simulation.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// The RAM area has the byte layout of the controller: tables, rows and ordinary columns one after another, without the
/// "Part of Project" columns. A byte address in it is therefore the same as in the controller.
/// [WARNINGS AND CONSEQUENCES]
/// The class is not thread-safe; access only under <see cref="PlcMemory.SyncRoot"/>.
/// </remarks>
public sealed class DataTableMemory
{
    private byte[] _cells = [];

    /// <summary>Definitions of the loaded project.</summary>
    public DataTableSet Tables { get; private set; } = DataTableSet.Empty;

    /// <summary>The whole RAM area.</summary>
    internal Span<byte> Cells => _cells;

    /// <summary>Takes over the tables of a project with the values stored in it.</summary>
    public void Load(DataTableSet tables)
    {
        ArgumentNullException.ThrowIfNull(tables);
        Tables = tables;
        Reset();
    }

    /// <summary>Restores the values stored in the project.</summary>
    public void Reset() => _cells = Tables.InitialCells.ToArray();

    /// <summary>Whether any cell differs from the value stored in the project.</summary>
    public bool IsChanged => !_cells.AsSpan().SequenceEqual(Tables.InitialCells.Span);

    /// <summary>Copy of the RAM area.</summary>
    public ReadOnlyMemory<byte> Capture() => _cells.AsSpan().ToArray();

    /// <summary>Writes a copy of the RAM area back; false when it comes from tables with a different structure.</summary>
    public bool TryRestore(uint fingerprint, ReadOnlyMemory<byte> cells)
    {
        if (fingerprint != Tables.Fingerprint || cells.Length != _cells.Length)
        {
            return false;
        }

        cells.CopyTo(_cells);
        return true;
    }

    /// <summary>Cell of any column for reading. The row must be within the table.</summary>
    internal ReadOnlySpan<byte> ReadCell(DataTable table, int row, DataTableColumn column) =>
        column.PartOfProject
            ? Tables.ProjectCells.Span.Slice(table.ProjectStart + (row * table.ProjectRowBytes) + column.Offset, column.ByteSize)
            : WriteCell(table, row, column);

    /// <summary>Cell of an ordinary column for writing. The row must be within the table.</summary>
    internal Span<byte> WriteCell(DataTable table, int row, DataTableColumn column) =>
        column.PartOfProject
            ? throw new ArgumentException("A Part of Project column is read-only.", nameof(column))
            : _cells.AsSpan(table.Start + (row * table.RowBytes) + column.Offset, column.ByteSize);
}
