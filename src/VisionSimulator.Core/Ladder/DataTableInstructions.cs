using System.Buffers.Binary;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Ladder;

/// <summary>Data Table blocks: read row (1402), write row (1403), find row (1631) and copy rows (1637).</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// Every block checks the row, all columns and all operands before the first write, so a wrong row number or operand
/// never leaves a partly copied recipe. The reason goes to the anomalies and the scan goes on.
/// </remarks>
internal static class DataTableInstructions
{
    public const int ReadRowOpcode = 1402;
    public const int WriteRowOpcode = 1403;
    public const int FindRowOpcode = 1631;
    public const int CopyRowsOpcode = 1637;

    private const int RowBlockWidth = 7;
    private const int WordSize = 2;
    private const int DoubleWordSize = 4;
    private const int TimerCellSize = 12;
    private const int TimerPresetOffset = 2;
    private const int BitsPerByte = 8;
    private const int WordBits = 16;
    private const int StackKeyLimit = 256;
    private const long NotFound = -1;
    private const long RowsMissing = -2;

    public static IEnumerable<InstructionDefinition> Definitions()
    {
        yield return Block(ReadRowOpcode, "DT-READ", RowBlockWidth, static (e, x) => TransferRow(e, x, write: false));
        yield return Block(WriteRowOpcode, "DT-WRITE", RowBlockWidth, static (e, x) => TransferRow(e, x, write: true));
        yield return Block(FindRowOpcode, "DT-FIND", InstructionRegistry.ValueBlockWidth, FindRow);
        yield return Block(CopyRowsOpcode, "DT-COPY", RowBlockWidth, CopyRows);
    }

    public static bool IsDataTableBlock(int opcode) =>
        opcode is ReadRowOpcode or WriteRowOpcode or FindRowOpcode or CopyRowsOpcode;

    /// <summary>Parameters of the block; null for other elements and for parameters that could not be read.</summary>
    public static DataTableParameters? Parse(LadderElement element) => element.Type switch
    {
        ReadRowOpcode or WriteRowOpcode => DataTableParameterReader.ReadRowTransfer(element.MoreParams.Span),
        FindRowOpcode => DataTableParameterReader.ReadFindRow(element.MoreParams.Span),
        CopyRowsOpcode => DataTableParameterReader.ReadRowCopy(element.MoreParams.Span),
        _ => null,
    };

    private static InstructionDefinition Block(
        int opcode,
        string name,
        int width,
        Action<CompiledElement, LadderExecution> body) =>
        new(opcode, name, InstructionRole.Action, width, Action: (element, execution, power) =>
        {
            if (!power)
            {
                return;
            }

            if (element.DataTable is null)
            {
                execution.ReportAnomaly(element, CoreText.Ladder_DataTableParameters);
                return;
            }

            body(element, execution);
        });

    private static void TransferRow(CompiledElement element, LadderExecution execution, bool write)
    {
        var parameters = (RowTransferParameters)element.DataTable!;
        if (!TryTable(element, execution, parameters.TableId, out var table)
            || !TryRows(element, execution, table, parameters.Row, 1, out var row))
        {
            return;
        }

        foreach (var item in parameters.Columns)
        {
            if (table.FindColumn(item.ColumnId) is not { } column)
            {
                execution.ReportAnomaly(element, CoreText.Ladder_DataTableMissing);
                return;
            }

            if (CheckColumn(execution.Memory, table, row, column, item, write) is { } reason)
            {
                execution.ReportAnomaly(element, reason);
                return;
            }
        }

        foreach (var item in parameters.Columns)
        {
            var column = table.FindColumn(item.ColumnId)!;
            if (item.AddressedType is { } addressedType)
            {
                CopyAddressed(execution.Memory, table, row, column, item.Operand, addressedType, write);
            }
            else if (write)
            {
                WriteColumn(execution.Memory, table, row, column, item.Operand);
            }
            else
            {
                ReadColumn(execution.Memory, table, row, column, item.Operand);
            }
        }
    }

