using System.Globalization;
using VisionSimulator.Core.Compatibility;
using VisionSimulator.Core.Ladder;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;
using static VisionSimulator.Tests.DataTableTestKit;
using static VisionSimulator.Tests.LadderTestKit;

namespace VisionSimulator.Tests;

/// <summary>Data Table blocks in the ladder: read, write, find and copy rows.</summary>
public sealed class DataTableInstructionTests
{
    private const int Coil = 204;
    private const int RecipeId = 3;
    private const int BitColumn = 0;
    private const int WordColumn = 1;
    private const int DoubleColumn = 2;
    private const int OctetColumn = 3;
    private const int TextColumn = 4;
    private const int TimerColumn = 5;
    private const int RealColumn = 6;

    /// <summary>One column of every type; 10 bits, 2 words, 1 double word, 1 byte, 5 characters, 1 timer, 1 float.</summary>
    private static readonly Table Recipe = new(
        RecipeId,
        3,
        new Column(BitColumn, DataTableFieldTypes.Bit, 2, 10),
        new Column(WordColumn, DataTableFieldTypes.SignedWord, 4, 2),
        new Column(DoubleColumn, DataTableFieldTypes.UnsignedDoubleWord, 4),
        new Column(OctetColumn, DataTableFieldTypes.Octet, 1),
        new Column(TextColumn, DataTableFieldTypes.Text, 5),
        new Column(TimerColumn, DataTableFieldTypes.Timer, 12),
        new Column(RealColumn, DataTableFieldTypes.Real, 4));

    private static readonly Transfer[] RecipeOperands =
    [
        new(BitColumn, CodeMb, 100),
        new(WordColumn, CodeMi, 10),
        new(DoubleColumn, CodeDw, 5),
        new(OctetColumn, CodeMi, 20),
        new(TextColumn, CodeMi, 30),
        new(TimerColumn, CodeTimer, 4),
        new(RealColumn, CodeMf, 2),
    ];

    private static LadderHarness Load(DataTableSet tables, params LadderElement[] elements) =>
        new(MainProject([.. elements.Select(element => Rung(element))]) with { DataTables = tables });

    private static IEnumerable<long> Registers(LadderHarness h, int start, int count) =>
        Enumerable.Range(start, count).Select(i => h.Number(OperandType.MI, i));

    private static void SetRegisters(LadderHarness h, int start, params long[] values)
    {
        for (var i = 0; i < values.Length; i++)
        {
            h.SetNumber(OperandType.MI, start + i, values[i]);
        }
    }

    /// <summary>Table with one 16-bit column and the given values.</summary>
    private static DataTableSet Words(int id, params short[] values) =>
        Tables([.. values.SelectMany(BitConverter.GetBytes)], new Table(id, values.Length, new Column(0, DataTableFieldTypes.SignedWord, 2)));

    private static IEnumerable<int> WordCells(LadderHarness h)
    {
        var cells = h.Memory.DataTables.Capture().ToArray();
        return Enumerable.Range(0, cells.Length / 2).Select(i => (int)BitConverter.ToInt16(cells, i * 2));
    }

    [Fact]
    public void Write_StoresEveryColumnTypeInControllerLayout()
    {
        var h = Load(Tables(null, Recipe), WithParams(1, WriteRow, RowParameters(RecipeId, 1, RecipeOperands)));
        h.SetBit(OperandType.MB, 100, true);
        h.SetBit(OperandType.MB, 109, true);
        SetRegisters(h, 10, -2, 0x1234);
        h.SetNumber(OperandType.DW, 5, 0xA1B2C3D4);
        SetRegisters(h, 20, 0x7FEE);
        SetRegisters(h, 30, 0x4241, 0x4443, 0x5A45);
        h.Memory.GetTimer(4).Preset = 500;
        h.Memory.SetFloat(2, 1.5f);

        h.Scan();

        Assert.Equal(0, h.Interpreter.AnomalyCount);
        var row = h.Memory.DataTables.Capture().Slice(32, 32).ToArray();
        Assert.Equal((byte[])[0x01, 0x02], row[..2]);
        Assert.Equal((byte[])[0xFE, 0xFF, 0x34, 0x12], row[2..6]);
        Assert.Equal((byte[])[0xD4, 0xC3, 0xB2, 0xA1], row[6..10]);
        Assert.Equal(0xEE, row[10]);
        Assert.Equal("ABCDE"u8.ToArray(), row[11..16]);
        Assert.Equal((byte[])[0, 0, 0xF4, 0x01, 0, 0, 0, 0, 0, 0, 0, 0], row[16..28]);

        // 1.5 = 0x3FC00000 with the high word first.
        Assert.Equal((byte[])[0xC0, 0x3F, 0x00, 0x00], row[28..32]);
        Assert.All(h.Memory.DataTables.Capture()[..32].ToArray(), cell => Assert.Equal(0, cell));
        Assert.All(h.Memory.DataTables.Capture()[64..].ToArray(), cell => Assert.Equal(0, cell));
    }

