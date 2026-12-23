using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Modbus;

/// <summary>Image of the controller inputs written by Modbus clients, applied to memory in every scan.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// A scan stage after the plant simulation and before <see cref="VirtualInputs"/>: a sensor from an external simulation
/// takes precedence over the profile, and a manual setting and a force take precedence over it. The image is kept by
/// Modbus numbers, so it survives RESET and a project change; a client that sends only changes will not repeat sensor states.
/// [WARNINGS AND CONSEQUENCES]
/// The state is protected only by <see cref="PlcMemory.SyncRoot"/>. After a client disconnects, the inputs it wrote
/// drop to 0 (broken wire), and control over them returns to the profile and the panel.
/// </remarks>
public sealed class ModbusInputs : IScanStep
{
    /// <summary>Number of available registers; registers without an I/O point are stored but do not reach the controller.</summary>
    public const int RegisterCount = 64;

    private readonly PlcMemory _memory;
    private readonly VirtualInputs _manual;
    private readonly int _fullScale;
    private readonly Dictionary<int, (bool Value, int Owner)> _bits = [];
    private readonly Dictionary<int, (short Value, int Owner)> _registers = [];
    private ModbusIoMap _map = ModbusIoMap.Empty;

    /// <param name="memory">Controller memory.</param>
    /// <param name="manual">Manually set inputs; a Modbus write does not change them.</param>
    /// <param name="fullScale">Register value for the end of the analog range (see <see cref="ModbusServerOptions.AnalogFullScale"/>).</param>
    public ModbusInputs(PlcMemory memory, VirtualInputs manual, int fullScale)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(manual);
        _memory = memory;
        _manual = manual;
        _fullScale = fullScale;
    }

    /// <summary>Number of digital inputs available as coils.</summary>
    public int BitCount => _memory.GetCapacity(OperandType.I);

    /// <summary>Register map of the current project.</summary>
    public ModbusIoMap Map
    {
        get
        {
            lock (_memory.SyncRoot)
            {
                return _map;
            }
        }
    }

    /// <summary>Sets the register map and writes the input image to memory (also after it is cleared on a project change).</summary>
    public void SetMap(ModbusIoMap map)
    {
        ArgumentNullException.ThrowIfNull(map);
        lock (_memory.SyncRoot)
        {
            _map = map;
            Reapply();
        }
    }

    /// <summary>Writes the state of the I input with the given number.</summary>
    /// <param name="index">Coil number = input number, 0..<see cref="BitCount"/>-1.</param>
    /// <param name="value">Sensor state.</param>
    /// <param name="owner">Identifier of the connection that owns the write.</param>
    public void SetBit(int index, bool value, int owner)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, BitCount);
        lock (_memory.SyncRoot)
        {
            _bits[index] = (value, owner);
            WriteBit(index, value);
        }
    }

    /// <summary>Writes the value of the analog input with the given register number.</summary>
    /// <param name="index">Holding register number, 0..<see cref="RegisterCount"/>-1.</param>
    /// <param name="value">Value in the Modbus scale.</param>
    /// <param name="owner">Identifier of the connection that owns the write.</param>
    public void SetRegister(int index, short value, int owner)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, RegisterCount);
        lock (_memory.SyncRoot)
        {
            _registers[index] = (value, owner);
            WriteRegister(index, value);
        }
    }

    /// <summary>State of the I input as seen by the program.</summary>
    public bool ReadBit(int index)
    {
        lock (_memory.SyncRoot)
        {
            return _memory.GetBit(new OperandAddress(OperandType.I, index));
        }
    }

    /// <summary>Analog input value in the Modbus scale; a register without an I/O point returns the last write or 0.</summary>
    public short ReadRegister(int index)
    {
        lock (_memory.SyncRoot)
        {
            if (index < _map.Inputs.Count)
            {
                var register = _map.Inputs[index];
                return register.FromOperand(_memory.GetNumber(register.Address), _fullScale);
            }

            return _registers.TryGetValue(index, out var entry) ? entry.Value : (short)0;
        }
    }

    /// <summary>Ends input control by the given connection: its inputs drop to 0.</summary>
    /// <returns>Number of released inputs.</returns>
    public int Release(int owner)
    {
        lock (_memory.SyncRoot)
        {
            var bits = _bits.Where(e => e.Value.Owner == owner).Select(e => e.Key).ToArray();
            foreach (var index in bits)
            {
                _bits.Remove(index);
                WriteBit(index, false);
            }

            var registers = _registers.Where(e => e.Value.Owner == owner).Select(e => e.Key).ToArray();
            foreach (var index in registers)
            {
                _registers.Remove(index);

                // [ALGORITHM AND MATH]
                // Operand zero, not Modbus scale zero: a 4–20 mA input without current has a value below 4 mA.
                if (index < _map.Inputs.Count)
                {
                    WriteOperand(_map.Inputs[index].Address, 0);
                }
            }

            return bits.Length + registers.Length;
        }
    }

    /// <summary>Writes the input image to memory; call after memory is cleared (RESET).</summary>
    public void Reapply()
    {
        lock (_memory.SyncRoot)
        {
            foreach (var (index, entry) in _bits)
            {
                WriteBit(index, entry.Value);
            }

            foreach (var (index, entry) in _registers)
            {
                WriteRegister(index, entry.Value);
            }
        }
    }

    public void Execute(PlcMemory memory, ScanContext context) => Reapply();

    private void WriteBit(int index, bool value)
    {
        var address = new OperandAddress(OperandType.I, index);
        if (!_manual.IsHeld(address))
        {
            _memory.SetBit(address, value);
        }
    }

    private void WriteRegister(int index, short value)
    {
        if (index < _map.Inputs.Count)
        {
            var register = _map.Inputs[index];
            WriteOperand(register.Address, register.ToOperand(value, _fullScale));
        }
    }

    // [INTENT AND RATIONALE]
    // A write reaches memory immediately, also in STOP. A manually set input is skipped so that its value
    // does not flicker between the client write and the next scan.
    private void WriteOperand(OperandAddress address, long value)
    {
        if (_memory.Contains(address) && !_manual.IsHeld(address))
        {
            _memory.SetNumber(address, value);
        }
    }
}
