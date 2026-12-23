namespace VisionSimulator.Core.Engine;

/// <summary>The controller real-time clock (RTC): computer time plus an offset set by a client.</summary>
/// <remarks>
/// [WARNINGS AND CONSEQUENCES]
/// RESET and power failure do not change the clock (in the controller a battery keeps it running). The offset exists only
/// in the process memory and is lost when the program is closed. Reading and writing are thread-safe.
/// </remarks>
public sealed class PlcClock(TimeProvider timeProvider)
{
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private long _offsetTicks;

    /// <summary>Current controller time.</summary>
    public DateTime Now => _timeProvider.GetLocalNow().DateTime + TimeSpan.FromTicks(Interlocked.Read(ref _offsetTicks));

    /// <summary>Sets the controller clock as an offset from the computer time; the computer clock is not changed.</summary>
    public void Set(DateTime value) =>
        Interlocked.Exchange(ref _offsetTicks, value.Ticks - _timeProvider.GetLocalNow().DateTime.Ticks);

    /// <summary>Day of week in the controller numbering: 1 = Sunday, 7 = Saturday.</summary>
    public static int DayOfWeek(DateTime value) => (int)value.DayOfWeek + 1;
}
