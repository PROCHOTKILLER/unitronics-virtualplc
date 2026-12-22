using VisionSimulator.Core.Hmi;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Tests;

public sealed class HmiScreenBuilderTests
{
    // Kody typów operandów VisiLogic (VisiLogicOperandCodes): 1 = MB, 3 = MI, 7 = MF, 10 = O.
    private const int CodeMb = 1;
    private const int CodeMi = 3;
    private const int CodeMf = 7;
    private const int CodeO = 10;

    private static PlcMemory NewMemory() => new(PlcMemoryLayout.V350);

    private static HmiElement Element(
        int type,
        int varType = 0,
        string text = "",
        int xs = 0,
        int ys = 0,
        int dx = 40,
        int dy = 20,
        int colorBack = 0,
        int colorFore = 0,
        int varOperandType = 0,
        int varOperandAddress = -1,
        int touch = -1,
        int touchType = HmiElement.DefaultTouchOperandType,
        bool keypad = false,
        int hatchStyle = 0,
        HmiElementStyle? style = null,
        int visible = -1,
        int visibleType = HmiElement.DefaultVisibleOperandType,
        int alignment = -1,
        int font = 0) =>
        new(1, type, varType, text, xs, ys, dx, dy, colorBack, colorFore, varOperandType, varOperandAddress, touchType, touch, visible, keypad, hatchStyle, style, visibleType, alignment, font);

    private static HmiScreen Build(PlcMemory memory, params HmiElement[] elements) =>
        HmiScreenBuilder.Build(new HmiDisplay(7, "Ekran", 0, elements, []), memory);

    [Theory]
    [InlineData(11, 0, 0, HmiElementKind.TouchButton)]
    [InlineData(6, 0, 0, HmiElementKind.BitIndicator)]
    [InlineData(5, 24, CodeMi, HmiElementKind.Bargraph)]
    [InlineData(5, 15, CodeMb, HmiElementKind.AsciiText)]
    [InlineData(5, 23, CodeMi, HmiElementKind.Trend)]
    [InlineData(5, 2, CodeMi, HmiElementKind.BinaryIndicator)]
    [InlineData(5, 0, CodeO, HmiElementKind.BinaryIndicator)]
    [InlineData(5, 0, CodeMb, HmiElementKind.BinaryIndicator)]
    [InlineData(5, 3, CodeMi, HmiElementKind.TextList)]
    [InlineData(5, 3, CodeMb, HmiElementKind.BinaryIndicator)]
    [InlineData(5, 0, CodeMi, HmiElementKind.NumericVariable)]
    [InlineData(5, 0, 0, HmiElementKind.NumericVariable)]
    [InlineData(1, 0, 0, HmiElementKind.Frame)]
    [InlineData(4, 0, 0, HmiElementKind.StaticText)]
    [InlineData(99, 0, 0, HmiElementKind.Unknown)]
    public void Resolve_DispatchesByTypeVarTypeAndOperand(int type, int varType, int operandType, HmiElementKind expected)
    {
        var kind = HmiElementKindResolver.Resolve(Element(type, varType, varOperandType: operandType, varOperandAddress: 0));

        Assert.Equal(expected, kind);
    }

    [Fact]
    public void Build_ClipsRectangleToScreen()
    {
        var screen = Build(
            NewMemory(),
            Element(1, xs: 300, ys: 230, dx: 100, dy: 100),
            Element(1, xs: -5, ys: -5, dx: 0, dy: -3),
            Element(1, xs: 1000, ys: 1000, dx: 10, dy: 10));

        var clipped = screen.Items[0];
        Assert.Equal((300, 230, 20, 10), (clipped.X, clipped.Y, clipped.Width, clipped.Height));

        var negative = screen.Items[1];
        Assert.Equal((0, 0, 1, 1), (negative.X, negative.Y, negative.Width, negative.Height));

        var outside = screen.Items[2];
        Assert.InRange(outside.X + outside.Width, 1, HmiScreenSize.Default.Width);
        Assert.InRange(outside.Y + outside.Height, 1, HmiScreenSize.Default.Height);
        Assert.Equal(HmiScreenSize.Default, screen.Size);
    }

    [Fact]
    public void Build_KeepsCoordinatesOfLargerPanel()
    {
        var display = new HmiDisplay(
            7, "Ekran", 0, [Element(11, xs: 601, ys: 540, dx: 195, dy: 56), Element(1, xs: 700, ys: 590, dx: 200, dy: 50)], []);

        var screen = HmiScreenBuilder.Build(display, NewMemory(), screenSize: new HmiScreenSize(800, 600));

        Assert.Equal(new HmiScreenSize(800, 600), screen.Size);
        Assert.Equal((601, 540, 195, 56), (screen.Items[0].X, screen.Items[0].Y, screen.Items[0].Width, screen.Items[0].Height));
        Assert.Equal((700, 590, 100, 10), (screen.Items[1].X, screen.Items[1].Y, screen.Items[1].Width, screen.Items[1].Height));
    }

