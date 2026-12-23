using System.Buffers.Binary;
using System.Text;
using VisionSimulator.Core.Hmi;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Tests;

/// <summary>Tests of the palette and of variable style properties on synthetic data.</summary>
public sealed class HmiStyleTests
{
    private const uint Fallback = 0xFF123456;

    [Fact]
    public void Palette_WithoutDataTreatsCodesAsDirectColors()
    {
        var palette = HmiPalette.Parse([]);

        Assert.False(palette.IsIndexed);
        Assert.Equal(0xFF996633u, palette.Decode(0x336699, Fallback));
        Assert.Equal(Fallback, palette.Decode(0, Fallback));
        Assert.Equal(Fallback, palette.Decode(-1, Fallback));
    }

    [Fact]
    public void Palette_DecodesEntriesAndRejectsUnknownIndexes()
    {
        var palette = HmiPalette.Parse([0, 0, 255, 0, 207, 1, 2, 1]);

        Assert.True(palette.IsIndexed);
        Assert.Equal(0xFFFF0000u, palette.Decode(0, Fallback));
        Assert.Equal(0xFF0201CFu, palette.Decode(1, Fallback));
        Assert.Equal(Fallback, palette.Decode(2, Fallback));
        Assert.Equal(Fallback, palette.Decode(-1, Fallback));
    }

    [Fact]
    public void PropertyBag_ReadsTextColorAndStates()
    {
        var data = Bag(
            Number("listcount", 2),
            Bool("bold"),
            Text("txt_1", "STOP"),
            Number("colorfore_1", 6),
            Number("colorback_1", 0),
            Text("txt_2", "Żółty"),
            Number("colorfore", 7));

        var style = HmiPropertyBag.TryParse(data);

        Assert.NotNull(style);
        Assert.Equal(7, style.ColorFore);
        Assert.Equal(2, style.States.Count);
        Assert.Equal(new HmiElementState("STOP", 6, 0), style.States[0]);
        Assert.Equal(new HmiElementState("Żółty", null, null), style.States[1]);
    }

    [Fact]
    public void PropertyBag_ReadsNumberFormat()
    {
        Assert.Equal("999.9", HmiPropertyBag.TryParse(Bag(Text("format", "999.9"), Number("colorfore", 7)))?.Format);
        Assert.Null(HmiPropertyBag.TryParse(Bag(Number("colorfore", 7)))!.Format);
    }

    [Fact]
    public void PropertyBag_ReadsPostfixAndEntryLimits()
    {
        var limited = HmiPropertyBag.TryParse(Bag(
            Text("postfix", " kg"),
            Bool("useentrylimits"),
            Number("entrylimitminoptype", 37),
            Number("entrylimitminopaddress", 4),
            Number("entrylimitmaxoptype", 3),
            Number("entrylimitmaxopaddress", 120)))!;
        var unlimited = HmiPropertyBag.TryParse(Bag(Number("entrylimitminoptype", 37), Number("entrylimitminopaddress", 4)))!;

        Assert.Equal(" kg", limited.Postfix);
        Assert.Equal(new HmiEntryLimits(new HmiLimit(37, 4), new HmiLimit(3, 120)), limited.EntryLimits);
        Assert.Empty(unlimited.Postfix);
        Assert.Null(unlimited.EntryLimits);
    }

    [Theory]
    [InlineData(25, 25)]
    [InlineData(0, null)]
    [InlineData(int.MaxValue, null)]
    public void PropertyBag_ReadsAsciiVector(int length, int? expected)
    {
        var style = HmiPropertyBag.TryParse(Bag(
            Number("startvectoroptype", 3), Number("startvectoropaddress", 40), Number("vectorlength", length)))!;

        Assert.Equal(expected is { } known ? new HmiAsciiSettings(3, 40, known) : null, style.Ascii);
    }

    [Fact]
    public void PropertyBag_ReadsBargraphZones()
    {
        var bargraph = HmiPropertyBag.TryParse(Bag(
            Number("direction", 3),
            Number("numofleds", 10),
            Currency("minvalue", 1.5m),
            Currency("maxvalue", 100),
            Number("listcount", 2),
            Currency("from_1", 1.5m),
            Number("coloroff_1", 8),
            Number("coloron_1", 9),
            Currency("from_2", 71),
            Number("coloroff_2", 18),
            Number("coloron_2", 19)))!.Bargraph!;

        Assert.Equal((3, 10, 1.5m, 100m), (bargraph.Direction, bargraph.SegmentCount, bargraph.Minimum, bargraph.Maximum));
        Assert.Equal(2, bargraph.Zones.Count);
        Assert.Equal(new HmiBargraphZone(1.5m, 8, 9), bargraph.Zones[0]);
        Assert.Equal(new HmiBargraphZone(71, 18, 19), bargraph.Zones[1]);
    }

