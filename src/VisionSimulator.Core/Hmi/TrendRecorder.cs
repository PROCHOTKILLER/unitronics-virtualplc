using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;

namespace VisionSimulator.Core.Hmi;

/// <summary>Ostatnie próbki trendu, od najstarszej do najnowszej; kolejność krzywych jak w <see cref="HmiTrend.Curves"/>.</summary>
/// <param name="Trend">Definicja trendu.</param>
/// <param name="IsRunning">Czy trend zbiera próbki.</param>
/// <param name="Samples">Próbki: pierwszy wymiar to próbka, drugi krzywa; null = rejestr krzywej poza pamięcią.</param>
public sealed record TrendWindow(HmiTrend Trend, bool IsRunning, IReadOnlyList<long?[]> Samples);

/// <summary>Krok skanu: zapisuje próbki rejestrów do historii trendów.</summary>
/// <remarks>
/// [ARCHITEKTURA I ADR]
/// Próbki zbiera cykl skanu, a nie widok, więc historia powstaje także wtedy, gdy ekran z wykresem nie jest wyświetlany.
/// Bit Run/Stop trendu: przejście 0→1 kasuje historię i zaczyna zapis, przejście 1→0 zatrzymuje wykres.
/// </remarks>
public sealed class TrendRecorder : IScanStep
{
    /// <summary>Górna granica historii jednego trendu, niezależnie od wartości w pliku projektu.</summary>
    public const int MaxHistoryPoints = 10_000;

    /// <summary>Historia używana, gdy projekt nie podaje liczby próbek.</summary>
    public const int DefaultHistoryPoints = 960;

    private Track[] _tracks = [];

    /// <summary>Podmienia trendy po wczytaniu projektu; dotychczasowa historia przepada.</summary>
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
    /// Zwraca najwyżej <paramref name="count"/> ostatnich próbek albo null dla nieznanego trendu.
    /// Wywołujący musi trzymać <c>lock (memory.SyncRoot)</c>, bo historię dopisuje wątek skanu.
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
                // [INTENCJA I POWÓD DZIAŁANIA]
                // Zatrzymany trend zachowuje wykres, ale zimny start sterownika nie może pokazywać próbek sprzed niego.
                // Po zaniku zasilania bit Run/Stop i próbki pochodzą z pamięci podtrzymywanej, więc wykres trwa dalej.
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

            // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
            // Po dłuższej przerwie skanu zapisujemy jedną próbkę, bo wartości z czasu przerwy nie istnieją.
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
