using VisionSimulator.Core.Memory;
using static VisionSimulator.Core.Ladder.VectorInstructions;

namespace VisionSimulator.Core.Ladder;

/// <summary>
/// Bloki na zakresach operandów: FILL, MIN/MAX, FIND, COPY, porównanie wektorów, warianty z offsetem,
/// operacje bajtowe i negacja bitu z offsetem.
/// </summary>
/// <remarks>
/// [ARCHITEKTURA I ADR]
/// Każdy blok sprawdza cały zakres przed pierwszym zapisem. Długość niedodatnia oznacza brak działania.
/// </remarks>
internal static class BlockInstructions
{
    public static IEnumerable<InstructionDefinition> Definitions()
    {
        yield return Block(1205, "FILL", InstructionRegistry.NarrowBlockWidth, 3, Fill);
        yield return Block(1210, "MIN", InstructionRegistry.ValueBlockWidth, 3, static (e, x) => Extreme(e, x, maximum: false));
        yield return Block(1211, "MAX", InstructionRegistry.ValueBlockWidth, 3, static (e, x) => Extreme(e, x, maximum: true));
        yield return Block(1212, "FIND", InstructionRegistry.ValueBlockWidth, 4, Find);
        yield return Block(1213, "COPY", InstructionRegistry.NarrowBlockWidth, 3, Copy);
        yield return Block(1219, "CMP-VEC", InstructionRegistry.ValueBlockWidth, 5, CompareVectors);
        yield return Block(1220, "FILL-OFS", InstructionRegistry.NarrowBlockWidth, 4, FillWithOffset);
        yield return Block(1221, "COPY-OFS", InstructionRegistry.NarrowBlockWidth, 5, CopyWithOffset);
        yield return Block(1226, "COPY-MEM", InstructionRegistry.NarrowBlockWidth, 5, CopyMemory);
        yield return Block(1233, "SHIFT-BYTE", InstructionRegistry.NarrowBlockWidth, 2, ShiftBytes);
        yield return Block(1247, "SWAP", InstructionRegistry.NarrowBlockWidth, 3, Swap);
        yield return Block(1255, "TOG-OFS", InstructionRegistry.NarrowBlockWidth, 2, ToggleWithOffset);
    }

    private static InstructionDefinition Block(
        int opcode,
        string name,
        int width,
        int operandCount,
        Action<CompiledElement, LadderExecution> body) =>
        new(opcode, name, InstructionRole.Action, width, Action: (element, execution, power) =>
        {
            if (power && HasOperands(element, execution, operandCount))
            {
                body(element, execution);
            }
        });

    private static void Fill(CompiledElement element, LadderExecution execution)
    {
        var operands = element.Operands;
        FillRange(element, execution, operands[0], operands[1], 0, execution.ReadLong(operands[2]));
    }

    private static void FillWithOffset(CompiledElement element, LadderExecution execution)
    {
        var operands = element.Operands;
        var offset = execution.ReadLong(operands[2]);
        FillRange(element, execution, operands[0], operands[1], offset, execution.ReadLong(operands[3]));
    }

    private static void FillRange(
        CompiledElement element,
        LadderExecution execution,
        CompiledOperand value,
        CompiledOperand start,
        long offset,
        long count)
    {
        if (count <= 0 || !TryRange(element, execution, start, offset, count, out var first))
        {
            return;
        }

        // Wartość czytana raz, przed zapisami: może sama leżeć w wypełnianym zakresie.
        if (value.IsReal || first.Type == OperandType.MF)
        {
            var real = execution.ReadDouble(value);
            for (var i = 0; i < count; i++)
            {
                WriteReal(execution.Memory, At(first, i), real);
            }
        }
        else
        {
            var integer = execution.ReadLong(value);
            for (var i = 0; i < count; i++)
            {
                WriteInteger(execution.Memory, At(first, i), integer);
            }
        }
    }

    private static void Extreme(CompiledElement element, LadderExecution execution, bool maximum)
    {
        var operands = element.Operands;
        var count = execution.ReadLong(operands[1]);
        if (count <= 0 || !TryRange(element, execution, operands[0], 0, count, out var first))
        {
            return;
        }

        var result = ReadReal(execution.Memory, first);
        for (var i = 1; i < count; i++)
        {
            var value = ReadReal(execution.Memory, At(first, i));
            result = maximum ? Math.Max(result, value) : Math.Min(result, value);
        }

        // [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
        // double przechowuje dokładnie każdą liczbę 32-bitową, więc jedna ścieżka obsługuje rejestry i MF.
        execution.WriteDouble(element, operands[2], result);
    }

    private static void Find(CompiledElement element, LadderExecution execution)
    {
        var operands = element.Operands;
        var count = execution.ReadLong(operands[2]);
        if (count <= 0 || !TryRange(element, execution, operands[1], 0, count, out var first))
        {
            return;
        }

        var real = operands[0].IsReal || first.Type == OperandType.MF;
        var wantedReal = real ? execution.ReadDouble(operands[0]) : 0;
        var wantedInteger = real ? 0 : execution.ReadLong(operands[0]);
        var found = -1;
        for (var i = 0; i < count && found < 0; i++)
        {
            var matches = real
                ? ReadReal(execution.Memory, At(first, i)) == wantedReal
                : ReadInteger(execution.Memory, At(first, i)) == wantedInteger;
            if (matches)
            {
                found = i;
            }
        }

        execution.WriteLong(element, operands[3], found);
    }

    private static void Copy(CompiledElement element, LadderExecution execution)
    {
        var operands = element.Operands;
        var count = execution.ReadLong(operands[2]);
        if (count > 0
            && TryRange(element, execution, operands[0], 0, count, out var source)
            && TryRange(element, execution, operands[1], 0, count, out var destination))
        {
            CopyRange(execution.Memory, source, destination, (int)count);
        }
    }

