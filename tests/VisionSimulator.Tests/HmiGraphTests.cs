using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Hmi;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Tests;

/// <summary>Testy bargrafu, wykresu trendu i zapisu próbek na danych syntetycznych.</summary>
public sealed class HmiGraphTests
{
    // Kody typów operandów VisiLogic (VisiLogicOperandCodes): 1 = MB, 3 = MI, 37 = stała.
    private const int CodeMb = 1;
    private const int CodeMi = 3;
    private const int CodeConstant = 37;

    private const int RunBit = 5;
    private const int HideBit = 30;
    private const int FrontRegister = 20;

    // Paleta testowa: 0 = czerwony, 1 = zielony, 2 = niebieski, 3 = biały (wpis: B, G, R, numer).
    private const uint Red = 0xFFFF0000;
    private const uint Green = 0xFF00FF00;
    private const uint Blue = 0xFF0000FF;
    private const uint White = 0xFFFFFFFF;

    private static readonly HmiTrend Trend = new(
        2,
        "Trend",
        TimeSpan.FromSeconds(1),
        3,
        RunBit,
        [
            new HmiTrendCurve(9, 10, new HmiLimit(CodeConstant, 0, 0), new HmiLimit(CodeConstant, 0, 100), "PV", 0),
            new HmiTrendCurve(10, 11, new HmiLimit(CodeConstant, 0, 0), new HmiLimit(CodeMi, 12), "SP", 1),
        ]);

    private static readonly HmiTrendSettings TrendStyle = new(
        2, 50, 4, 5, 4, true, true, 2, 3, 3, 3, 0, 0,
        [new HmiTrendCurveStyle(9, "PV", 0, 0, 0), new HmiTrendCurveStyle(10, "SP", 1, CodeMb, HideBit)]);

    private static PlcMemory NewMemory() => new(PlcMemoryLayout.V350);

    private static OperandAddress Mi(int index) => new(OperandType.MI, index);

    private static OperandAddress Mb(int index) => new(OperandType.MB, index);

    private static ScanContext Scan(int milliseconds, bool isFirst = false) => new(TimeSpan.FromMilliseconds(milliseconds), 1, isFirst);

    private static HmiRenderItem BuildItem(PlcMemory memory, int varType, int operand, HmiElementStyle style, TrendRecorder? trends = null)
    {
        var element = new HmiElement(
            1, 5, varType, "", 0, 0, 100, 60, 0, 3, CodeMi, operand, HmiElement.DefaultTouchOperandType, -1, -1, true, 0, style);
        var palette = HmiPalette.Parse([0, 0, 255, 0, 0, 255, 0, 1, 255, 0, 0, 2, 255, 255, 255, 3]);
        return HmiScreenBuilder.Build(new HmiDisplay(1, "Ekran", 0, [element], []), memory, palette, trends: trends).Items[0];
    }

    private static TrendRecorder NewRecorder()
    {
        var recorder = new TrendRecorder();
        recorder.Load([Trend]);
        return recorder;
    }

    private static string Values(TrendRecorder recorder, int count) =>
        string.Join(',', recorder.Read(2, count)!.Samples.Select(s => s[0]));

    [Theory]
    [InlineData(-5, 0, 0)]
    [InlineData(0, 0, 0)]
    [InlineData(1, 1, 0)]
    [InlineData(75, 7, 1)]
    [InlineData(100, 7, 3)]
    [InlineData(400, 7, 3)]
    public void Bargraph_LightsSegmentsInZoneColors(int value, int green, int red)
    {
        var memory = NewMemory();
        memory.SetNumber(Mi(1), value);
        var settings = new HmiBargraphSettings(3, 10, 0, 100, [new HmiBargraphZone(0, 3, 1), new HmiBargraphZone(70, 2, 0)]);

        var item = BuildItem(memory, 24, 1, new HmiElementStyle(null, []) { Bargraph = settings });

        Assert.Empty(item.Text);
        Assert.Equal(Math.Clamp(value, 0, 100) / 100.0, item.Ratio!.Value, 6);
        Assert.Equal(HmiBargraphDirection.Right, item.Bargraph!.Direction);
        var segments = item.Bargraph.SegmentArgb;
        Assert.Equal((green, red), (segments.Count(c => c == Green), segments.Count(c => c == Red)));
        Assert.Equal((7 - green, 3 - red), (segments.Count(c => c == White), segments.Count(c => c == Blue)));
    }

    [Fact]
    public void Recorder_SamplesAtIntervalAndKeepsLatestPoints()
    {
        var memory = NewMemory();
        var recorder = NewRecorder();
        memory.SetBit(Mb(RunBit), true);

        memory.SetNumber(Mi(10), 1);
        recorder.Execute(memory, Scan(0, isFirst: true));
        memory.SetNumber(Mi(10), 2);
        recorder.Execute(memory, Scan(600));
        Assert.Equal("1", Values(recorder, 10));
        recorder.Execute(memory, Scan(600));
        memory.SetNumber(Mi(10), 3);
        recorder.Execute(memory, Scan(800));
        Assert.Equal("1,2,3", Values(recorder, 10));
        memory.SetNumber(Mi(10), 4);
        recorder.Execute(memory, Scan(1000));

        Assert.Equal("2,3,4", Values(recorder, 10));
        Assert.Equal("3,4", Values(recorder, 2));
        Assert.Null(recorder.Read(99, 10));
    }

