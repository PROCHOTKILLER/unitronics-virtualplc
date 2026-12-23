using System.Buffers.Binary;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Ladder;

/// <summary>Binary parameters (MoreParamsBin) of a Data Table block.</summary>
internal abstract record DataTableParameters
{
    /// <summary>Tables and columns that the block needs; column null = the table as a whole.</summary>
    public abstract IEnumerable<(int TableId, int? ColumnId)> References { get; }
}

/// <summary>Parameters of "read row" and "write row".</summary>
internal sealed record RowTransferParameters(int TableId, CompiledOperand Row, RowTransferColumn[] Columns) : DataTableParameters
{
    public override IEnumerable<(int TableId, int? ColumnId)> References =>
        Columns.Select(column => (TableId, (int?)column.ColumnId)).Prepend((TableId, null));
}

/// <summary>Column of a row transfer with the first operand of its vector.</summary>
/// <param name="ColumnId">Column identifier.</param>
/// <param name="AddressedType">
/// Operand type of an address column: the cell then holds the number of the operand that takes part in the transfer.
/// Null for a column with values.
/// </param>
/// <param name="Operand">First operand of the vector.</param>
internal readonly record struct RowTransferColumn(int ColumnId, OperandType? AddressedType, OperandAddress Operand);

/// <summary>Parameters of "copy rows".</summary>
internal sealed record RowCopyParameters(
    int SourceTableId,
    CompiledOperand SourceRow,
    int TargetTableId,
    CompiledOperand TargetRow,
    CompiledOperand Count) : DataTableParameters
{
    public override IEnumerable<(int TableId, int? ColumnId)> References => [(SourceTableId, null), (TargetTableId, null)];
}

/// <summary>Parameters of "find row".</summary>
/// <param name="TableId">Table identifier.</param>
/// <param name="ColumnId">Column identifier.</param>
/// <param name="Limits">First and last row of the search with "Limit Rows"; null = the whole table.</param>
internal sealed record FindRowParameters(int TableId, int ColumnId, (CompiledOperand First, CompiledOperand Last)? Limits = null)
    : DataTableParameters
{
    public override IEnumerable<(int TableId, int? ColumnId)> References => [(TableId, null), (TableId, ColumnId)];
}

/// <summary>Parses MoreParamsBin of Data Table blocks; null means a missing or an unsupported format.</summary>
/// <remarks>
/// [ALGORITHM AND MATH]
/// Little-endian fields. Row transfer: 28 bytes of the header (marker 0x64, area positions, row sizes, row count, row
/// operand at 16, column count at 24, table at 26) and 20 bytes per column. Copy rows: 46 bytes with the source block at 2,
/// the target block at 18 (both: table at +8, row operand at +10) and the count operand at 34. Find row: 36 bytes with the
/// "Limit Rows" flag at 10, the first row at 12, the last row at 20, the table at 34 and the column at 35.
/// [ARCHITECTURE AND ADR]
/// The positions and sizes in the parameters repeat the table definitions. The tables are looked up by identifier and
/// the definitions decide, so there is one source of the layout.
/// </remarks>
internal static class DataTableParameterReader
{
    private const byte Marker = 0x64;
    private const byte PlainColumn = 0xFF;
    private const int RowHeaderSize = 28;
    private const int RowColumnSize = 20;
    private const int RowCopySize = 46;
    private const int FindRowSize = 36;

    public static RowTransferParameters? ReadRowTransfer(ReadOnlySpan<byte> data)
    {
        if (data.Length < RowHeaderSize || data[0] != Marker)
        {
            return null;
        }

        int count = ReadUInt16(data, 24);
        if (data.Length != RowHeaderSize + (RowColumnSize * count) || ReadOperand(data, 16, 18) is not { } row)
        {
            return null;
        }

        var columns = new RowTransferColumn[count];
        for (var i = 0; i < count; i++)
        {
            var column = data.Slice(RowHeaderSize + (RowColumnSize * i), RowColumnSize);
            if (!TryReadAddressedType(column[3], out var addressedType)
                || !VisiLogicOperandCodes.TryGetOperandType(ReadUInt16(column, 4), out var type))
            {
                return null;
            }

            var operand = new OperandAddress(type, BinaryPrimitives.ReadInt32LittleEndian(column[6..]));
            columns[i] = new RowTransferColumn(ReadUInt16(column, 14), addressedType, operand);
        }

        return new RowTransferParameters(ReadUInt16(data, 26), row, columns);
    }

    public static RowCopyParameters? ReadRowCopy(ReadOnlySpan<byte> data)
    {
        if (data.Length != RowCopySize
            || data[0] != Marker
            || ReadOperand(data, 12, 14) is not { } sourceRow
            || ReadOperand(data, 28, 30) is not { } targetRow
            || ReadOperand(data, 34, 36) is not { } count)
        {
            return null;
        }

        return new RowCopyParameters(ReadUInt16(data, 10), sourceRow, ReadUInt16(data, 26), targetRow, count);
    }

    public static FindRowParameters? ReadFindRow(ReadOnlySpan<byte> data)
    {
        if (data.Length != FindRowSize || data[0] != Marker)
        {
            return null;
        }

        // [ERROR HANDLING AND EDGE CASES]
        // Without a readable range the block is not executed, because searching the whole table could return a wrong row.
        return ReadUInt16(data, 10) switch
        {
            0 => new FindRowParameters(data[34], data[35]),
            1 when ReadOperand(data, 12, 14) is { } first && ReadOperand(data, 20, 22) is { } last =>
                new FindRowParameters(data[34], data[35], (first, last)),
            _ => null,
        };
    }

    private static bool TryReadAddressedType(byte code, out OperandType? type)
    {
        type = null;
        if (code == PlainColumn)
        {
            return true;
        }

        if (!VisiLogicOperandCodes.TryGetOperandType(code, out var known))
        {
            return false;
        }

        type = known;
        return true;
    }

    private static CompiledOperand? ReadOperand(ReadOnlySpan<byte> data, int typeOffset, int valueOffset)
    {
        int code = ReadUInt16(data, typeOffset);
        var value = BinaryPrimitives.ReadInt32LittleEndian(data[valueOffset..]);
        if (VisiLogicOperandCodes.IsConstant(code))
        {
            return code == VisiLogicOperandCodes.FloatConstant
                ? null
                : new CompiledOperand { Kind = ElementOperandKind.Constant, Constant = value };
        }

        return VisiLogicOperandCodes.TryGetOperandType(code, out var type)
            ? new CompiledOperand { Kind = ElementOperandKind.Memory, Address = new OperandAddress(type, value) }
            : null;
    }

    private static ushort ReadUInt16(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
}
