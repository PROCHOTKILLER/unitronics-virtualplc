namespace VisionSimulator.Core.Memory;

/// <summary>
/// Licznik sterownika (operand C): zlicza zbocza narastające sygnału wejściowego;
/// bit wyjściowy jest ustawiony, gdy wartość bieżąca osiągnie nastawę (Preset &gt; 0).
/// </summary>
/// <remarks>
/// [OSTRZEŻENIA I KONSEKWENCJE]
/// Klasa nie jest bezpieczna wątkowo; dostęp wyłącznie pod <see cref="PlcMemory.SyncRoot"/>.
/// </remarks>
public sealed class PlcCounter
{
    /// <summary>Stan wejścia z ostatniego wywołania <see cref="Count"/> (pamięć zbocza).</summary>
    public bool PreviousInput { get; private set; }

    /// <summary>Nastawa licznika.</summary>
    public long Preset { get; set; }

    /// <summary>Wartość bieżąca.</summary>
    public long Current { get; set; }

    /// <summary>Bit licznika: 1, gdy Current &gt;= Preset (i Preset &gt; 0).</summary>
    public bool Output { get; set; }

    /// <summary>Jeden krok licznika: zlicza tylko przejście 0 → 1 sygnału <paramref name="input"/>.</summary>
    public void Count(bool input)
    {
        if (input && !PreviousInput && Current < int.MaxValue)
        {
            Current++;
        }

        PreviousInput = input;
        Output = Preset > 0 && Current >= Preset;
    }

    /// <summary>Zerowanie licznika (cewka R): Current = 0, bit = 0.</summary>
    public void Reset()
    {
        Current = 0;
        Output = false;
    }

    /// <summary>
    /// Odtwarza stan podtrzymany baterią. Pamięć zbocza jest częścią stanu, żeby sygnał obecny przed zanikiem
    /// i po nim nie został policzony drugi raz.
    /// </summary>
    public void Restore(long preset, long current, bool output, bool previousInput)
    {
        Preset = preset;
        Current = current;
        Output = output;
        PreviousInput = previousInput;
    }

    /// <summary>Zimny start: zeruje także nastawę i pamięć zbocza.</summary>
    public void Clear()
    {
        Preset = 0;
        PreviousInput = false;
        Reset();
    }
}
