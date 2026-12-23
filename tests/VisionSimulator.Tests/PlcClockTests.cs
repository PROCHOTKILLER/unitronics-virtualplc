using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Memory;

namespace VisionSimulator.Tests;

public sealed class PlcClockTests
{
    private static readonly DateTime Start = new(2026, 7, 12, 14, 59, 7);
    private static readonly long[] ExpectedRegisters = [7, 1459, 1207, 2026, 1, 14, 59, 12, 7];

    [Fact]
    public void Now_WithoutOffset_FollowsTimeProvider()
    {
        var time = new TestTimeProvider(Start);
        var clock = new PlcClock(time);

        Assert.Equal(Start, clock.Now);
        time.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(Start.AddSeconds(3), clock.Now);
    }

    [Fact]
    public void Set_ShiftsClock_AndTimeKeepsRunning()
    {
        var time = new TestTimeProvider(Start);
        var clock = new PlcClock(time);
        var target = new DateTime(2030, 1, 2, 3, 4, 5);

        clock.Set(target);

        Assert.Equal(target, clock.Now);
        time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(target.AddMinutes(1), clock.Now);
    }

    [Fact]
    public void DayOfWeek_CountsFromSunday()
    {
        Assert.Equal(1, PlcClock.DayOfWeek(new DateTime(2026, 7, 12)));
        Assert.Equal(7, PlcClock.DayOfWeek(new DateTime(2026, 7, 11)));
    }

    [Fact]
    public void SystemClockStep_WritesSystemIntegers()
    {
        var memory = new PlcMemory(PlcMemoryLayout.V350);
        var step = new SystemClockStep(new PlcClock(new TestTimeProvider(Start)));

        step.Execute(memory, new ScanContext(TimeSpan.Zero, 0, true));

        var registers = Enumerable.Range(30, 9)
            .Select(index => memory.GetNumber(new OperandAddress(OperandType.SI, index)))
            .ToArray();
        Assert.Equal(ExpectedRegisters, registers);
    }
}

/// <summary>Controllable test clock in the UTC time zone.</summary>
internal sealed class TestTimeProvider(DateTime start) : TimeProvider
{
    private DateTimeOffset _utcNow = new(DateTime.SpecifyKind(start, DateTimeKind.Utc));

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void Advance(TimeSpan by) => _utcNow += by;
}