    [Fact]
    public void PropertyBag_SkipsBargraphWithoutRange()
    {
        var bag = Bag(Number("numofleds", 10), Currency("minvalue", 5), Currency("maxvalue", 5));

        Assert.Null(HmiPropertyBag.TryParse(bag)!.Bargraph);
    }

    [Fact]
    public void PropertyBag_ReadsTrendCurves()
    {
        var trend = HmiPropertyBag.TryParse(Bag(
            Number("trendid", 2),
            Number("numpointsdisplay", 50),
            Number("pointsdistance", 4),
            Number("xticks", 5),
            Number("yticks", 1_000_000),
            Bool("cyclictouch"),
            Number("colorback", 7),
            Number("showgridoptype", 1),
            Number("showgridopaddress", 60),
            Number("listcount", 1),
            Number("curveid_1", 9),
            Text("name_1", "PV"),
            Number("color_1", 3),
            Number("showcurveoptype_1", 1),
            Number("showcurveopaddress_1", 61)))!.Trend!;

        Assert.Equal((2, 50, 4, 5), (trend.TrendId, trend.PointCount, trend.PointDistance, trend.TicksX));
        Assert.InRange(trend.TicksY, 1, 1000);
        Assert.True(trend.CyclicTouch);
        Assert.Equal((7, 1, 60), (trend.ColorBack, trend.GridTypeCode, trend.GridAddress));
        Assert.Equal(new HmiTrendCurveStyle(9, "PV", 3, 1, 61), Assert.Single(trend.Curves));
    }

    [Fact]
    public void Reader_FillsConstantsOfEntryLimits()
    {
        var constants = VisiLogicProjectReader.BuildConstants(
        [
            new OperandInfo(37, 4, null, string.Empty, "150", false),
            new OperandInfo(3, 4, null, string.Empty, "7", false),
        ]);
        var style = new HmiElementStyle(null, [])
        {
            EntryLimits = new HmiEntryLimits(new HmiLimit(3, 4), new HmiLimit(37, 4)),
        };

        var limits = VisiLogicProjectReader.ResolveLimits(style, constants)!.EntryLimits!;

        Assert.Equal(new HmiLimit(3, 4), limits.Minimum);
        Assert.Equal(new HmiLimit(37, 4, 150), limits.Maximum);
        Assert.Null(VisiLogicProjectReader.ResolveLimits(null, constants));
    }

    [Fact]
    public void Reader_TreatsCurveRangeAsRegisterOrNumber()
    {
        Assert.Equal(new HmiLimit(3, 12), VisiLogicProjectReader.CurveLimit(3, 12));
        Assert.Equal(1000, VisiLogicProjectReader.CurveLimit(37, 1000).ConstantValue);
    }

    [Fact]
    public void PropertyBag_ReadsFontNumber()
    {
        Assert.Equal(-7, HmiPropertyBag.TryParse(Bag(Number("drawingtext_fontnumber", 5), Number("fontnumber", -7)))!.FontNumber);
        Assert.Equal(5, HmiPropertyBag.TryParse(Bag(Number("drawingtext_fontnumber", 5)))!.FontNumber);
        Assert.Null(HmiPropertyBag.TryParse(Bag(Number("colorfore", 7)))!.FontNumber);
    }

    [Fact]
    public void Font_ReadsFaceNameUpToZeroAndSizeInPixels()
    {
        var name = Encoding.Latin1.GetBytes("MS Sans Serif\0MS\0Bold\0");

        Assert.Equal(new HmiFont("MS Sans Serif", 19, IsBold: true, IsItalic: false), HmiFont.Create(name, -19, 700, isItalic: false));
        Assert.Equal(new HmiFont("Arial", 11, IsBold: false, IsItalic: true), HmiFont.Create("Arial"u8, 11, 400, isItalic: true));
    }

    [Theory]
    [InlineData(@"\\server\share\#Krój")]
    [InlineData("C:/x#Font")]
    [InlineData("Arial, Other")]
    [InlineData("")]
    public void Font_RejectsNameThatIsNotPlainFamily(string name) =>
        Assert.Equal(string.Empty, HmiFont.Create(Encoding.Latin1.GetBytes(name), -11, 400, isItalic: false)!.Family);

