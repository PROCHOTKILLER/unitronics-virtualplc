namespace VisionSimulator.Core.Engine;

/// <summary>Zegar czasu rzeczywistego (RTC) sterownika: czas komputera plus przesunięcie ustawione przez klienta.</summary>
/// <remarks>
/// [OSTRZEŻENIA I KONSEKWENCJE]
/// RESET i zanik zasilania nie zmieniają zegara (w sterowniku podtrzymuje go bateria). Przesunięcie istnieje tylko
/// w pamięci procesu i znika po zamknięciu programu. Odczyt i zapis są bezpieczne wątkowo.
/// </remarks>
public sealed class PlcClock(TimeProvider timeProvider)
{
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private long _offsetTicks;

    /// <summary>Bieżący czas sterownika.</summary>
    public DateTime Now => _timeProvider.GetLocalNow().DateTime + TimeSpan.FromTicks(Interlocked.Read(ref _offsetTicks));

    /// <summary>Ustawia zegar sterownika jako przesunięcie względem czasu komputera; zegara komputera nie zmienia.</summary>
    public void Set(DateTime value) =>
        Interlocked.Exchange(ref _offsetTicks, value.Ticks - _timeProvider.GetLocalNow().DateTime.Ticks);

    /// <summary>Dzień tygodnia w numeracji sterownika: 1 = niedziela, 7 = sobota.</summary>
    public static int DayOfWeek(DateTime value) => (int)value.DayOfWeek + 1;
}