    /// <summary>Reason why the column cannot be transferred, or null.</summary>
    private static string? CheckColumn(
        PlcMemory memory,
        DataTable table,
        int row,
        DataTableColumn column,
        RowTransferColumn item,
        bool write)
    {
        var elements = ElementCount(column);
        var registerSize = RegisterBytes.Size(item.Operand.Type);
        int operands;
        if (item.AddressedType is { } addressedType)
        {
            if (column.ByteSize < elements * WordSize)
            {
                return CoreText.Ladder_DataTableColumn;
            }

            var cell = memory.DataTables.ReadCell(table, row, column);
            for (var i = 0; i < elements; i++)
            {
                if (!memory.Contains(AddressIn(cell, i, addressedType)))
                {
                    return CoreText.Ladder_OperandInvalid;
                }
            }

            operands = elements;
        }
        else if (write && column.PartOfProject)
        {
            return CoreText.Ladder_DataTableReadOnly;
        }
        else if (!IsCompatible(column, item.Operand.Type))
        {
            return CoreText.Ladder_DataTableColumn;
        }
        else
        {
            operands = column.FieldType == DataTableFieldTypes.Text
                ? (column.ByteSize + registerSize - 1) / registerSize
                : elements;
        }

        return operands == 0 || (memory.Contains(item.Operand) && memory.Contains(VectorInstructions.At(item.Operand, operands - 1)))
            ? null
            : CoreText.Ladder_OperandInvalid;
    }

    // [WARNINGS AND CONSEQUENCES]
    // Only the pairs of column and operand types that VisiLogic creates are executed. Guessing a conversion for another
    // pair would write a value that the controller does not.
    private static bool IsCompatible(DataTableColumn column, OperandType operand) => column.FieldType switch
    {
        DataTableFieldTypes.Bit => operand.IsBit() && column.ByteSize * BitsPerByte >= column.ElementCount,
        DataTableFieldTypes.SignedWord or DataTableFieldTypes.UnsignedWord => IsIntegerRegister(operand) && HasElements(column, WordSize),
        DataTableFieldTypes.SignedDoubleWord or DataTableFieldTypes.UnsignedDoubleWord =>
            IsIntegerRegister(operand) && HasElements(column, DoubleWordSize),
        DataTableFieldTypes.Octet => IsIntegerRegister(operand) && HasElements(column, 1),
        DataTableFieldTypes.Text => IsIntegerRegister(operand),
        DataTableFieldTypes.Timer => operand == OperandType.T && HasElements(column, TimerCellSize),
        DataTableFieldTypes.Real => operand == OperandType.MF && HasElements(column, DoubleWordSize),
        _ => false,
    };

    private static bool IsIntegerRegister(OperandType type) => type != OperandType.MF && RegisterBytes.Size(type) > 0;

    private static bool HasElements(DataTableColumn column, int elementSize) =>
        column.ByteSize == column.ElementCount * elementSize;

    private static int ElementCount(DataTableColumn column) =>
        column.FieldType == DataTableFieldTypes.Text ? 1 : column.ElementCount;

    // [INTENT AND RATIONALE]
    // An address column holds operand numbers. "Read" copies the values of these operands into the vector and "write"
    // copies the vector into them, so one table row describes a whole group of related operands.
    private static void CopyAddressed(
        PlcMemory memory,
        DataTable table,
        int row,
        DataTableColumn column,
        OperandAddress vector,
        OperandType addressedType,
        bool write)
    {
        var cell = memory.DataTables.ReadCell(table, row, column);
        for (var i = 0; i < ElementCount(column); i++)
        {
            var addressed = AddressIn(cell, i, addressedType);
            var operand = VectorInstructions.At(vector, i);
            var (source, target) = write ? (operand, addressed) : (addressed, operand);
            VectorInstructions.WriteInteger(memory, target, VectorInstructions.ReadInteger(memory, source));
        }
    }

    private static OperandAddress AddressIn(ReadOnlySpan<byte> cell, int element, OperandType type) =>
        new(type, BinaryPrimitives.ReadUInt16LittleEndian(cell[(element * WordSize)..]));