    [Fact]
    public void Build_UsesFontOfStyleBeforeFontOfElement()
    {
        var small = new HmiFont("MS Sans Serif", 11, IsBold: false, IsItalic: false);
        var large = new HmiFont("Arial", 19, IsBold: true, IsItalic: false);
        var fonts = new Dictionary<int, HmiFont> { [5] = small, [-7] = large };
        var display = new HmiDisplay(
            7,
            "Ekran",
            0,
            [
                Element(4, font: -7),
                Element(5, style: new HmiElementStyle(null, [], FontNumber: 5)),
                Element(5, font: -7, style: new HmiElementStyle(null, [], FontNumber: 99)),
                Element(4),
            ],
            []);

        var items = HmiScreenBuilder.Build(display, NewMemory(), fonts: fonts).Items;

        Assert.Equal(large, items[0].Font);
        Assert.Equal(small, items[1].Font);
        Assert.Equal(large, items[2].Font);
        Assert.Null(items[3].Font);
        Assert.Null(Build(NewMemory(), Element(4, font: -7)).Items[0].Font);
    }

    [Theory]
    [InlineData(4, 0, HmiTextAlignment.TopLeft)]
    [InlineData(4, 4, HmiTextAlignment.MiddleCenter)]
    [InlineData(5, 8, HmiTextAlignment.BottomRight)]
    [InlineData(4, -1, HmiTextAlignment.MiddleLeft)]
    [InlineData(11, -1, HmiTextAlignment.MiddleCenter)]
    [InlineData(11, 9, HmiTextAlignment.MiddleCenter)]
    public void Build_TakesTextAlignmentFromProject(int type, int alignment, HmiTextAlignment expected) =>
        Assert.Equal(expected, Build(NewMemory(), Element(type, alignment: alignment)).Items[0].Alignment);

    [Fact]
    public void Build_NumericVariableShowsMemoryValue()
    {
        var memory = NewMemory();
        memory.SetNumber(new OperandAddress(OperandType.MI, 5), 123);
        memory.SetFloat(2, 1.5f);

        var screen = Build(
            memory,
            Element(5, varOperandType: CodeMi, varOperandAddress: 5),
            Element(5, varOperandType: CodeMf, varOperandAddress: 2));

        Assert.Equal("123", screen.Items[0].Text);
        Assert.Equal("MI 5", screen.Items[0].OperandText);
        Assert.Equal("1.5", screen.Items[1].Text);
    }

    [Fact]
    public void Build_NumericVariableUsesProjectFormat()
    {
        var memory = NewMemory();
        memory.SetNumber(new OperandAddress(OperandType.MI, 5), 1200);
        memory.SetFloat(2, 1.5f);
        var style = new HmiElementStyle(null, [], "999.9");

        var screen = Build(
            memory,
            Element(5, varOperandType: CodeMi, varOperandAddress: 5, style: style),
            Element(5, varOperandType: CodeMf, varOperandAddress: 2, style: style),
            Element(5, varOperandType: CodeMi, varOperandAddress: 1_000_000, style: style));

        Assert.Equal(("120.0", 1), (screen.Items[0].Text, screen.Items[0].EditDecimals));
        Assert.Equal("1.5", screen.Items[1].Text);
        Assert.Equal(("?", 0), (screen.Items[2].Text, screen.Items[2].EditDecimals));
    }

    [Fact]
    public void Build_OperandOutsideMemoryShowsQuestionMark()
    {
        var screen = Build(
            NewMemory(),
            Element(5, varOperandType: CodeMi, varOperandAddress: 1_000_000),
            Element(5));

        Assert.Equal("?", screen.Items[0].Text);
        Assert.Equal("?", screen.Items[1].Text);
        Assert.Null(screen.Items[1].OperandText);
    }

    [Fact]
    public void Build_BargraphRatioIsClampedToUnitRange()
    {
        var memory = NewMemory();
        memory.SetNumber(new OperandAddress(OperandType.MI, 0), 40);
        memory.SetNumber(new OperandAddress(OperandType.MI, 1), 500);

        var screen = Build(
            memory,
            Element(5, varType: 24, varOperandType: CodeMi, varOperandAddress: 0),
            Element(5, varType: 24, varOperandType: CodeMi, varOperandAddress: 1));

        Assert.Equal(0.4, screen.Items[0].Ratio!.Value, 6);
        Assert.Equal(1.0, screen.Items[1].Ratio!.Value, 6);
    }

