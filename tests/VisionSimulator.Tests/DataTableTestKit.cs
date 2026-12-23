using System.Buffers.Binary;
using System.IO.Compression;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Tests;

/// <summary>Builders of the Data Tables blocks and of the binary parameters of the ladder blocks, as VisiLogic stores them.</summary>
internal static class DataTableTestKit
{
    public const int ReadRow = 1402;
    public const int WriteRow = 1403;
    public const int FindRow = 1631;
    public const int CopyRows = 1637;

    public const int CodeMb = 1;
    public const int CodeMi = 3;
    public const int CodeMl = 5;
    public const int CodeMf = 7;
    public const int CodeTimer = 11;
    public const int CodeDw = 16;
    public const int CodeConstant = 37;

    /// <summary>Third byte of a column entry that is not an address column.</summary>
    public const byte Plain = 0xFF;

    /// <summary>Column of a test table; the size covers all elements of the cell.</summary>
    public sealed record Column(int Id, int FieldType, int Size, int Elements = 1, bool Project = false);

    /// <summary>Test table.</summary>
    public sealed record Table(int Id, int Rows, params Column[] Columns);

    /// <summary>Column of a row transfer: identifier, operand type code, operand address and the code of an address column.</summary>
    public readonly record struct Transfer(int ColumnId, int OperandCode, int Address, byte Addressed = Plain);

    /// <summary>Operand or constant in the binary parameters.</summary>
    public readonly record struct Value(int Code, int Number)
    {
        public static implicit operator Value(int constant) => new(CodeConstant, constant);

        public static Value Mi(int index) => new(CodeMi, index);
    }

    /// <summary>Row 1 of PLC_DB_Blocks: compressed definitions.</summary>
    public static byte[] Definitions(uint checksum, params Table[] tables)
    {
        var records = tables.Select(Record).ToArray();
        var position = 10 + (4 * tables.Length);
        var data = new List<byte> { (byte)tables.Length };
        AddUInt16(data, position + records.Sum(record => record.Length));
        AddUInt16(data, 0);
        AddUInt32(data, checksum);
        data.Add(0);
        foreach (var record in records)
        {
            AddUInt16(data, position);
            AddUInt16(data, record.Length);
            position += record.Length;
        }

        foreach (var record in records)
        {
            data.AddRange(record);
        }

        return Compress([.. data]);
    }

    public static byte[] Compress(byte[] data)
    {
        using var output = new MemoryStream();
        output.WriteByte(0);
        using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(data);
        }

        var stored = new List<byte>(output.ToArray());
        AddUInt32(stored, DataTableBlock.ComputeAdler32(data));
        if (stored.Count % 2 != 0)
        {
            stored.Add(0);
        }

        return [.. stored];
    }

    /// <summary>Tables read from the stored blocks; without cells all values are zeros.</summary>
    public static DataTableSet Tables(byte[]? cells, params Table[] tables)
    {
        cells ??= new byte[tables.Sum(table => table.Rows * table.Columns.Sum(column => column.Size))];
        var set = DataTableBlock.Read(Definitions(1, tables), cells, out var cellsMatch);
        Assert.True(cellsMatch);
        return set;
    }

    /// <summary>Parameters of "read row" and "write row".</summary>
    public static byte[] RowParameters(int tableId, Value row, params Transfer[] columns)
    {
        var data = new List<byte>();
        AddUInt16(data, 0x64);
        data.AddRange(new byte[14]);
        AddValue(data, row);
        AddUInt16(data, 0);
        AddUInt16(data, columns.Length);
        AddUInt16(data, tableId);
        foreach (var column in columns)
        {
            AddUInt16(data, 0);
            data.Add(0);
            data.Add(column.Addressed);
            AddUInt16(data, column.OperandCode);
            AddUInt32(data, (uint)column.Address);
            AddUInt16(data, 0);
            AddUInt16(data, 3);
            AddUInt16(data, column.ColumnId);
            AddUInt32(data, 0);
        }

        return [.. data];
    }

    /// <summary>Parameters of "copy rows".</summary>
    public static byte[] CopyParameters(int sourceId, Value sourceRow, int targetId, Value targetRow, Value count)
    {
        var data = new List<byte>();
        AddUInt16(data, 0x64);
        data.AddRange(new byte[8]);
        AddUInt16(data, sourceId);
        AddValue(data, sourceRow);
        data.AddRange(new byte[8]);
        AddUInt16(data, targetId);
        AddValue(data, targetRow);
        AddValue(data, count);
        data.AddRange(new byte[6]);
        return [.. data];
    }

    /// <summary>Parameters of "find row"; the limits stand for "Limit Rows".</summary>
    public static byte[] FindParameters(int tableId, int columnId, (Value First, Value Last)? limits = null)
    {
        var data = new byte[36];
        data[0] = 0x64;
        if (limits is { } range)
        {
            data[10] = 1;
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(12), (ushort)range.First.Code);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(14), range.First.Number);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(20), (ushort)range.Last.Code);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(22), range.Last.Number);
        }

        data[34] = (byte)tableId;
        data[35] = (byte)columnId;
        return data;
    }

    private static byte[] Record(Table table)
    {
        var data = new List<byte>();
        AddUInt16(data, table.Columns.Length);
        AddUInt16(data, table.Id);
        AddUInt32(data, (uint)table.Rows);
        foreach (var column in table.Columns)
        {
            AddUInt16(data, column.FieldType);
            AddUInt16(data, column.Size);
            AddUInt16(data, column.Elements);
            AddUInt16(data, column.Id);
            AddUInt16(data, 0);
            data.Add(0);
            data.Add(column.Project ? (byte)1 : (byte)0);
            data.AddRange(new byte[14]);
        }

        // The last column record has no two final bytes.
        data.RemoveRange(data.Count - 2, 2);
        return [.. data];
    }

    private static void AddValue(List<byte> data, Value value)
    {
        AddUInt16(data, value.Code);
        AddUInt32(data, unchecked((uint)value.Number));
    }

    private static void AddUInt16(List<byte> data, int value)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, (ushort)value);
        data.AddRange(bytes);
    }

    private static void AddUInt32(List<byte> data, uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        data.AddRange(bytes);
    }
}