    [Theory]
    [InlineData(0)]
    [InlineData(int.MinValue)]
    public void Font_WithUselessSizeIsSkipped(int height) =>
        Assert.Null(HmiFont.Create("Arial"u8, height, 400, isItalic: false));

    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData("99999", 0)]
    [InlineData("999.", 0)]
    [InlineData("999.9", 1)]
    [InlineData("9.99", 2)]
    [InlineData("9.999999999999", 9)]
    public void NumberFormat_CountsDecimals(string? format, int expected) =>
        Assert.Equal(expected, HmiNumberFormat.CountDecimals(format));

    [Theory]
    [InlineData(1200, 1, "120.0")]
    [InlineData(-5, 1, "-0.5")]
    [InlineData(0, 2, "0.00")]
    [InlineData(-32768, 0, "-32768")]
    [InlineData(int.MinValue, 9, "-2.147483648")]
    public void NumberFormat_PlacesDecimalPoint(long value, int decimals, string expected) =>
        Assert.Equal(expected, HmiNumberFormat.Format(value, decimals));

    [Fact]
    public void PropertyBag_CountWithoutTextsGivesNoStates()
    {
        var style = HmiPropertyBag.TryParse(Bag(Number("listcount", 4)));

        Assert.NotNull(style);
        Assert.Null(style.ColorFore);
        Assert.Empty(style.States);
    }

    [Fact]
    public void PropertyBag_DamagedDataGivesNull()
    {
        var valid = Bag(Text("txt_1", "STOP"), Number("listcount", 1));
        var wrongSignature = (byte[])valid.Clone();
        wrongSignature[0] = 0;
        var wrongTextLength = (byte[])valid.Clone();
        BinaryPrimitives.WriteInt32LittleEndian(wrongTextLength.AsSpan(8 + 12 + 10), int.MaxValue);

        Assert.Null(HmiPropertyBag.TryParse([]));
        Assert.Null(HmiPropertyBag.TryParse(wrongSignature));
        Assert.Null(HmiPropertyBag.TryParse(wrongTextLength));
        Assert.Null(HmiPropertyBag.TryParse(valid.AsSpan(0, valid.Length - 4)));
    }

    [Fact]
    public void PropertyBag_NeverThrowsOnChangedBytes()
    {
        var valid = Bag(Text("txt_1", "STOP"), Number("listcount", 1), Number("colorfore", 3));

        for (var i = 0; i < valid.Length; i++)
        {
            foreach (var value in (byte[])[0x00, 0x7F, 0x80, 0xFF])
            {
                var changed = (byte[])valid.Clone();
                changed[i] = value;
                Assert.Null(Record.Exception(() => HmiPropertyBag.TryParse(changed)));
            }
        }
    }

    private static (short Type, string Name, byte[] Value) Number(string name, int value)
    {
        var data = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(data, value);
        return (3, name, data);
    }

    private static (short Type, string Name, byte[] Value) Currency(string name, decimal value)
    {
        var data = new byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(data, (long)(value * 10000));
        return (6, name, data);
    }

    private static (short Type, string Name, byte[] Value) Text(string name, string value)
    {
        var length = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(length, value.Length);
        return (8, name, [.. length, .. Encoding.Unicode.GetBytes(value)]);
    }

    private static (short Type, string Name, byte[] Value) Bool(string name) => (11, name, [0xFF, 0xFF]);

    private static byte[] Bag(params (short Type, string Name, byte[] Value)[] properties)
    {
        var body = new List<byte>();
        for (var i = 0; i < properties.Length; i++)
        {
            var (type, name, value) = properties[i];
            var length = 12 + (2 * name.Length) + value.Length;
            var padded = (length + 3) & ~3;
            var record = new byte[padded];
            BinaryPrimitives.WriteInt16LittleEndian(record, type);
            BinaryPrimitives.WriteInt16LittleEndian(record.AsSpan(2), (short)name.Length);
            BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(8), i == properties.Length - 1 ? -1 : padded);
            Encoding.Unicode.GetBytes(name).CopyTo(record, 12);
            value.CopyTo(record, 12 + (2 * name.Length));
            body.AddRange(record);
        }

        var header = new byte[8];
        header[0] = 0x93;
        header[1] = 0xB2;
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), 8 + body.Count);
        return [.. header, .. body];
    }
}
