namespace VisionSimulator.Core.Memory;

/// <summary>Stan timera podtrzymany baterią.</summary>
public sealed record RetainedTimer(long Preset, long Current, bool Output, bool Enabled);

/// <summary>Stan licznika podtrzymany baterią, razem z pamięcią zbocza wejścia.</summary>
public sealed record RetainedCounter(long Preset, long Current, bool Output, bool Input);

/// <summary>
/// Kopia pamięci podtrzymywanej baterią (MB, MI, ML, DW, MF, T, C). Zapisane są tylko wartości różne od zera,
/// więc plik pozostaje mały i czytelny.
/// </summary>
public sealed record RetainedMemorySnapshot
{
    public const int CurrentFormat = 1;

    /// <summary>Wersja formatu pliku; brak pola oznacza plik nierozpoznany.</summary>
    public required int Format { get; init; }

    /// <summary>Układ pamięci, z którego pochodzi kopia (informacyjnie).</summary>
    public string Model { get; init; } = string.Empty;

    /// <summary>Nazwa projektu (informacyjnie).</summary>
    public string Project { get; init; } = string.Empty;

    /// <summary>Numery bitów MB o wartości 1.</summary>
    public IReadOnlyList<int> Mb { get; init; } = [];

    public IReadOnlyDictionary<int, long> Mi { get; init; } = new Dictionary<int, long>();

    public IReadOnlyDictionary<int, long> Ml { get; init; } = new Dictionary<int, long>();

    public IReadOnlyDictionary<int, long> Dw { get; init; } = new Dictionary<int, long>();

    public IReadOnlyDictionary<int, float> Mf { get; init; } = new Dictionary<int, float>();

    public IReadOnlyDictionary<int, RetainedTimer> T { get; init; } = new Dictionary<int, RetainedTimer>();

    public IReadOnlyDictionary<int, RetainedCounter> C { get; init; } = new Dictionary<int, RetainedCounter>();

    /// <summary>
    /// Numery wejść I oznaczonych przez użytkownika jako styki NC. To ustawienie symulatora, a nie pamięć sterownika,
    /// więc <see cref="Capture"/> i <see cref="Restore"/> go nie dotyczą.
    /// </summary>
    public IReadOnlyList<int> NcInputs { get; init; } = [];

    /// <summary>Odczytuje pamięć podtrzymywaną pod <see cref="PlcMemory.SyncRoot"/>.</summary>
    public static RetainedMemorySnapshot Capture(PlcMemory memory, string project)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(project);

        lock (memory.SyncRoot)
        {
            return new RetainedMemorySnapshot
            {
                Format = CurrentFormat,
                Model = memory.Layout.Model,
                Project = project,
                Mb = CaptureBits(memory),
                Mi = CaptureNumbers(memory, OperandType.MI),
                Ml = CaptureNumbers(memory, OperandType.ML),
                Dw = CaptureNumbers(memory, OperandType.DW),
                Mf = CaptureFloats(memory),
                T = CaptureTimers(memory),
                C = CaptureCounters(memory),
            };
        }
    }

    /// <summary>
    /// Wpisuje kopię do pamięci pod <see cref="PlcMemory.SyncRoot"/> i zwraca liczbę pominiętych adresów spoza układu.
    /// Wartości zerowych kopia nie zawiera, więc pamięć trzeba wcześniej wyzerować.
    /// </summary>
    public int Restore(PlcMemory memory)
    {
        ArgumentNullException.ThrowIfNull(memory);
        var skipped = 0;

        lock (memory.SyncRoot)
        {
            foreach (var index in Mb)
            {
                var address = new OperandAddress(OperandType.MB, index);
                if (CanRestore(memory, address, ref skipped))
                {
                    memory.SetBit(address, true);
                }
            }

            RestoreNumbers(memory, OperandType.MI, Mi, ref skipped);
            RestoreNumbers(memory, OperandType.ML, Ml, ref skipped);
            RestoreNumbers(memory, OperandType.DW, Dw, ref skipped);

            foreach (var (index, value) in Mf)
            {
                if (CanRestore(memory, new OperandAddress(OperandType.MF, index), ref skipped))
                {
                    memory.SetFloat(index, value);
                }
            }

            // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
            // Plik może być edytowany ręcznie, dlatego wpis null w słowniku liczymy jako pominięty.
            foreach (var (index, timer) in T)
            {
                if (CanRestore(memory, new OperandAddress(OperandType.T, index), ref skipped, timer is not null))
                {
                    memory.GetTimer(index).Restore(timer!.Preset, timer.Current, timer.Output, timer.Enabled);
                }
            }

            foreach (var (index, counter) in C)
            {
                if (CanRestore(memory, new OperandAddress(OperandType.C, index), ref skipped, counter is not null))
                {
                    memory.GetCounter(index).Restore(counter!.Preset, counter.Current, counter.Output, counter.Input);
                }
            }
        }

        return skipped;
    }

    private static List<int> CaptureBits(PlcMemory memory)
    {
        var result = new List<int>();
        for (var i = 0; i < memory.GetCapacity(OperandType.MB); i++)
        {
            if (memory.GetBit(new OperandAddress(OperandType.MB, i)))
            {
                result.Add(i);
            }
        }

        return result;
    }

    private static Dictionary<int, long> CaptureNumbers(PlcMemory memory, OperandType type)
    {
        var result = new Dictionary<int, long>();
        for (var i = 0; i < memory.GetCapacity(type); i++)
        {
            var value = memory.GetNumber(new OperandAddress(type, i));
            if (value != 0)
            {
                result.Add(i, value);
            }
        }

        return result;
    }

    private static Dictionary<int, float> CaptureFloats(PlcMemory memory)
    {
        var result = new Dictionary<int, float>();
        for (var i = 0; i < memory.GetCapacity(OperandType.MF); i++)
        {
            var value = memory.GetFloat(i);
            if (value != 0f)
            {
                result.Add(i, value);
            }
        }

        return result;
    }

    private static Dictionary<int, RetainedTimer> CaptureTimers(PlcMemory memory)
    {
        var result = new Dictionary<int, RetainedTimer>();
        for (var i = 0; i < memory.GetCapacity(OperandType.T); i++)
        {
            var timer = memory.GetTimer(i);
            if (timer.Preset != 0 || timer.Current != 0 || timer.Output || timer.Enabled)
            {
                result.Add(i, new RetainedTimer(timer.Preset, timer.Current, timer.Output, timer.Enabled));
            }
        }

        return result;
    }

    private static Dictionary<int, RetainedCounter> CaptureCounters(PlcMemory memory)
    {
        var result = new Dictionary<int, RetainedCounter>();
        for (var i = 0; i < memory.GetCapacity(OperandType.C); i++)
        {
            var counter = memory.GetCounter(i);
            if (counter.Preset != 0 || counter.Current != 0 || counter.Output || counter.PreviousInput)
            {
                result.Add(i, new RetainedCounter(counter.Preset, counter.Current, counter.Output, counter.PreviousInput));
            }
        }

        return result;
    }

    private static void RestoreNumbers(
        PlcMemory memory, OperandType type, IReadOnlyDictionary<int, long> values, ref int skipped)
    {
        foreach (var (index, value) in values)
        {
            var address = new OperandAddress(type, index);
            if (CanRestore(memory, address, ref skipped))
            {
                memory.SetNumber(address, value);
            }
        }
    }

    private static bool CanRestore(PlcMemory memory, OperandAddress address, ref int skipped, bool hasValue = true)
    {
        if (hasValue && memory.Contains(address))
        {
            return true;
        }

        skipped++;
        return false;
    }
}
