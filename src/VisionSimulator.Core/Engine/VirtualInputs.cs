using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Engine;

/// <summary>
/// Wirtualne wejścia sterownika: stany wejść cyfrowych i wartości rejestrów wejść analogowych ustawione przez
/// użytkownika, nakładane na pamięć w każdym skanie (odpowiednik przełącznika lub zadajnika na zaciskach).
/// </summary>
/// <remarks>
/// [ARCHITEKTURA I ADR]
/// Etap skanu po symulacji obiektu, a przed wymuszeniami: wejście ustawione ręcznie ma pierwszeństwo przed profilem,
/// a wymuszenie z <see cref="ForceTable"/> przed nim. Wejście niezajęte zostaje przy wartości z profilu, PCOM lub LAD.
/// Ustawienie przeżywa RESET jak przełącznik fizyczny — po wyczyszczeniu pamięci wywołaj <see cref="Reapply"/>.
/// [OSTRZEŻENIA I KONSEKWENCJE]
/// Stan chroni wyłącznie <see cref="PlcMemory.SyncRoot"/> (blokada wielowejściowa), więc metody można wołać także
/// z zajętą blokadą pamięci. <see cref="Changed"/> bywa zgłaszane z wątku skanu przy zajętej blokadzie — odbiorca
/// nie może czekać na inny wątek.
/// </remarks>
public sealed class VirtualInputs : IScanStep
{
    private readonly PlcMemory _memory;
    private readonly Dictionary<OperandAddress, Entry> _entries = [];

    public VirtualInputs(PlcMemory memory)
    {
        ArgumentNullException.ThrowIfNull(memory);
        _memory = memory;
    }

    /// <summary>Zdarzenie zmiany zestawu ustawionych wejść lub ich wartości.</summary>
    public event EventHandler? Changed;

    /// <summary>Czy adres może być wejściem wirtualnym: bit I albo rejestr całkowity (wartość wejścia analogowego).</summary>
    public static bool IsSupported(OperandAddress address) =>
        address.Type == OperandType.I
        || (!address.Type.IsBit() && !address.Type.IsTimerOrCounter() && address.Type != OperandType.MF);