    [Fact]
    public void Read_RestoresValuesWrittenBefore()
    {
        var h = Load(
            Tables(null, Recipe),
            WithParams(1, WriteRow, RowParameters(RecipeId, 2, RecipeOperands)),
            WithParams(2, ReadRow, RowParameters(
                RecipeId,
                2,
                new(BitColumn, CodeMb, 200),
                new(WordColumn, CodeMi, 110),
                new(DoubleColumn, CodeDw, 15),
                new(OctetColumn, CodeMi, 120),
                new(TextColumn, CodeMi, 130),
                new(TimerColumn, CodeTimer, 14),
                new(RealColumn, CodeMf, 12))));
        h.SetBit(OperandType.MB, 100, true);
        h.SetBit(OperandType.MB, 109, true);
        h.SetBit(OperandType.MB, 201, true);
        SetRegisters(h, 10, -2, 0x1234);
        h.SetNumber(OperandType.DW, 5, 0xA1B2C3D4);
        SetRegisters(h, 20, 0x7FEE);
        SetRegisters(h, 30, 0x4241, 0x4443, 0x5A45);
        SetRegisters(h, 132, 0x7700);
        h.Memory.GetTimer(4).Preset = 500;
        h.Memory.SetFloat(2, -0.25f);

        h.Scan();

        Assert.Equal(0, h.Interpreter.AnomalyCount);
        Assert.True(h.Bit(OperandType.MB, 200));
        Assert.False(h.Bit(OperandType.MB, 201));
        Assert.True(h.Bit(OperandType.MB, 209));
        Assert.Equal([-2, 0x1234], Registers(h, 110, 2));
        Assert.Equal(0xA1B2C3D4, h.Number(OperandType.DW, 15));

        // A byte goes to the lower half of the register and the upper half is cleared.
        Assert.Equal(0xEE, h.Number(OperandType.MI, 120));

        // Five characters end in the lower byte of the third register; its upper byte stays unchanged.
        Assert.Equal([0x4241, 0x4443, 0x7745], Registers(h, 130, 3));
        Assert.Equal(500, h.Memory.GetTimer(14).Preset);
        Assert.Equal(-0.25f, h.Memory.GetFloat(12));
    }