    [Fact]
    public void Recorder_StopFreezesHistoryAndStartClearsIt()
    {
        var memory = NewMemory();
        var recorder = NewRecorder();
        memory.SetNumber(Mi(10), 1);
        memory.SetBit(Mb(RunBit), true);
        recorder.Execute(memory, Scan(25));

        memory.SetBit(Mb(RunBit), false);
        recorder.Execute(memory, Scan(5000));
        Assert.False(recorder.Read(2, 10)!.IsRunning);
        Assert.Equal("1", Values(recorder, 10));

        memory.SetNumber(Mi(10), 9);
        memory.SetBit(Mb(RunBit), true);
        recorder.Execute(memory, Scan(25));
        Assert.True(recorder.Read(2, 10)!.IsRunning);
        Assert.Equal("9", Values(recorder, 10));
    }

    [Fact]
    public void Recorder_ColdStartClearsStoppedTrend()
    {
        var memory = NewMemory();
        var recorder = NewRecorder();
        memory.SetBit(Mb(RunBit), true);
        recorder.Execute(memory, Scan(25));
        memory.SetBit(Mb(RunBit), false);

        recorder.Execute(memory, Scan(25, isFirst: true));

        Assert.Empty(recorder.Read(2, 10)!.Samples);
    }

    [Fact]
    public void Recorder_PowerCycleKeepsSamples()
    {
        var memory = NewMemory();
        var recorder = NewRecorder();
        memory.SetBit(Mb(RunBit), true);
        recorder.Execute(memory, Scan(25));
        var before = recorder.Read(2, 10)!.Samples.Count;

        recorder.Execute(memory, Scan(25, isFirst: true) with { MemoryRetained = true });

        Assert.True(before > 0);
        Assert.True(recorder.Read(2, 10)!.Samples.Count >= before);
    }

    [Fact]
    public void Trend_ScalesPointsAndPutsSelectedCurveOnTop()
    {
        var memory = NewMemory();
        var recorder = NewRecorder();
        memory.SetNumber(Mi(10), 50);
        memory.SetNumber(Mi(11), 300);
        memory.SetNumber(Mi(12), 200);
        memory.SetBit(Mb(RunBit), true);
        recorder.Execute(memory, Scan(25));
        var style = new HmiElementStyle(null, []) { Trend = TrendStyle };

        var first = BuildItem(memory, 23, FrontRegister, style, recorder);
        var trend = first.Trend!;
        Assert.Equal(Blue, first.FillArgb);
        Assert.Empty(first.Text);
        Assert.False(first.IsKeypadEntry);
        Assert.Equal(Mi(FrontRegister), first.EditAddress);
        Assert.True(trend.IsRunning && trend.ShowGrid);
        Assert.Equal(("PV", "0", "100", Red), (trend.FrontName, trend.FrontMinimum, trend.FrontMaximum, trend.FrontArgb));
        Assert.Equal((2, 2), (trend.CurveCount, trend.Lines.Count));
        Assert.Equal((Red, 0.5), (trend.Lines[1].Argb, Assert.Single(trend.Lines[1].Points)!.Value));
        Assert.Equal((Green, 1.0), (trend.Lines[0].Argb, Assert.Single(trend.Lines[0].Points)!.Value));

        Assert.True(HmiTouch.NextCurve(memory, Mi(FrontRegister), trend.CurveCount));
        var second = BuildItem(memory, 23, FrontRegister, style, recorder).Trend!;
        Assert.Equal(("SP", "200", Green), (second.FrontName, second.FrontMaximum, second.Lines[1].Argb));

        memory.SetBit(Mb(HideBit), true);
        var hidden = BuildItem(memory, 23, FrontRegister, style, recorder).Trend!;
        Assert.Equal(Red, Assert.Single(hidden.Lines).Argb);
        Assert.Equal(2, hidden.CurveCount);
    }

    [Fact]
    public void Trend_WithEmptyAxisRangeHasNoPoints()
    {
        var memory = NewMemory();
        var recorder = NewRecorder();
        memory.SetBit(Mb(RunBit), true);
        recorder.Execute(memory, Scan(25));

        var trend = BuildItem(memory, 23, FrontRegister, new HmiElementStyle(null, []) { Trend = TrendStyle }, recorder).Trend!;

        Assert.Empty(trend.Lines[0].Points);
        Assert.Single(trend.Lines[1].Points);
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 2)]
    [InlineData(2, 3)]
    [InlineData(3, 1)]
    [InlineData(-4, 2)]
    [InlineData(500, 2)]
    public void NextCurve_WrapsAndTreatsUnknownNumberAsFirst(int current, int expected)
    {
        var memory = NewMemory();
        memory.SetNumber(Mi(FrontRegister), current);

        Assert.True(HmiTouch.NextCurve(memory, Mi(FrontRegister), 3));
        Assert.Equal(expected, memory.GetNumber(Mi(FrontRegister)));
    }

    [Fact]
    public void NextCurve_RejectsBitAndMissingCurves()
    {
        var memory = NewMemory();

        Assert.False(HmiTouch.NextCurve(memory, Mb(1), 3));
        Assert.False(HmiTouch.NextCurve(memory, Mi(FrontRegister), 0));
        Assert.False(HmiTouch.NextCurve(memory, Mi(1_000_000), 3));
    }

    [Fact]
    public void Number_GetsPostfixAndLimitsButUnknownValueDoesNot()
    {
        var memory = NewMemory();
        memory.SetNumber(Mi(1), 12);
        var limits = new HmiEntryLimits(new HmiLimit(CodeConstant, 0, 0), new HmiLimit(CodeConstant, 0, 50));
        var style = new HmiElementStyle(null, []) { Postfix = " kg", EntryLimits = limits };

        var known = BuildItem(memory, 8, 1, style);
        var unknown = BuildItem(memory, 8, 1_000_000, style);

        Assert.Equal("12 kg", known.Text);
        Assert.Equal(limits, known.EditLimits);
        Assert.Equal("?", unknown.Text);
        Assert.Null(unknown.EditLimits);
    }
}
