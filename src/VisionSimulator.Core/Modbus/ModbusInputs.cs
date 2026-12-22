using VisionSimulator.Core.Engine;
using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Modbus;

/// <summary>Obraz wejść sterownika zapisanych przez klientów Modbus, nakładany na pamięć w każdym skanie.</summary>
/// <remarks>
/// [ARCHITEKTURA I ADR]
/// Etap skanu po symulacji obiektu, a przed <see cref="VirtualInputs"/>: czujnik z zewnętrznej symulacji ma
/// pierwszeństwo przed profilem, a wejście ustawione ręcznie i wymuszenie przed nim. Obraz jest trzymany według numerów
/// Modbus, więc przeżywa RESET i zmianę projektu — klient, który wysyła tylko zmiany, nie powtórzy stanu czujników.
/// [OSTRZEŻENIA I KONSEKWENCJE]
/// Stan chroni wyłącznie <see cref="PlcMemory.SyncRoot"/>. Po rozłączeniu klienta zapisane przez niego wejścia
/// spadają do 0 (przerwany przewód), a sterowanie nimi wraca do profilu i panelu.
/// </remarks>
public sealed class ModbusInputs : IScanStep
{
    /// <summary>Liczba dostępnych rejestrów; rejestry bez punktu I/O są zapamiętywane, ale nie trafiają do sterownika.</summary>
    public const int RegisterCount = 64;

    private readonly PlcMemory _memory;
    private readonly VirtualInputs _manual;
    private readonly int _fullScale;
    private readonly Dictionary<int, (bool Value, int Owner)> _bits = [];
    private readonly Dictionary<int, (short Value, int Owner)> _registers = [];
    private ModbusIoMap _map = ModbusIoMap.Empty;

    /// <param name="memory">Pamięć sterownika.</param>
    /// <param name="manual">Wejścia ustawione ręcznie — zapis z Modbus ich nie zmienia.</param>
    /// <param name="fullScale">Wartość rejestru dla końca zakresu analogowego (zob. <see cref="ModbusServerOptions.AnalogFullScale"/>).</param>
    public ModbusInputs(PlcMemory memory, VirtualInputs manual, int fullScale)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(manual);
        _memory = memory;
        _manual = manual;
        _fullScale = fullScale;
    }

    /// <summary>Liczba wejść cyfrowych dostępnych jako cewki.</summary>
    public int BitCount => _memory.GetCapacity(OperandType.I);

    /// <summary>Mapa rejestrów bieżącego projektu.</summary>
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

    /// <summary>Ustawia mapę rejestrów i zapisuje obraz wejść do pamięci (także po jej wyczyszczeniu przy zmianie projektu).</summary>
    public void SetMap(ModbusIoMap map)
    {
        ArgumentNullException.ThrowIfNull(map);
        lock (_memory.SyncRoot)
        {
            _map = map;
            Reapply();
        }
    }

    /// <summary>Zapisuje stan wejścia I o podanym numerze.</summary>
    /// <param name="index">Numer cewki = numer wejścia, 0..<see cref="BitCount"/>-1.</param>
    /// <param name="value">Stan czujnika.</param>
    /// <param name="owner">Identyfikator połączenia, do którego należy zapis.</param>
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

    /// <summary>Zapisuje wartość wejścia analogowego o podanym numerze rejestru.</summary>
    /// <param name="index">Numer rejestru holding, 0..<see cref="RegisterCount"/>-1.</param>
    /// <param name="value">Wartość w skali Modbus.</param>
    /// <param name="owner">Identyfikator połączenia, do którego należy zapis.</param>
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

    /// <summary>Stan wejścia I widziany przez program.</summary>
    public bool ReadBit(int index)
    {
        lock (_memory.SyncRoot)
        {
            return _memory.GetBit(new OperandAddress(OperandType.I, index));
        }
    }

    /// <summary>Wartość wejścia analogowego w skali Modbus; rejestr bez punktu I/O zwraca ostatni zapis lub 0.</summary>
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

    /// <summary>Kończy sterowanie wejściami przez dane połączenie: jego wejścia spadają do 0.</summary>
    /// <returns>Liczba zwolnionych wejść.</returns>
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

                // [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
                // Zero operandu, a nie zero skali Modbus: wejście 4–20 mA bez prądu ma wartość poniżej 4 mA.
                if (index < _map.Inputs.Count)
                {
                    WriteOperand(_map.Inputs[index].Address, 0);
                }
            }

            return bits.Length + registers.Length;
        }
    }

    /// <summary>Zapisuje obraz wejść do pamięci; wołać po jej wyczyszczeniu (RESET).</summary>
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

    // [INTENCJA I POWÓD DZIAŁANIA]
    // Zapis trafia do pamięci od razu, także w STOP. Wejście ustawione ręcznie jest pomijane, aby jego wartość
    // nie migotała między zapisem klienta a najbliższym skanem.
    private void WriteOperand(OperandAddress address, long value)
    {
        if (_memory.Contains(address) && !_manual.IsHeld(address))
        {
            _memory.SetNumber(address, value);
        }
    }
}
