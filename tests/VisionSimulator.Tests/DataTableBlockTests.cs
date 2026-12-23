using VisionSimulator.Core.Project;
using static VisionSimulator.Tests.DataTableTestKit;

namespace VisionSimulator.Tests;

/// <summary>Reading of the Data Tables blocks stored in a VisiLogic project.</summary>
public sealed class DataTableBlockTests
{
    private const int SignedWord = 2;
    private const int Octet = 5;

    [Fact]
    public void Read_ProjectWithoutTables_GivesEmptySet()
    {
        // The block that VisiLogic writes into every new project.
        var stored = Convert.FromHexString("0063E062606028CBE87ACCC0080057020D0A");

        var tables = DataTableBlock.Read(stored, [], out var cellsMatch);

        Assert.True(cellsMatch);
        Assert.Empty(tables.Tables);
        Assert.Equal(0, tables.InitialCells.Length);
    }

    [Fact]
    public void Read_SplitsCellsIntoRamAndProjectAreas()
    {
        byte[] cells =
        [
            1, 0, 0xA1, 2, 0,
            3, 0, 0xA2, 4, 0,
            9,
        ];

        var tables = Tables(
            cells,
            new Table(5, 2, new Column(0, SignedWord, 2), new Column(1, Octet, 1, Project: true), new Column(2, SignedWord, 2)),
            new Table(7, 1, new Column(0, Octet, 1)));

        Assert.Equal((byte[])[1, 0, 2, 0, 3, 0, 4, 0, 9], tables.InitialCells.ToArray());
        Assert.Equal((byte[])[0xA1, 0xA2], tables.ProjectCells.ToArray());
        var first = tables.Find(5)!;
        Assert.Equal((2, 4, 1), (first.RowCount, first.RowBytes, first.ProjectRowBytes));
        Assert.Equal(2, first.FindColumn(2)!.Offset);
        Assert.True(first.FindColumn(1)!.PartOfProject);
        Assert.Null(first.FindColumn(3));
        Assert.Equal((8, 2), (tables.Find(7)!.Start, tables.Find(7)!.ProjectStart));
        Assert.Null(tables.Find(6));
    }

    [Fact]
    public void Read_KeepsStructureChecksum()
    {
        var tables = DataTableBlock.Read(Definitions(0x12345678, new Table(1, 1, new Column(0, Octet, 1))), [0], out _);

        Assert.Equal(0x12345678u, tables.Fingerprint);
    }

    [Fact]
    public void Read_CellsOfOtherLength_StartWithZeros()
    {
        var definitions = Definitions(1, new Table(1, 2, new Column(0, SignedWord, 2)));

        var tables = DataTableBlock.Read(definitions, [1, 2, 3], out var cellsMatch);

        Assert.False(cellsMatch);
        Assert.Equal(new byte[4], tables.InitialCells.ToArray());
    }

    [Fact]
    public void Read_DamagedDefinitions_AreRejected()
    {
        var definitions = Definitions(1, new Table(1, 2, new Column(0, SignedWord, 2)));
        byte[] otherMarker = [1, .. definitions[1..]];
        var wrongChecksum = (byte[])definitions.Clone();
        wrongChecksum[^3] ^= 0xFF;

        Assert.Throws<InvalidDataException>(() => DataTableBlock.Read([], [], out _));
        Assert.Throws<InvalidDataException>(() => DataTableBlock.Read(otherMarker, [], out _));
        Assert.Throws<InvalidDataException>(() => DataTableBlock.Read(wrongChecksum, [], out _));
        Assert.Throws<InvalidDataException>(() => DataTableBlock.Read(definitions[..8], [], out _));
        Assert.Throws<InvalidDataException>(() => DataTableBlock.Read(Compress([1, 2, 3]), [], out _));
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(DataTableBlock.MaxBytes)]
    public void Read_TooLargeTable_IsRejectedBeforeAllocation(int rows)
    {
        var definitions = Definitions(1, new Table(1, rows, new Column(0, SignedWord, 2)));

        var error = Assert.Throws<InvalidDataException>(() => DataTableBlock.Read(definitions, [], out _));

        Assert.Contains("1048576", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Adler32_MatchesReferenceValue() =>
        Assert.Equal(0x11E60398u, DataTableBlock.ComputeAdler32("Wikipedia"u8));
}