    // [ALGORITHM AND MATH]
    // Bits lie from the least significant one. Integers are copied as raw low bytes: a shorter value goes to the lower
    // bytes of the register, a longer one is cut. A floating-point cell has its high 16-bit word first.
    private static void ReadColumn(PlcMemory memory, DataTable table, int row, DataTableColumn column, OperandAddress start)
    {
        var cell = memory.DataTables.ReadCell(table, row, column);
        if (column.FieldType == DataTableFieldTypes.Text)
        {
            var first = (long)start.Index * RegisterBytes.Size(start.Type);
            for (var i = 0; i < cell.Length; i++)
            {
                RegisterBytes.WriteByte(memory, start.Type, first + i, cell[i]);
            }

            return;
        }

        for (var i = 0; i < column.ElementCount; i++)
        {
            var operand = VectorInstructions.At(start, i);
            switch (column.FieldType)
            {
                case DataTableFieldTypes.Bit:
                    memory.SetBit(operand, (cell[i / BitsPerByte] & (1 << (i % BitsPerByte))) != 0);
                    break;
                case DataTableFieldTypes.Timer:
                    memory.GetTimer(operand.Index).LoadPreset(
                        BinaryPrimitives.ReadUInt32LittleEndian(cell[((i * TimerCellSize) + TimerPresetOffset)..]));
                    break;
                case DataTableFieldTypes.Real:
                    RegisterBytes.WriteRaw(memory, operand, SwapWords(BinaryPrimitives.ReadUInt32LittleEndian(cell[(i * DoubleWordSize)..])));
                    break;
                default:
                    var size = column.ByteSize / column.ElementCount;
                    RegisterBytes.WriteRaw(memory, operand, ReadLittleEndian(cell.Slice(i * size, size)));
                    break;
            }
        }
    }

    private static void WriteColumn(PlcMemory memory, DataTable table, int row, DataTableColumn column, OperandAddress start)
    {
        var cell = memory.DataTables.WriteCell(table, row, column);
        if (column.FieldType == DataTableFieldTypes.Text)
        {
            var first = (long)start.Index * RegisterBytes.Size(start.Type);
            for (var i = 0; i < cell.Length; i++)
            {
                cell[i] = RegisterBytes.ReadByte(memory, start.Type, first + i);
            }

            return;
        }

        for (var i = 0; i < column.ElementCount; i++)
        {
            var operand = VectorInstructions.At(start, i);
            switch (column.FieldType)
            {
                case DataTableFieldTypes.Bit:
                    var mask = (byte)(1 << (i % BitsPerByte));
                    ref var target = ref cell[i / BitsPerByte];
                    target = memory.GetBit(operand) ? (byte)(target | mask) : (byte)(target & ~mask);
                    break;
                case DataTableFieldTypes.Timer:
                    // The meaning of the other bytes of a timer cell is not known, so they stay unchanged.
                    var preset = (uint)Math.Clamp(memory.GetTimer(operand.Index).Preset, 0, uint.MaxValue);
                    BinaryPrimitives.WriteUInt32LittleEndian(cell[((i * TimerCellSize) + TimerPresetOffset)..], preset);
                    break;
                case DataTableFieldTypes.Real:
                    BinaryPrimitives.WriteUInt32LittleEndian(
                        cell[(i * DoubleWordSize)..], SwapWords(RegisterBytes.ReadRaw(memory, operand)));
                    break;
                default:
                    var size = column.ByteSize / column.ElementCount;
                    WriteLittleEndian(cell.Slice(i * size, size), RegisterBytes.ReadRaw(memory, operand));
                    break;
            }
        }
    }

    private static uint SwapWords(uint value) => uint.RotateLeft(value, WordBits);

    private static uint ReadLittleEndian(ReadOnlySpan<byte> bytes)
    {
        var value = 0u;
        for (var i = bytes.Length - 1; i >= 0; i--)
        {
            value = (value << BitsPerByte) | bytes[i];
        }

        return value;
    }