    [Fact]
    public void Build_IndicatorAndButtonReflectBitState()
    {
        var memory = NewMemory();
        memory.SetBit(new OperandAddress(OperandType.O, 3), true);

        var screen = Build(
            memory,
            Element(6, varOperandType: CodeO, varOperandAddress: 3),
            Element(11, text: "OK", touch: 9));

        Assert.True(screen.Items[0].IsActive);
        Assert.False(screen.Items[1].IsActive);
        Assert.Equal(new OperandAddress(OperandType.MB, 9), screen.Items[1].TouchAddress);

        memory.SetBit(new OperandAddress(OperandType.MB, 9), true);
        Assert.True(Build(memory, Element(11, touch: 9)).Items[0].IsActive);
    }

    [Fact]
    public void Build_TouchOnNonButtonElementUsesOperandTypeFromProject()
    {
        var screen = Build(
            NewMemory(),
            Element(6, varOperandType: CodeO, varOperandAddress: 1, touch: 4, touchType: CodeO),
            Element(1, touch: 2),
            Element(11, touch: 5, touchType: CodeMi));

        Assert.Equal(new OperandAddress(OperandType.O, 4), screen.Items[0].TouchAddress);
        Assert.Equal(new OperandAddress(OperandType.MB, 2), screen.Items[1].TouchAddress);
        Assert.Null(screen.Items[2].TouchAddress);
    }

    [Fact]
    public void Build_HidesElementWhileVisibilityBitIsSet()
    {
        var memory = NewMemory();
        var elements = new[] { Element(4, text: "A"), Element(11, text: "B", touch: 9, visible: 3), Element(4, text: "C") };

        Assert.Equal("ABC", string.Concat(Build(memory, elements).Items.Select(i => i.Text)));

        memory.SetBit(new OperandAddress(OperandType.MB, 3), true);
        var hidden = Build(memory, elements);
        Assert.Equal("AC", string.Concat(hidden.Items.Select(i => i.Text)));
        Assert.All(hidden.Items, i => Assert.Null(i.TouchAddress));

        memory.SetBit(new OperandAddress(OperandType.MB, 3), false);
        Assert.Equal(3, Build(memory, elements).Items.Count);
    }

    [Fact]
    public void Build_VisibilityUsesOperandTypeFromProject()
    {
        var memory = NewMemory();
        memory.SetBit(new OperandAddress(OperandType.O, 2), true);

        Assert.Empty(Build(memory, Element(4, visible: 2, visibleType: CodeO)).Items);
        Assert.Single(Build(memory, Element(4, visible: 2)).Items);
    }

    [Fact]
    public void Build_ElementWithUnusableVisibilityOperandStaysVisible()
    {
        var memory = NewMemory();
        memory.SetNumber(new OperandAddress(OperandType.MI, 2), 1);

        var screen = Build(
            memory,
            Element(4, visible: 2, visibleType: CodeMi),
            Element(4, visible: 1_000_000),
            Element(4, visible: 2, visibleType: 9999));

        Assert.Equal(3, screen.Items.Count);
    }

    [Fact]
    public void Build_NumericVariableIsEditableOnlyForRegisterInMemory()
    {
        var screen = Build(
            NewMemory(),
            Element(5, varOperandType: CodeMi, varOperandAddress: 5, keypad: true),
            Element(5, varOperandType: CodeMf, varOperandAddress: 1),
            Element(5, varOperandType: CodeMi, varOperandAddress: 1_000_000, keypad: true),
            Element(5, varType: 24, varOperandType: CodeMi, varOperandAddress: 0, keypad: true));

        Assert.Equal(new OperandAddress(OperandType.MI, 5), screen.Items[0].EditAddress);
        Assert.True(screen.Items[0].IsKeypadEntry);
        Assert.Equal(new OperandAddress(OperandType.MF, 1), screen.Items[1].EditAddress);
        Assert.False(screen.Items[1].IsKeypadEntry);
        Assert.Null(screen.Items[2].EditAddress);
        Assert.False(screen.Items[2].IsKeypadEntry);
        Assert.Null(screen.Items[3].EditAddress);
    }

    [Fact]
    public void Press_SetsAndClearsMemoryBit()
    {
        var memory = NewMemory();
        var address = new OperandAddress(OperandType.MB, 10);

        Assert.True(HmiTouch.Press(memory, address, pressed: true));
        Assert.True(memory.GetBit(address));

        Assert.True(HmiTouch.Press(memory, address, pressed: false));
        Assert.False(memory.GetBit(address));
    }

    [Fact]
    public void Press_IgnoresAddressOutsideMemoryAndNonBitOperand()
    {
        var memory = NewMemory();

        Assert.False(HmiTouch.Press(memory, new OperandAddress(OperandType.MB, 1_000_000), pressed: true));
        Assert.False(HmiTouch.Press(memory, new OperandAddress(OperandType.MI, 0), pressed: true));
    }

