using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Hmi;

/// <summary>Latest trend samples, from the oldest to the newest; curve order as in <see cref="HmiTrend.Curves"/>.</summary>
/// <param name="Trend">Trend definition.</param>
/// <param name="IsRunning">Whether the trend is collecting samples.</param>
/// <param name="Samples">Samples: first dimension is the sample, second the curve; null = curve register outside memory.</param>
public sealed record TrendWindow(HmiTrend Trend, bool IsRunning, IReadOnlyList<long?[]> Samples);

/// <summary>Scan step: writes register samples to the trend history.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// The scan cycle collects the samples, not the view, so the history is built also when the display with the graph is not
/// shown. Trend Run/Stop bit: a 0→1 transition clears the history and starts recording, a 1→0 transition stops the graph.
/// </remarks>
public sealed class TrendRecorder : IScanStep
{
    /// <summary>Upper limit of the history of one trend, regardless of the value in the project file.</summary>
    public const int MaxHistoryPoints = 10_000;

    /// <summary>History length used when the project gives no number of samples.</summary>
    public const int DefaultHistoryPoints = 960;

    private Track[] _tracks = [];

    /// <summary>Replaces the trends after a project is loaded; the previous history is lost.</summary>
    public void Load(IReadOnlyList<HmiTrend> trends)
    {
        ArgumentNullException.ThrowIfNull(trends);
        Volatile.Write(ref _tracks, trends.Select(t => new Track(t)).ToArray());
    }

    public void Execute(PlcMemory memory, ScanContext context)
    {
        ArgumentNullException.ThrowIfNull(memory);

        foreach (var track in Volatile.Read(ref _tracks))
        {
            track.Update(memory, context);
        }
    }

    /// <summary>
    /// Returns at most <paramref name="count"/> latest samples, or null for an unknown trend.
    /// The caller must hold <c>lock (memory.SyncRoot)</c>, because the scan thread appends to the history.
    /// </summary>
    public TrendWindow? Read(int trendId, int count)
    {
        var track = Array.Find(Volatile.Read(ref _tracks), t => t.Trend.Id == trendId);
        return track is null ? null : new TrendWindow(track.Trend, track.IsRunning, track.Latest(count));
    }

    private sealed class Track(HmiTrend trend)
    {
        private readonly Queue<long?[]> _samples = new();
        private readonly int _capacity = trend.HistoryPoints > 0 ? Math.Min(trend.HistoryPoints, MaxHistoryPoints) : DefaultHistoryPoints;
        private TimeSpan _elapsed;

        public HmiTrend Trend { get; } = trend;

        public bool IsRunning { get; private set; }

        public void Update(PlcMemory memory, ScanContext context)
        {
            var wasRunning = IsRunning && !context.IsColdStart;
            IsRunning = ReadRunBit(memory);
            if (!IsRunning)
            {
                // [INTENT AND RATIONALE]
                // A stopped trend keeps its graph, but after a controller cold start it must not show samples from before it.
                // After a power failure the Run/Stop bit and the samples come from retained memory, so the graph continues.
                if (context.IsColdStart)
                {
                    _samples.Clear();
                }

                return;
            }

            if (!wasRunning)
            {
                _samples.Clear();
                _elapsed = TimeSpan.Zero;
                AddSample(memory);
                return;
            }

            _elapsed += context.Elapsed;
            if (_elapsed < Trend.SamplingInterval)
            {
                return;
            }

            // [ERROR HANDLING AND EDGE CASES]
            // After a longer scan break one sample is written, because values from the time of the break do not exist.
            _elapsed = Trend.SamplingInterval > TimeSpan.Zero
                ? TimeSpan.FromTicks(_elapsed.Ticks % Trend.SamplingInterval.Ticks)
                : TimeSpan.Zero;
            AddSample(memory);
        }

        public long?[][] Latest(int count) => [.. _samples.Skip(Math.Max(_samples.Count - Math.Max(count, 0), 0))];

        private bool ReadRunBit(PlcMemory memory)
        {
            if (Trend.RunAddress < 0)
            {
                return true;
            }

            var address = new OperandAddress(OperandType.MB, Trend.RunAddress);
            return memory.Contains(address) && memory.GetBit(address);
        }

        private void AddSample(PlcMemory memory)
        {
            var sample = new long?[Trend.Curves.Count];
            for (var n = 0; n < sample.Length; n++)
            {
                var index = Trend.Curves[n].Address;
                var address = new OperandAddress(OperandType.MI, index);
                sample[n] = index >= 0 && memory.Contains(address) ? memory.GetNumber(address) : null;
            }

            if (_samples.Count >= _capacity)
            {
                _samples.Dequeue();
            }

            _samples.Enqueue(sample);
        }
    }
}