    /// <summary>Ustawia wejście i trzyma wartość do zwolnienia; bit: 0 lub 1. Zapis do pamięci następuje od razu.</summary>
    /// <returns>False, gdy adres jest poza układem pamięci sterownika.</returns>
    public bool Set(OperandAddress address, long value)
    {
        RequireSupported(address);
        lock (_memory.SyncRoot)
        {
            if (!_memory.Contains(address))
            {
                return false;
            }

            _entries[address] = new Entry(value);
            Write(address, value);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Zwalnia wejście; ostatnia wartość zostaje w pamięci do zmiany przez profil, PCOM lub LAD.</summary>
    public bool Release(OperandAddress address)
    {
        bool removed;
        lock (_memory.SyncRoot)
        {
            removed = _entries.Remove(address);
        }

        if (removed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return removed;
    }

    /// <summary>Zwalnia wszystkie wejścia.</summary>
    public void ReleaseAll()
    {
        bool any;
        lock (_memory.SyncRoot)
        {
            any = _entries.Count > 0;
            _entries.Clear();
        }

        if (any)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Naciska przycisk chwilowy: odwraca stan wejścia I na czas trzymania (działa też dla styku NC).</summary>
    /// <returns>False, gdy adres jest poza układem pamięci sterownika.</returns>
    public bool BeginPulse(OperandAddress input)
    {
        if (input.Type != OperandType.I)
        {
            throw new ArgumentException($"{input} nie jest wejściem cyfrowym.", nameof(input));
        }

        lock (_memory.SyncRoot)
        {
            if (!_memory.Contains(input))
            {
                return false;
            }

            // [OBSŁUGA BŁĘDÓW, ANOMALII I PRZYPADKÓW BRZEGOWYCH (EDGE CASES)]
            // Ponowne naciśnięcie przed końcem poprzedniego impulsu zachowuje stan sprzed pierwszego naciśnięcia.
            Pulse pulse;
            if (_entries.TryGetValue(input, out var existing))
            {
                pulse = existing.Pulse ?? new Pulse(existing.Value, WasHeld: true);
            }
            else
            {
                pulse = new Pulse(_memory.GetBit(input) ? 1 : 0, WasHeld: false);
            }

            var pressed = pulse.ReturnValue == 0 ? 1 : 0;
            _entries[input] = new Entry(pressed) { Pulse = pulse };
            Write(input, pressed);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Zwalnia przycisk chwilowy: wraca stan sprzed naciśnięcia.</summary>
    /// <param name="input">Wejście naciśnięte przez <see cref="BeginPulse"/>.</param>
    /// <param name="isRunning">Sterownik w RUN — impuls kończy się dopiero po skanie, który go odczytał.</param>
    public void EndPulse(OperandAddress input, bool isRunning)
    {
        lock (_memory.SyncRoot)
        {
            if (!_entries.TryGetValue(input, out var entry) || entry.Pulse is null)
            {
                return;
            }

            // [INTENCJA I POWÓD DZIAŁANIA]
            // Klik krótszy niż skan zginąłby bez śladu, więc w RUN zwolnienie czeka na pierwszy skan z naciśnięciem.
            // W STOP skanu nie ma: stan wraca od razu, inaczej wejście wyglądałoby na zablokowane.
            if (isRunning && !entry.IsScanned)
            {
                entry.IsPulseEnding = true;
                return;
            }

            FinishPulse(input, entry.Pulse);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Zapisuje ustawione wejścia do pamięci; wołać po jej wyczyszczeniu (RESET).</summary>
    public void Reapply()
    {
        lock (_memory.SyncRoot)
        {
            foreach (var (address, entry) in _entries)
            {
                Write(address, entry.Value);
            }
        }
    }

    /// <summary>Kopia ustawionych wejść (bity jako 0 lub 1), niezależna od dalszych zmian.</summary>
    public IReadOnlyDictionary<OperandAddress, long> Snapshot()
    {
        lock (_memory.SyncRoot)
        {
            return _entries.ToDictionary(e => e.Key, e => e.Value.Value);
        }
    }

    /// <summary>Czy wejście jest ustawione ręcznie.</summary>
    public bool IsHeld(OperandAddress address)
    {
        lock (_memory.SyncRoot)
        {
            return _entries.ContainsKey(address);
        }
    }

    public void Execute(PlcMemory memory, ScanContext context)
    {
        var changed = false;
        lock (_memory.SyncRoot)
        {
            if (_entries.Count == 0)
            {
                return;
            }

            List<OperandAddress>? ending = null;
            foreach (var (address, entry) in _entries)
            {
                if (entry is { IsPulseEnding: true, IsScanned: true })
                {
                    (ending ??= []).Add(address);
                    continue;
                }

                Write(address, entry.Value);
                entry.IsScanned = true;
            }

            if (ending is not null)
            {
                foreach (var address in ending)
                {
                    FinishPulse(address, _entries[address].Pulse!);
                }

                changed = true;
            }
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void FinishPulse(OperandAddress input, Pulse pulse)
    {
        Write(input, pulse.ReturnValue);
        if (pulse.WasHeld)
        {
            _entries[input] = new Entry(pulse.ReturnValue);
        }
        else
        {
            _entries.Remove(input);
        }
    }

    private void Write(OperandAddress address, long value)
    {
        if (address.Type.IsBit())
        {
            _memory.SetBit(address, value != 0);
        }
        else
        {
            _memory.SetNumber(address, value);
        }
    }

    private static void RequireSupported(OperandAddress address)
    {
        if (!IsSupported(address))
        {
            throw new ArgumentException($"{address} nie może być wejściem wirtualnym (dozwolone: I oraz rejestry całkowite).", nameof(address));
        }
    }

    private sealed record Pulse(long ReturnValue, bool WasHeld);

    private sealed class Entry(long value)
    {
        public long Value { get; } = value;

        public Pulse? Pulse { get; init; }

        /// <summary>Skan nałożył już tę wartość, więc program ją odczytał.</summary>
        public bool IsScanned { get; set; }

        public bool IsPulseEnding { get; set; }
    }
}
