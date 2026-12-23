using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Ladder;

/// <summary>Counter of execution anomalies (division by zero, operand out of range, calls nested too deeply).</summary>
/// <remarks>
/// [PERFORMANCE]
/// An anomaly can repeat in every scan, so the message is composed only when it is read
/// (<see cref="LastMessage"/>), and the scan stores only numbers and the constant reason text.
/// </remarks>
internal sealed class AnomalyCounter
{
    private long _count;
    private int _lastElementId;
    private string _lastReason = string.Empty;

    public long Count => Interlocked.Read(ref _count);

    public string? LastMessage
    {
        get
        {
            var reason = Volatile.Read(ref _lastReason);
            return reason.Length == 0
                ? null
                : TextFormat.Format(CoreText.Ladder_AnomalyLocation, Volatile.Read(ref _lastElementId), reason);
        }
    }

    public void Report(int elementId, string reason)
    {
        Interlocked.Increment(ref _count);
        Volatile.Write(ref _lastElementId, elementId);
        Volatile.Write(ref _lastReason, reason);
    }

    public void Clear()
    {
        Interlocked.Exchange(ref _count, 0);
        Volatile.Write(ref _lastReason, string.Empty);
    }
}