    private static void WriteLittleEndian(Span<byte> bytes, uint value)
    {
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = unchecked((byte)(value >> (i * BitsPerByte)));
        }
    }

    private static void CopyRows(CompiledElement element, LadderExecution execution)
    {
        var parameters = (RowCopyParameters)element.DataTable!;
        var count = execution.ReadLong(parameters.Count);
        if (count <= 0)
        {
            return;
        }

        if (!TryTable(element, execution, parameters.SourceTableId, out var source)
            || !TryTable(element, execution, parameters.TargetTableId, out var target)
            || !TryRows(element, execution, source, parameters.SourceRow, count, out var sourceRow)
            || !TryRows(element, execution, target, parameters.TargetRow, count, out var targetRow))
        {
            return;
        }

        if (source.RowBytes != target.RowBytes)
        {
            execution.ReportAnomaly(element, CoreText.Ladder_DataTableRowSize);
            return;
        }

        // Span.CopyTo handles overlapping ranges, so shifting the rows of a log by one keeps all of them.
        var length = (int)count * source.RowBytes;
        var cells = execution.Memory.DataTables.Cells;
        cells.Slice(source.Start + (sourceRow * source.RowBytes), length)
            .CopyTo(cells[(target.Start + (targetRow * target.RowBytes))..]);
    }

    // Operands: 0 = start of the vector with the value to find, 1 = number of the found row (-1 = not found, -2 = the
    // limits give no rows of the table).
    private static void FindRow(CompiledElement element, LadderExecution execution)
    {
        var parameters = (FindRowParameters)element.DataTable!;
        if (!VectorInstructions.HasOperands(element, execution, 2)
            || !TryTable(element, execution, parameters.TableId, out var table))
        {
            return;
        }

        if (table.FindColumn(parameters.ColumnId) is not { } column)
        {
            execution.ReportAnomaly(element, CoreText.Ladder_DataTableMissing);
            return;
        }

        var start = element.Operands[0];
        if (!start.IsMemory || !IsIntegerRegister(start.Address.Type) || column.FieldType is DataTableFieldTypes.Real or DataTableFieldTypes.Timer)
        {
            execution.ReportAnomaly(element, CoreText.Ladder_DataTableColumn);
            return;
        }

        if (!RegisterBytes.TryByteRange(element, execution, start, 0, column.ByteSize, out var first))
        {
            return;
        }

        Span<byte> key = column.ByteSize <= StackKeyLimit ? stackalloc byte[column.ByteSize] : new byte[column.ByteSize];
        for (var i = 0; i < key.Length; i++)
        {
            key[i] = RegisterBytes.ReadByte(execution.Memory, start.Address.Type, first + i);
        }

        // [INTENT AND RATIONALE]
        // The vendor help gives -2 when "the row is not found", with a first row above the last one as the example. A limit
        // outside the table is treated in the same way.
        long firstRow = 0;
        long lastRow = table.RowCount - 1;
        var hasRows = true;
        if (parameters.Limits is { } limits)
        {
            firstRow = execution.ReadLong(limits.First);
            lastRow = execution.ReadLong(limits.Last);
            hasRows = firstRow >= 0 && firstRow <= lastRow && lastRow < table.RowCount;
        }

        var found = hasRows
            ? FindFirst(execution.Memory.DataTables, table, column, key, (int)firstRow, (int)lastRow)
            : RowsMissing;
        execution.WriteLong(element, element.Operands[1], found);
    }

    private static long FindFirst(
        DataTableMemory tables,
        DataTable table,
        DataTableColumn column,
        ReadOnlySpan<byte> key,
        int firstRow,
        int lastRow)
    {
        // [ALGORITHM AND MATH]
        // A text ends at the first zero byte; the bytes after it do not take part in the comparison.
        var end = column.FieldType == DataTableFieldTypes.Text ? key.IndexOf((byte)0) : -1;
        var compared = end < 0 ? key : key[..(end + 1)];
        for (var row = firstRow; row <= lastRow; row++)
        {
            if (tables.ReadCell(table, row, column).StartsWith(compared))
            {
                return row;
            }
        }

        return NotFound;
    }

    private static bool TryTable(CompiledElement element, LadderExecution execution, int id, out DataTable table)
    {
        table = execution.Memory.DataTables.Tables.Find(id)!;
        if (table is not null)
        {
            return true;
        }

        execution.ReportAnomaly(element, CoreText.Ladder_DataTableMissing);
        return false;
    }

    private static bool TryRows(
        CompiledElement element,
        LadderExecution execution,
        DataTable table,
        CompiledOperand start,
        long count,
        out int first)
    {
        var row = execution.ReadLong(start);
        if (row >= 0 && count <= table.RowCount && row <= table.RowCount - count)
        {
            first = (int)row;
            return true;
        }

        first = 0;
        execution.ReportAnomaly(element, CoreText.Ladder_DataTableRow);
        return false;
    }
}