    // Paleta testowa: 0 = czerwony, 1 = zielony, 2 = niebieski, 3 = biały (wpis: B, G, R, numer).
    private static HmiPalette TestPalette() =>
        HmiPalette.Parse([0, 0, 255, 0, 0, 255, 0, 1, 255, 0, 0, 2, 255, 255, 255, 3]);

    [Fact]
    public void Build_UsesPaletteIndexesForScreenAndElements()
    {
        var display = new HmiDisplay(7, "Ekran", 2, [Element(4, colorBack: 0, colorFore: 3), Element(4, colorBack: -1, colorFore: 1)], []);

        var screen = HmiScreenBuilder.Build(display, NewMemory(), TestPalette());

        Assert.Equal(0xFF0000FFu, screen.BackgroundArgb);
        Assert.Equal(0xFFFF0000u, screen.Items[0].FillArgb);
        Assert.Equal(0xFFFFFFFFu, screen.Items[0].ForegroundArgb);
        Assert.Equal(HmiColor.Transparent, screen.Items[1].FillArgb);
    }

    [Fact]
    public void Build_FrameWithoutFillKeepsOnlyOutline()
    {
        var display = new HmiDisplay(
            7, "Ekran", 2, [Element(1, colorBack: 1, colorFore: 3, hatchStyle: 99), Element(1, colorBack: 1, colorFore: 3)], []);

        var screen = HmiScreenBuilder.Build(display, NewMemory(), TestPalette());

        Assert.Equal(HmiColor.Transparent, screen.Items[0].FillArgb);
        Assert.Equal(0xFFFFFFFFu, screen.Items[0].ForegroundArgb);
        Assert.Equal(0xFF00FF00u, screen.Items[1].FillArgb);
    }

    [Fact]
    public void Build_BitVariableUsesTextAndColorsOfState()
    {
        var memory = NewMemory();
        var style = new HmiElementStyle(null, [new("STOP", 3, 0), new("PRACA", 2, 1)]);
        var display = new HmiDisplay(
            7, "Ekran", 2, [Element(5, varType: 2, varOperandType: CodeMb, varOperandAddress: 4, style: style)], []);

        var off = HmiScreenBuilder.Build(display, memory, TestPalette()).Items[0];
        memory.SetBit(new OperandAddress(OperandType.MB, 4), true);
        var on = HmiScreenBuilder.Build(display, memory, TestPalette()).Items[0];

        Assert.Equal(("STOP", 0xFFFFFFFFu, 0xFFFF0000u, true), (off.Text, off.ForegroundArgb, off.FillArgb, off.HasStateStyle));
        Assert.Equal(("PRACA", 0xFF0000FFu, 0xFF00FF00u, true), (on.Text, on.ForegroundArgb, on.FillArgb, on.HasStateStyle));
    }

    [Theory]
    [InlineData(0, "A")]
    [InlineData(1, "B")]
    [InlineData(2, "?")]
    [InlineData(-1, "?")]
    public void Build_TextListShowsTextForRegisterValue(int value, string expected)
    {
        var memory = NewMemory();
        var address = new OperandAddress(OperandType.MI, 9);
        memory.SetNumber(address, value);
        var style = new HmiElementStyle(null, [new("A", null, null), new("B", null, null)]);

        var item = Build(memory, Element(5, varType: 3, varOperandType: CodeMi, varOperandAddress: 9, style: style)).Items[0];

        Assert.Equal(expected, item.Text);
        Assert.Equal(address, item.EditAddress);
    }

    [Fact]
    public void Build_TextListWithoutTextsShowsNumber()
    {
        var memory = NewMemory();
        memory.SetNumber(new OperandAddress(OperandType.MI, 9), 5);

        var item = Build(memory, Element(5, varType: 3, varOperandType: CodeMi, varOperandAddress: 9)).Items[0];

        Assert.Equal("5", item.Text);
        Assert.False(item.HasStateStyle);
    }

    [Fact]
    public void Build_VariableTextColorComesFromStyle()
    {
        var element = Element(
            5, varType: 8, colorBack: 2, colorFore: 0, varOperandType: CodeMi, varOperandAddress: 1, style: new HmiElementStyle(3, []));

        var item = HmiScreenBuilder.Build(new HmiDisplay(7, "Ekran", 2, [element], []), NewMemory(), TestPalette()).Items[0];

        Assert.Equal(0xFFFFFFFFu, item.ForegroundArgb);
        Assert.Equal(0xFF0000FFu, item.FillArgb);
    }

    [Fact]
    public void Build_UsesDefaultBackgroundForEmptyDisplayColor()
    {
        var screen = Build(NewMemory());

        Assert.Equal(7, screen.DisplayId);
        Assert.Equal(HmiColor.DefaultBackground, screen.BackgroundArgb);
    }
}
