using VisionSimulator.Core.Memory;

namespace VisionSimulator.Core.Ladder;

/// <summary>Surowe bity i bajty rejestrów: 2 bajty dla MI/SI/XI, 4 dla rejestrów 32-bitowych i MF, kolejność little-endian.</summary>
internal static class RegisterBytes
{
    private const int BitsPerByte = 8;

    /// <summary>Liczba bajtów rejestru danego typu; 0, gdy typ nie jest rejestrem.</summary>
    public static int Size(OperandType type) => type switch
    {
        OperandType.MI or OperandType.SI or OperandType.XI => 2,
        OperandType.ML or OperandType.SL or OperandType.XL or OperandType.DW or OperandType.SDW or OperandType.XDW
            or OperandType.MF => 4,
        _ => 0,
    };

    /// <summary>Bity rejestru bez interpretacji znaku; dla MF zapis IEEE-754.</summary>
    public static uint ReadRaw(PlcMemory memory, OperandAddress address)
    {
        if (address.Type == OperandType.MF)
        {
            return BitConverter.SingleToUInt32Bits(memory.GetFloat(address.Index));
        }

        var raw = unchecked((uint)memory.GetNumber(address));
        return Size(address.Type) == 2 ? raw & 0xFFFF : raw;
    }

    /// <summary>Zapisuje bity rejestru; szerokość i znak egzekwuje pamięć.</summary>
    public static void WriteRaw(PlcMemory memory, OperandAddress address, uint raw)
    {
        if (address.Type == OperandType.MF)
        {
            memory.SetFloat(address.Index, BitConverter.UInt32BitsToSingle(raw));
        }
        else
        {
            memory.SetNumber(address, raw);
        }
    }

    /// <summary>
    /// Sprawdza cały zakres bajtów zaczynający się w rejestrze „<paramref name="start"/> + <paramref name="offset"/>”
    /// i zwraca adres bajtowy (liczony od początku obszaru typu) jego pierwszego bajtu.
    /// </summary>
    public static bool TryByteRange(
        CompiledElement element,
        LadderExecution execution,
        CompiledOperand start,
        long offset,
        long count,
        out long first)
    {
        first = 0;
        var size = start.IsMemory ? Size(start.Address.Type) : 0;
        if (size == 0)
        {
            execution.ReportAnomaly(element, "operacja bajtowa wymaga rejestru");
            return false;
        }

        var total = (long)execution.Memory.GetCapacity(start.Address.Type) * size;
        if (offset is >= int.MinValue and <= int.MaxValue && count >= 0 && count <= total)
        {
            first = (start.Address.Index + offset) * size;
            if (first >= 0 && first <= total - count)
            {
                return true;
            }
        }

        execution.ReportAnomaly(element, "offset wektora poza zakresem pamięci");
        return false;
    }

    public static byte ReadByte(PlcMemory memory, OperandType type, long byteAddress)
    {
        var size = Size(type);
        var raw = ReadRaw(memory, new OperandAddress(type, (int)(byteAddress / size)));
        return unchecked((byte)(raw >> ((int)(byteAddress % size) * BitsPerByte)));
    }

    public static void WriteByte(PlcMemory memory, OperandType type, long byteAddress, byte value)
    {
        var size = Size(type);
        var address = new OperandAddress(type, (int)(byteAddress / size));
        var shift = (int)(byteAddress % size) * BitsPerByte;
        var raw = (ReadRaw(memory, address) & ~(0xFFu << shift)) | ((uint)value << shift);
        WriteRaw(memory, address, raw);
    }
}
