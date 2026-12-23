using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Engine;

/// <summary>
/// Virtual inputs of the controller: states of digital inputs and values of analog input registers set by the
/// user, applied to memory in every scan (the equivalent of a switch or a signal source on the terminals).
/// </summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// A scan step after the plant simulation and before the forces: a manually set input takes precedence over the profile,
/// and a force from <see cref="ForceTable"/> takes precedence over it. An input that is not held keeps the value from the
/// profile, PCOM or LAD. A setting survives RESET like a physical switch; after clearing the memory call
/// <see cref="Reapply"/>.
/// [WARNINGS AND CONSEQUENCES]
/// The state is protected only by <see cref="PlcMemory.SyncRoot"/> (a reentrant lock), so the methods can also be called
/// while the memory lock is held. <see cref="Changed"/> may be raised from the scan thread while the lock is held;
/// the receiver must not wait for another thread.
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

    /// <summary>Event raised when the set of held inputs or their values change.</summary>
    public event EventHandler? Changed;

    /// <summary>Whether the address can be a virtual input: an I bit or an integer register (analog input value).</summary>
    public static bool IsSupported(OperandAddress address) =>
        address.Type == OperandType.I
        || (!address.Type.IsBit() && !address.Type.IsTimerOrCounter() && address.Type != OperandType.MF);

    /// <summary>Sets an input and holds the value until release; a bit: 0 or 1. The value is written to memory at once.</summary>
    /// <returns>False when the address is outside the controller memory layout.</returns>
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

    /// <summary>Releases an input; the last value stays in memory until the profile, PCOM or LAD changes it.</summary>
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

    /// <summary>Releases all inputs.</summary>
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

    /// <summary>Presses a momentary button: inverts the state of the I input while held (also works for an NC contact).</summary>
    /// <returns>False when the address is outside the controller memory layout.</returns>
    public bool BeginPulse(OperandAddress input)
    {
        if (input.Type != OperandType.I)
        {
            throw new ArgumentException($"{input} is not a digital input.", nameof(input));
        }

        lock (_memory.SyncRoot)
        {
            if (!_memory.Contains(input))
            {
                return false;
            }

            // [ERROR HANDLING AND EDGE CASES]
            // A new press before the previous pulse has ended keeps the state from before the first press.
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

    /// <summary>Releases a momentary button: the state from before the press returns.</summary>
    /// <param name="input">The input pressed by <see cref="BeginPulse"/>.</param>
    /// <param name="isRunning">The controller is in RUN; the pulse ends only after the scan that has read it.</param>
    public void EndPulse(OperandAddress input, bool isRunning)
    {
        lock (_memory.SyncRoot)
        {
            if (!_entries.TryGetValue(input, out var entry) || entry.Pulse is null)
            {
                return;
            }

            // [INTENT AND RATIONALE]
            // A click shorter than a scan would be lost without trace, so in RUN the release waits for the first scan
            // with the press. In STOP there is no scan: the state returns at once, otherwise the input would look stuck.
            if (isRunning && !entry.IsScanned)
            {
                entry.IsPulseEnding = true;
                return;
            }

            FinishPulse(input, entry.Pulse);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Writes the held inputs to memory; call it after the memory has been cleared (RESET).</summary>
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

    /// <summary>A copy of the held inputs (bits as 0 or 1), independent of later changes.</summary>
    public IReadOnlyDictionary<OperandAddress, long> Snapshot()
    {
        lock (_memory.SyncRoot)
        {
            return _entries.ToDictionary(e => e.Key, e => e.Value.Value);
        }
    }

    /// <summary>Whether the input is set manually.</summary>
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
            throw new ArgumentException($"{address} cannot be a virtual input (allowed: I and integer registers).", nameof(address));
        }
    }

    private sealed record Pulse(long ReturnValue, bool WasHeld);

    private sealed class Entry(long value)
    {
        public long Value { get; } = value;

        public Pulse? Pulse { get; init; }

        /// <summary>A scan has already applied this value, so the program has read it.</summary>
        public bool IsScanned { get; set; }

        public bool IsPulseEnding { get; set; }
    }
}
