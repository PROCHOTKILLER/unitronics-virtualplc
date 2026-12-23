using VisionSimulator.Core.Ladder;
using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Modbus;

/// <summary>What an address area gives for a timer or a counter; other operands always give their value.</summary>
internal enum ModbusAreaContent
{
    Value,
    Preset,
}

/// <summary>Part of the slave address map with operands of one type.</summary>
/// <param name="Start">Slave address of the first operand.</param>
/// <param name="Type">Operand type.</param>
/// <param name="FirstIndex">Number of the operand at <paramref name="Start"/>.</param>
/// <param name="Writable">Whether a master can write the operands.</param>
/// <param name="Content">Value or preset.</param>
internal sealed record ModbusArea(
    int Start,
    OperandType Type,
    int FirstIndex = 0,
    bool Writable = true,
    ModbusAreaContent Content = ModbusAreaContent.Value)
{
    /// <summary>Number of 16-bit registers of one operand.</summary>
    public int WordsPerItem => Type switch
    {
        OperandType.T => 2,
        OperandType.C => 1,
        _ => RegisterBytes.Size(Type) / 2,
    };
}

/// <summary>Slave address map of the MODBUS function blocks: which operand a master reads or writes under an address.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// The controllers have two maps: the Enhanced one (color Vision, addresses given in hexadecimal) and the Standard one
/// (older monochrome Vision, decimal addresses). It is a different map than the one of the I/O terminals in
/// <see cref="ModbusRequestHandler"/>, which exists only in the simulator.
/// [ALGORITHM AND MATH]
/// An address in a 32-bit area selects an operand (area start + operand number), and the length counts 16-bit
/// registers. The vendor examples address ML 101 as 5201 (Standard) and as 28773 = 7000h + 101 (Enhanced).
/// </remarks>
internal sealed class ModbusProgramMap
{
    private readonly ModbusArea[] _coils;
    private readonly ModbusArea[] _registers;

    private ModbusProgramMap(ModbusArea[] coils, ModbusArea[] registers)
    {
        _coils = coils;
        _registers = registers;
    }

    public static ModbusProgramMap Enhanced { get; } = new(
        coils:
        [
            new(0x0000, OperandType.MB),
            new(0x3000, OperandType.XB),
            new(0x4000, OperandType.O),
            new(0x5000, OperandType.SB),
            new(0x6000, OperandType.I, Writable: false),
            new(0x7000, OperandType.T, Writable: false),
            new(0x8000, OperandType.C, Writable: false),
        ],
        registers:
        [
            new(0x0000, OperandType.MI),
            new(0x3000, OperandType.XI),
            new(0x4000, OperandType.MF),
            new(0x5000, OperandType.XL),
            new(0x6000, OperandType.XDW),
            new(0x7000, OperandType.ML),
            new(0x8000, OperandType.DW),
            new(0x9000, OperandType.SI),
            new(0xA000, OperandType.SL),
            new(0xB000, OperandType.SDW),
            new(0xC000, OperandType.T, Content: ModbusAreaContent.Preset),
            new(0xD000, OperandType.T),
            new(0xE000, OperandType.C, Content: ModbusAreaContent.Preset),
            new(0xF000, OperandType.C),
        ]);

    public static ModbusProgramMap Standard { get; } = new(
        coils:
        [
            new(0, OperandType.MB),
            new(3000, OperandType.SB),
            new(4000, OperandType.I, Writable: false),
            new(5000, OperandType.O),
            new(6000, OperandType.T, Writable: false),
            new(7000, OperandType.C, Writable: false),
            new(8000, OperandType.MB, FirstIndex: 3000),
        ],
        registers:
        [
            new(0, OperandType.MI),
            new(4000, OperandType.SI),
            new(5100, OperandType.ML),
            new(6100, OperandType.SL),
            new(6300, OperandType.DW),
            new(6700, OperandType.SDW),
            new(6900, OperandType.T, Content: ModbusAreaContent.Preset),
            new(7300, OperandType.T),
            new(7700, OperandType.MF),
            new(7800, OperandType.C, Content: ModbusAreaContent.Preset),
            new(7900, OperandType.C),
        ]);

    /// <summary>Map of the given controller model; an unknown model gets the Enhanced map.</summary>
    // [INTENT AND RATIONALE]
    // The controllers without the X operands are the Standard group. The V130 and the Samba have them, so they use the
    // Enhanced map, which is the only one with addresses for XB, XI, XL and XDW.
    public static ModbusProgramMap ForController(string? controllerModel) =>
        PlcMemoryLayout.ForController(controllerModel) is { FastBits: 0 } ? Standard : Enhanced;

    /// <summary>
    /// Area with the coil at <paramref name="address"/>; <paramref name="available"/> is the number of coils from there
    /// to the end of the area (zero or less when the operand does not exist in the controller).
    /// </summary>
    public ModbusArea FindCoils(PlcMemory memory, int address, out int available) => Find(_coils, memory, address, out available);

    /// <summary>
    /// Area with the register at <paramref name="address"/>; <paramref name="available"/> is the number of operands from
    /// there to the end of the area (zero or less when the operand does not exist in the controller).
    /// </summary>
    public ModbusArea FindRegisters(PlcMemory memory, int address, out int available) =>
        Find(_registers, memory, address, out available);

    private static ModbusArea Find(ModbusArea[] areas, PlcMemory memory, int address, out int available)
    {
        var index = areas.Length - 1;
        while (index > 0 && areas[index].Start > address)
        {
            index--;
        }

        var area = areas[index];
        var length = memory.GetCapacity(area.Type) - area.FirstIndex;
        if (index + 1 < areas.Length)
        {
            length = Math.Min(length, areas[index + 1].Start - area.Start);
        }

        available = length - (address - area.Start);
        return area;
    }
}