    [Fact]
    public void Row_ComesFromRegister()
    {
        var h = Load(Words(1, 11, 22, 33), WithParams(1, ReadRow, RowParameters(1, Value.Mi(0), new Transfer(0, CodeMi, 5))));
        SetRegisters(h, 0, 2);

        h.Scan();

        Assert.Equal(33, h.Number(OperandType.MI, 5));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    public void RowOutOfRange_IsAnomalyWithoutTransfer(long row)
    {
        var h = Load(Words(1, 11, 22, 33), WithParams(1, WriteRow, RowParameters(1, Value.Mi(0), new Transfer(0, CodeMi, 5))));
        SetRegisters(h, 0, row);
        SetRegisters(h, 5, 99);

        h.Scan();

        Assert.Equal([11, 22, 33], WordCells(h));
        Assert.Contains("row number", h.Interpreter.LastAnomaly, StringComparison.Ordinal);
    }

    [Fact]
    public void OneWrongOperand_StopsTheWholeRow()
    {
        var tables = Tables(null, new Table(
            1, 1, new Column(0, DataTableFieldTypes.SignedWord, 2), new Column(1, DataTableFieldTypes.SignedWord, 4, 2)));
        var h = Load(tables, WithParams(1, WriteRow, RowParameters(1, 0, new(0, CodeMi, 5), new(1, CodeMi, 4095))));
        SetRegisters(h, 5, 99);

        h.Scan();

        Assert.False(h.Memory.DataTables.IsChanged);
        Assert.Contains("outside the memory range", h.Interpreter.LastAnomaly, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(2, 0, CodeMi, "no such Data Table")]
    [InlineData(1, 9, CodeMi, "no such Data Table")]
    [InlineData(1, 0, CodeMf, "does not match")]
    [InlineData(1, 0, CodeMb, "does not match")]
    public void WrongTarget_IsAnomaly(int tableId, int columnId, int operandCode, string expected)
    {
        var h = Load(Words(1, 11), WithParams(1, ReadRow, RowParameters(tableId, 0, new Transfer(columnId, operandCode, 5))));

        h.Scan();

        Assert.Contains(expected, h.Interpreter.LastAnomaly, StringComparison.Ordinal);
    }

    [Fact]
    public void ProjectColumn_CanBeReadButNotWritten()
    {
        var tables = Tables([0x2C, 0x01], new Table(1, 1, new Column(0, DataTableFieldTypes.SignedWord, 2, Project: true)));
        var h = Load(
            tables,
            WithParams(1, ReadRow, RowParameters(1, 0, new Transfer(0, CodeMi, 5))),
            WithParams(2, WriteRow, RowParameters(1, 0, new Transfer(0, CodeMi, 6))));

        h.Scan();

        Assert.Equal(300, h.Number(OperandType.MI, 5));
        Assert.Equal(1, h.Interpreter.AnomalyCount);
        Assert.Contains("Part of Project", h.Interpreter.LastAnomaly, StringComparison.Ordinal);
        Assert.Equal((byte[])[0x2C, 0x01], h.Memory.DataTables.Tables.ProjectCells.ToArray());
    }

    [Fact]
    public void AddressColumn_TransfersOperandsNamedInTheCell()
    {
        // The cell holds the operand numbers 40 and 42.
        const int MiAddress = 7;
        var tables = Tables([40, 0, 42, 0], new Table(1, 1, new Column(0, MiAddress, 4, 2, Project: true)));
        var h = Load(
            tables,
            WithParams(1, ReadRow, RowParameters(1, 0, new Transfer(0, CodeMi, 5, CodeMi))),
            WithParams(2, WriteRow, RowParameters(1, 0, new Transfer(0, CodeMi, 10, CodeMi))));
        SetRegisters(h, 40, -7, 0, 8);
        SetRegisters(h, 10, 100, 200);

        h.Scan();

        Assert.Equal(0, h.Interpreter.AnomalyCount);
        Assert.Equal([-7, 8], Registers(h, 5, 2));
        Assert.Equal([100, 0, 200], Registers(h, 40, 3));
    }

    [Fact]
    public void AddressColumn_WithNumberOutsideMemory_IsAnomaly()
    {
        const int MiAddress = 7;
        var tables = Tables([0xFF, 0xFF], new Table(1, 1, new Column(0, MiAddress, 2, Project: true)));
        var h = Load(tables, WithParams(1, ReadRow, RowParameters(1, 0, new Transfer(0, CodeMi, 5, CodeMi))));

        h.Scan();

        Assert.Equal(1, h.Interpreter.AnomalyCount);
    }

    [Fact]
    public void Copy_ShiftsOverlappingRows()
    {
        var h = Load(Words(1, 1, 2, 3, 4, 5), WithParams(1, CopyRows, CopyParameters(1, 0, 1, 1, 4)));

        h.Scan();

        Assert.Equal([1, 1, 2, 3, 4], WordCells(h));
    }

    [Fact]
    public void Copy_BetweenTables()
    {
        var word = new Column(0, DataTableFieldTypes.SignedWord, 2);
        var tables = Tables([1, 0, 2, 0, 3, 0, 4, 0], new Table(1, 2, word), new Table(8, 2, word));
        var h = Load(tables, WithParams(1, CopyRows, CopyParameters(1, Value.Mi(0), 8, 0, 1)));
        SetRegisters(h, 0, 1);

        h.Scan();

        Assert.Equal([1, 2, 2, 4], WordCells(h));
    }

    [Theory]
    [InlineData(1, 0, 3, "row number")]
    [InlineData(1, 2, 2, "row number")]
    [InlineData(2, 0, 1, "different row sizes")]
    public void Copy_OutsideTableOrToOtherLayout_IsAnomaly(int target, int targetRow, int count, string expected)
    {
        var tables = Tables(
            [1, 0, 2, 0, 3, 0, 0],
            new Table(1, 3, new Column(0, DataTableFieldTypes.SignedWord, 2)),
            new Table(2, 1, new Column(0, DataTableFieldTypes.Octet, 1)));
        var h = Load(tables, WithParams(1, CopyRows, CopyParameters(1, 1, target, targetRow, count)));

        h.Scan();

        Assert.False(h.Memory.DataTables.IsChanged);
        Assert.Contains(expected, h.Interpreter.LastAnomaly, StringComparison.Ordinal);
    }

    [Fact]
    public void Copy_ReadsParametersWrittenByVisiLogic()
    {
        // 99 rows from row 0 to row 1 of table 1 (100 rows of 24 bytes).
        var parameters = Convert.FromHexString(
            "64001800000000006400010025000000000000000000000064000100250001000000250063000000000000000000");
        var cells = new byte[2400];
        cells[0] = 7;
        cells[98 * 24] = 9;
        var h = Load(
            Tables(cells, new Table(1, 100, new Column(0, DataTableFieldTypes.Text, 24))),
            WithParams(1, CopyRows, parameters));

        h.Scan();

        Assert.Equal(0, h.Interpreter.AnomalyCount);
        var copied = h.Memory.DataTables.Capture().Span;
        Assert.Equal(7, copied[24]);
        Assert.Equal(9, copied[99 * 24]);
    }

    [Theory]
    [InlineData(30, 1)]
    [InlineData(-5, 2)]
    [InlineData(99, -1)]
    public void Find_GivesFirstMatchingRow(long wanted, long expected)
    {
        var h = Load(
            Words(1, 20, 30, -5, 30),
            WithParams(1, FindRow, FindParameters(1, 0), Mem(OperandType.MI, 0), Mem(OperandType.MI, 1)));
        SetRegisters(h, 0, wanted);

        h.Scan();

        Assert.Equal(expected, h.Number(OperandType.MI, 1));
    }

    [Fact]
    public void Find_TextEndsAtZero()
    {
        var tables = Tables("ABCDAB\0XAB\0\0"u8.ToArray(), new Table(1, 3, new Column(0, DataTableFieldTypes.Text, 4)));
        var h = Load(tables, WithParams(1, FindRow, FindParameters(1, 0), Mem(OperandType.MI, 0), Mem(OperandType.MI, 5)));

        // "AB", zero and a rest that must not take part in the comparison.
        SetRegisters(h, 0, 0x4241, 0x5900);

        h.Scan();

        Assert.Equal(1, h.Number(OperandType.MI, 5));
    }

    // Rows: 0 = 20, 1 = 30, 2 = 40, 3 = 30, 4 = 50.
    [Theory]
    [InlineData(0, 4, 30, 1)]
    [InlineData(2, 4, 30, 3)]
    [InlineData(1, 1, 30, 1)]
    [InlineData(3, 3, 30, 3)]
    [InlineData(2, 2, 30, -1)]
    [InlineData(0, 3, 50, -1)]
    [InlineData(3, 2, 30, -2)]
    [InlineData(-1, 4, 30, -2)]
    [InlineData(0, 5, 20, -2)]
    public void Find_WithRowLimits_SearchesOnlyTheseRows(int first, int last, long wanted, long expected)
    {
        var h = Load(
            Words(1, 20, 30, 40, 30, 50),
            WithParams(1, FindRow, FindParameters(1, 0, (first, last)), Mem(OperandType.MI, 0), Mem(OperandType.MI, 1)),
            WithParams(
                2,
                FindRow,
                FindParameters(1, 0, (Value.Mi(20), Value.Mi(21))),
                Mem(OperandType.MI, 0),
                Mem(OperandType.MI, 2)));
        SetRegisters(h, 0, wanted);
        SetRegisters(h, 20, first, last);

        h.Scan();

        Assert.Equal(expected, h.Number(OperandType.MI, 1));
        Assert.Equal(expected, h.Number(OperandType.MI, 2));
        Assert.Equal(0, h.Interpreter.AnomalyCount);
    }

    // Blocks saved by VisiLogic: the constants 2 and 7, MI 20 and MI 21, and no limits.
    [Theory]
    [InlineData("64010000000014000A000100250002000000000025000700000000000000020000000101", 1, "2-7")]
    [InlineData("64010000000014000A000100030014000000000003001500000000000200020000000102", 2, "MI 20-MI 21")]
    [InlineData("64010000000014000A000000000000000000000000000000000000000400020000000103", 3, "")]
    public void FindParameters_OfVisiLogic_AreRead(string data, int column, string limits)
    {
        var parameters = DataTableParameterReader.ReadFindRow(Convert.FromHexString(data));

        Assert.NotNull(parameters);
        Assert.Equal(1, parameters.TableId);
        Assert.Equal(column, parameters.ColumnId);
        Assert.Equal(limits, parameters.Limits is { } range ? $"{Describe(range.First)}-{Describe(range.Last)}" : string.Empty);

        static string Describe(CompiledOperand operand) => operand.IsMemory
            ? $"{operand.Address.Type} {operand.Address.Index}"
            : operand.Constant.ToString(CultureInfo.InvariantCulture);
    }

    [Theory]
    [InlineData(10, 2)]
    [InlineData(12, 255)]
    [InlineData(20, 255)]
    public void Find_WithUnknownRowLimits_IsNotExecuted(int position, byte value)
    {
        var parameters = FindParameters(1, 0, (0, 0));
        parameters[position] = value;
        var h = Load(Words(1, 20), WithParams(1, FindRow, parameters, Mem(OperandType.MI, 0), Mem(OperandType.MI, 1)));
        SetRegisters(h, 1, 55);

        h.Scan();

        Assert.Equal(55, h.Number(OperandType.MI, 1));
        Assert.Contains("parameters", h.Interpreter.LastAnomaly, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ReadRow, 7)]
    [InlineData(WriteRow, 7)]
    [InlineData(CopyRows, 7)]
    [InlineData(FindRow, 19)]
    public void Block_FeedsAdjacentElement(int opcode, int width)
    {
        var h = new LadderHarness(MainProject(Rung(
            At(1, opcode, 0, 0, 0, 0),
            At(2, Coil, width, 0, 6, 0, Mem(OperandType.MB, 1)))));

        h.Scan();

        Assert.True(h.Bit(OperandType.MB, 1));
    }

    [Fact]
    public void Block_WithoutPower_DoesNothing()
    {
        var h = new LadderHarness(MainProject(Rung(
            Linear(1, 200, Mem(OperandType.MB, 0)),
            WithParams(2, WriteRow, RowParameters(1, 0, new Transfer(0, CodeMi, 5))))) with
        {
            DataTables = Words(1, 11),
        });

        h.Scan();

        Assert.Equal([11], WordCells(h));
        Assert.Equal(0, h.Interpreter.AnomalyCount);
    }

    [Fact]
    public void Tables_SurvivePowerLossAndResetRestoresProjectValues()
    {
        var h = Load(Words(1, 11), WithParams(1, WriteRow, RowParameters(1, 0, new Transfer(0, CodeMi, 5))));
        SetRegisters(h, 5, 77);
        h.Scan();

        h.Engine.PowerCycle();
        Assert.Equal([77], WordCells(h));

        h.Engine.Reset();
        Assert.Equal([11], WordCells(h));
    }

    [Fact]
    public void RetainedMemory_KeepsChangedTablesInFile()
    {
        var h = Load(Words(1, 11, 22), WithParams(1, WriteRow, RowParameters(1, 1, new Transfer(0, CodeMi, 5))));
        Assert.Null(RetainedMemorySnapshot.Capture(h.Memory, "test").DataTables);
        SetRegisters(h, 5, 77);
        h.Scan();

        var json = RetainedMemoryStore.Serialize(RetainedMemorySnapshot.Capture(h.Memory, "test"));
        var restored = Load(Words(1, 11, 22));

        Assert.Equal(0, RetainedMemoryStore.Deserialize(json).Restore(restored.Memory));
        Assert.Equal([11, 77], WordCells(restored));
    }

    [Fact]
    public void RetainedMemory_OfOtherStructure_KeepsProjectValues()
    {
        var h = Load(Words(1, 11, 22));
        var empty = RetainedMemorySnapshot.Capture(h.Memory, "test");
        var other = empty with { DataTables = new RetainedDataTables(99, new byte[4]) };
        var shorter = empty with { DataTables = new RetainedDataTables(1, new byte[2]) };

        Assert.Equal(1, other.Restore(h.Memory));
        Assert.Equal(1, shorter.Restore(h.Memory));
        Assert.Equal([11, 22], WordCells(h));
    }

    [Fact]
    public void Scanner_ReportsUnreadableBlocksAndMissingTargets()
    {
        var project = MainProject(
            Rung(WithParams(1, ReadRow, RowParameters(1, 0, new Transfer(0, CodeMi, 5)))),
            Rung(WithParams(2, ReadRow, RowParameters(1, 0, new Transfer(4, CodeMi, 5)))),
            Rung(WithParams(3, CopyRows, CopyParameters(1, 0, 6, 0, 1))),
            Rung(WithParams(4, WriteRow, [1, 2, 3]))) with
        {
            DataTables = Words(1, 11),
        };

        var issues = ProjectIssueScanner.Scan(project, new PlcMemory(PlcMemoryLayout.V350));

        Assert.Equal(
            [
                (2, ProjectIssueKind.MissingTarget, "column with id 4 in the Data Table with id 1"),
                (3, ProjectIssueKind.MissingTarget, "Data Table with id 6"),
                (4, ProjectIssueKind.LadderElement, "Data Table block with parameters that could not be read"),
            ],
            issues.Select(issue => (issue.RungNumber!.Value, issue.Kind, issue.Description)));
    }
}