    private static void CopyWithOffset(CompiledElement element, LadderExecution execution)
    {
        var operands = element.Operands;
        var count = execution.ReadLong(operands[4]);
        if (count > 0
            && TryRange(element, execution, operands[0], execution.ReadLong(operands[1]), count, out var source)
            && TryRange(element, execution, operands[2], execution.ReadLong(operands[3]), count, out var destination))
        {
            CopyRange(execution.Memory, source, destination, (int)count);
        }
    }

    private static void CompareVectors(CompiledElement element, LadderExecution execution)
    {
        var operands = element.Operands;
        var count = execution.ReadLong(operands[2]);
        if (count <= 0
            || !TryRange(element, execution, operands[0], 0, count, out var left)
            || !TryRange(element, execution, operands[1], 0, count, out var right))
        {
            return;
        }

        var difference = -1;
        for (var i = 0; i < count && difference < 0; i++)
        {
            if (ReadReal(execution.Memory, At(left, i)) != ReadReal(execution.Memory, At(right, i)))
            {
                difference = i;
            }
        }

        execution.WriteBit(element, operands[3], difference < 0);
        execution.WriteLong(element, operands[4], difference);
    }

    // [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
    // Offsety liczone są w rejestrach danego typu, a długość w bajtach. Kierunek kopiowania jak w CopyRange.
    private static void CopyMemory(CompiledElement element, LadderExecution execution)
    {
        var operands = element.Operands;
        var count = execution.ReadLong(operands[4]);
        if (count <= 0
            || !RegisterBytes.TryByteRange(element, execution, operands[0], execution.ReadLong(operands[1]), count, out var source)
            || !RegisterBytes.TryByteRange(element, execution, operands[2], execution.ReadLong(operands[3]), count, out var destination))
        {
            return;
        }

        var sourceType = operands[0].Address.Type;
        var destinationType = operands[2].Address.Type;
        var backwards = sourceType == destinationType && destination > source;
        for (long step = 0; step < count; step++)
        {
            var i = backwards ? count - 1 - step : step;
            var value = RegisterBytes.ReadByte(execution.Memory, sourceType, source + i);
            RegisterBytes.WriteByte(execution.Memory, destinationType, destination + i, value);
        }
    }

    // [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
    // Każdy bajt zakresu przechodzi o jeden adres bajtowy w dół (pierwszy trafia do poprzedniego rejestru),
    // a ostatni bajt zakresu jest zerowany. Bajt, który wypadałby przed początek pamięci, jest pomijany.
    private static void ShiftBytes(CompiledElement element, LadderExecution execution)
    {
        var start = element.Operands[0];
        if (!start.IsMemory || RegisterBytes.Size(start.Address.Type) != 2)
        {
            execution.ReportAnomaly(element, "przesunięcie bajtów wymaga rejestru 16-bitowego");
            return;
        }

        var count = execution.ReadLong(element.Operands[1]);
        if (count <= 0 || !RegisterBytes.TryByteRange(element, execution, start, 0, count, out var first))
        {
            return;
        }

        var type = start.Address.Type;
        for (long i = 0; i < count; i++)
        {
            var target = first + i - 1;
            if (target >= 0)
            {
                RegisterBytes.WriteByte(execution.Memory, type, target, RegisterBytes.ReadByte(execution.Memory, type, first + i));
            }
        }

        RegisterBytes.WriteByte(execution.Memory, type, first + count - 1, 0);
    }

    // [WYJAŚNIENIE ALGORYTMU I ZAAWANSOWANEJ MATEMATYKI]
    // Grupa 2 bajtów: zamiana bajtów 0 i 1. Grupa 4 bajtów: zamiana słów, czyli bajtów 0 z 2 oraz 1 z 3.
    // Niepełna grupa na końcu zakresu zostaje bez zmian.
    private static void Swap(CompiledElement element, LadderExecution execution)
    {
        var operands = element.Operands;
        var group = execution.ReadLong(operands[1]);
        if (group is not (2 or 4))
        {
            execution.ReportAnomaly(element, "zamiana bajtów obsługuje grupy 2 lub 4 bajtów");
            return;
        }

        var count = execution.ReadLong(operands[2]);
        if (count <= 0)
        {
            return;
        }

        var start = operands[0];
        var size = start.IsMemory ? RegisterBytes.Size(start.Address.Type) : 0;
        var bytes = Math.Min(count, int.MaxValue) * size;
        if (!RegisterBytes.TryByteRange(element, execution, start, 0, bytes, out var first))
        {
            return;
        }

        var half = (int)group / 2;
        for (var offset = 0L; offset + group <= bytes; offset += group)
        {
            for (var i = 0; i < half; i++)
            {
                var low = first + offset + i;
                var high = low + half;
                var lowValue = RegisterBytes.ReadByte(execution.Memory, start.Address.Type, low);
                var highValue = RegisterBytes.ReadByte(execution.Memory, start.Address.Type, high);
                RegisterBytes.WriteByte(execution.Memory, start.Address.Type, low, highValue);
                RegisterBytes.WriteByte(execution.Memory, start.Address.Type, high, lowValue);
            }
        }
    }

    private static void ToggleWithOffset(CompiledElement element, LadderExecution execution)
    {
        var operands = element.Operands;
        if (!TryRange(element, execution, operands[0], execution.ReadLong(operands[1]), 1, out var address))
        {
            return;
        }

        if (!address.Type.IsBit())
        {
            execution.ReportAnomaly(element, "negacja z offsetem wymaga operandu bitowego");
            return;
        }

        execution.Memory.SetBit(address, !execution.Memory.GetBit(address));
    }
}
