using System.Buffers.Binary;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Modbus;
using VisionSimulator.Core.Project;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Ladder;

/// <summary>
/// MODBUS function blocks of the master side in the serial (1601xx) and IP (1603xx) families: reading and writing the
/// coils, registers, floating-point registers and Data Tables of a slave, the mix of reads and writes, and the loopback
/// test.
/// </summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// A block only prepares and starts a request; the answer, the time-out and the retries are handled by
/// <see cref="ModbusMasterSession"/> when the program scans the Configuration block of the same number. While a request
/// is in progress, the other blocks of this configuration are ignored.
/// </remarks>
internal static class ModbusMasterInstructions
{
    private const int SerialMixOpcode = 160118;
    private const int IpMixOpcode = 160318;

    private const int MaxBits = 1900;
    private const int MaxReadRegisters = 124;
    private const int AddressCount = 65536;

    // The last three operands of every block: status message, sessions, acknowledgements.
    private const int ResultOperands = 3;

    private const byte IpUnit = 255;

    /// <summary>Request PDU with the way to store the answer, or the reason why the request cannot be sent.</summary>
    private readonly record struct Preparation(
        ModbusMasterStatus Status,
        byte[]? Pdu = null,
        Action<PlcMemory, byte[]>? Store = null);

    public static IEnumerable<InstructionDefinition> Definitions()
    {
        foreach (var (family, prefix) in new[] { (ModbusInstructions.SerialFamily, "MB"), (ModbusInstructions.IpFamily, "MBIP") })
        {
            yield return Block(family, 3, $"{prefix}-READ-COILS", 7, static (e, x) => ReadBits(1, e, x));
            yield return Block(family, 14, $"{prefix}-READ-INPUTS", 7, static (e, x) => ReadBits(2, e, x));
            yield return Block(family, 6, $"{prefix}-READ-HOLDING", 7, static (e, x) => ReadRegisters(3, e, x));
            yield return Block(family, 12, $"{prefix}-READ-INPUT-REGS", 7, static (e, x) => ReadRegisters(4, e, x));
            yield return Block(family, 4, $"{prefix}-FORCE-COIL", 6, WriteBit);
            yield return Block(family, 7, $"{prefix}-PRESET", 6, WriteRegister);
            yield return Block(family, 11, $"{prefix}-LOOPBACK", 4, Loopback);
            yield return Block(family, 5, $"{prefix}-FORCE-COILS", 7, WriteBits);
            yield return Block(family, 8, $"{prefix}-PRESET-REGS", 7, WriteRegisters);
            yield return Block(family, 9, $"{prefix}-READ-FLOATS", 7, static (e, x) => ReadFloats(3, e, x));
            yield return Block(family, 13, $"{prefix}-READ-INPUT-FLOATS", 7, static (e, x) => ReadFloats(4, e, x));
            yield return Block(family, 10, $"{prefix}-PRESET-FLOATS", 7, WriteFloats);
            yield return Block(family, 16, $"{prefix}-READ-DT", 9, ReadDataTable);
            yield return Block(family, 17, $"{prefix}-WRITE-DT", 9, WriteDataTable);
            yield return Block(family, 18, $"{prefix}-MIX", 4, ReadWriteMix);
        }
    }

    /// <summary>Request list of "Read/Write Mix"; null for other elements and for a list that could not be read.</summary>
    public static ModbusMixParameters? ParseMix(LadderElement element) =>
        element.Type is SerialMixOpcode or IpMixOpcode ? ModbusMixParameterReader.Read(element) : null;

    private static InstructionDefinition Block(
        int family,
        int number,
        string name,
        int operandCount,
        Func<CompiledElement, LadderExecution, Preparation> prepare) =>
        ModbusInstructions.Block(
            family,
            number,
            name,
            ModbusInstructions.WithPower((element, execution) => Run(element, execution, operandCount, prepare)));

    private static void Run(
        CompiledElement element,
        LadderExecution execution,
        int operandCount,
        Func<CompiledElement, LadderExecution, Preparation> prepare)
    {
        if (!VectorInstructions.HasOperands(element, execution, operandCount))
        {
            return;
        }

        var instance = ModbusInstructions.InstanceOf(element);
        var session = execution.ModbusMasters[instance];
        if (!session.IsActive)
        {
            execution.ReportAnomaly(element, CoreText.Ladder_ModbusNotActivated);
            return;
        }

        if (session.IsBusy)
        {
            return;
        }

        var results = element.Operands.AsSpan(operandCount - ResultOperands, ResultOperands);
        var isIp = instance.Family == ModbusInstructions.IpFamily;
        var slaveId = execution.ReadLong(element.Operands[0]);
        var status = CheckSlaveId(slaveId, isIp);
        var preparation = status == ModbusMasterStatus.Success ? prepare(element, execution) : new Preparation(status);
        execution.WriteLong(element, results[0], (long)preparation.Status);
        if (preparation.Pdu is not { } pdu)
        {
            return;
        }

        session.Start(
            new ModbusMasterRequest(
                element,
                (int)slaveId,
                isIp ? IpUnit : (byte)slaveId,
                pdu,
                preparation.Store,
                results[0],
                results[1],
                results[2]),
            execution);
    }

    // [INTENT AND RATIONALE]
    // In the serial family the ID 0 is a broadcast, which the simulator does not send; the controller has a separate
    // status message for it. In the IP family the ID is the position in the slave list, so 0 is the first slave.
    private static ModbusMasterStatus CheckSlaveId(long slaveId, bool isIp) => slaveId switch
    {
        0 when !isIp => ModbusMasterStatus.SlaveIdZero,
        < byte.MinValue or > byte.MaxValue => ModbusMasterStatus.IllegalAddress,
        _ => ModbusMasterStatus.Success,
    };

    private static ModbusMasterStatus CheckRange(long start, long count, int maxCount)
    {
        if (count < 1 || count > maxCount)
        {
            return ModbusMasterStatus.IllegalMasterQuantity;
        }

        return start < 0 || start > AddressCount - count ? ModbusMasterStatus.IllegalAddress : ModbusMasterStatus.Success;
    }

    private static Preparation ReadBits(byte function, CompiledElement element, LadderExecution execution)
    {
        var start = execution.ReadLong(element.Operands[1]);
        var count = execution.ReadLong(element.Operands[2]);
        var status = CheckRange(start, count, MaxBits);
        if (status != ModbusMasterStatus.Success)
        {
            return new Preparation(status);
        }

        var target = element.Operands[3];
        if (!VectorInstructions.TryRange(element, execution, target, 0, count, out var first))
        {
            return new Preparation(ModbusMasterStatus.IllegalAddress);
        }

        if (!first.Type.IsBit())
        {
            return InvalidOperand(element, execution);
        }

        return new Preparation(
            ModbusMasterStatus.Success,
            ModbusMasterPdu.Create(function, (int)start, (int)count),
            (memory, answer) =>
            {
                for (var i = 0; i < count; i++)
                {
                    memory.SetBit(VectorInstructions.At(first, i), ModbusPdu.GetBit(answer.AsSpan(2), i));
                }
            });
    }

    // [INTENT AND RATIONALE]
    // The target is a vector of MI: every register goes to one MI, also when the slave has 32-bit operands there.
    private static Preparation ReadRegisters(byte function, CompiledElement element, LadderExecution execution)
    {
        var start = execution.ReadLong(element.Operands[1]);
        var count = execution.ReadLong(element.Operands[2]);
        var status = CheckRange(start, count, MaxReadRegisters);
        if (status != ModbusMasterStatus.Success)
        {
            return new Preparation(status);
        }

        var target = element.Operands[3];
        if (!VectorInstructions.TryRange(element, execution, target, 0, count, out var first))
        {
            return new Preparation(ModbusMasterStatus.IllegalAddress);
        }

        if (RegisterBytes.Size(first.Type) != sizeof(ushort))
        {
            return InvalidOperand(element, execution);
        }

        return new Preparation(
            ModbusMasterStatus.Success,
            ModbusMasterPdu.Create(function, (int)start, (int)count),
            (memory, answer) =>
            {
                for (var i = 0; i < count; i++)
                {
                    var value = BinaryPrimitives.ReadUInt16BigEndian(answer.AsSpan(2 + (i * 2)));
                    RegisterBytes.WriteRaw(memory, VectorInstructions.At(first, i), value);
                }
            });
    }

    private static Preparation WriteBit(CompiledElement element, LadderExecution execution) =>
        WriteSingle(5, element, execution, execution.ReadBit(element.Operands[2]) ? ModbusPdu.CoilOn : 0);

    // [INTENT AND RATIONALE]
    // The request has room for 16 bits; the vendor help excludes long and float values here.
    private static Preparation WriteRegister(CompiledElement element, LadderExecution execution) =>
        WriteSingle(6, element, execution, unchecked((ushort)execution.ReadLong(element.Operands[2])));

    private static Preparation WriteSingle(byte function, CompiledElement element, LadderExecution execution, int value)
    {
        var address = execution.ReadLong(element.Operands[1]);
        var status = CheckRange(address, 1, 1);
        return status == ModbusMasterStatus.Success
            ? new Preparation(status, ModbusMasterPdu.Create(function, (int)address, value))
            : new Preparation(status);
    }

    private static Preparation Loopback(CompiledElement element, LadderExecution execution) =>
        new(ModbusMasterStatus.Success, ModbusMasterPdu.CreateLoopback());

    private static Preparation WriteBits(CompiledElement element, LadderExecution execution)
    {
        var start = execution.ReadLong(element.Operands[1]);
        var count = execution.ReadLong(element.Operands[3]);
        var status = CheckRange(start, count, MaxBits);
        if (status != ModbusMasterStatus.Success)
        {
            return new Preparation(status);
        }

        var source = element.Operands[2];
        if (!VectorInstructions.TryRange(element, execution, source, 0, count, out var first))
        {
            return new Preparation(ModbusMasterStatus.IllegalAddress);
        }

        if (!first.Type.IsBit() && !first.Type.IsTimerOrCounter())
        {
            return InvalidOperand(element, execution);
        }

        var pdu = ModbusMasterPdu.CreateWriteMany(15, (int)start, (int)count, ((int)count + 7) / 8);
        for (var i = 0; i < count; i++)
        {
            if (execution.Memory.GetBit(VectorInstructions.At(first, i)))
            {
                pdu[ModbusMasterPdu.WriteDataOffset + (i / 8)] |= (byte)(1 << (i % 8));
            }
        }

        return new Preparation(status, pdu);
    }

    private static Preparation WriteRegisters(CompiledElement element, LadderExecution execution)
    {
        var start = execution.ReadLong(element.Operands[1]);
        var count = execution.ReadLong(element.Operands[3]);
        var status = CheckRange(start, count, ModbusPdu.MaxWriteRegisters);
        if (status != ModbusMasterStatus.Success)
        {
            return new Preparation(status);
        }

        var source = element.Operands[2];
        var isConstant = source.Kind == ElementOperandKind.Constant;
        var words = isConstant ? 1 : source.IsMemory ? ModbusRegisters.WordsPerItem(source.Address.Type) : 0;
        if (words == 0)
        {
            return InvalidOperand(element, execution);
        }

        // [ERROR HANDLING AND EDGE CASES]
        // The length counts 16-bit registers, so half of a 32-bit operand would be left over. A constant is one register.
        if (count % words != 0 || (isConstant && count != 1))
        {
            return new Preparation(ModbusMasterStatus.IllegalMasterQuantity);
        }

        var pdu = ModbusMasterPdu.CreateWriteMany(16, (int)start, (int)count, (int)count * 2);
        var data = pdu.AsSpan(ModbusMasterPdu.WriteDataOffset);
        if (isConstant)
        {
            BinaryPrimitives.WriteUInt16BigEndian(data, unchecked((ushort)execution.ReadLong(source)));
            return new Preparation(status, pdu);
        }

        if (!VectorInstructions.TryRange(element, execution, source, 0, count / words, out var first))
        {
            return new Preparation(ModbusMasterStatus.IllegalAddress);
        }

        var transposed = ModbusRegisters.IsTransposed(execution.Memory);
        for (var i = 0; i < count / words; i++)
        {
            var raw = RegisterBytes.ReadRaw(execution.Memory, VectorInstructions.At(first, i));
            if (words == 1)
            {
                BinaryPrimitives.WriteUInt16BigEndian(data[(i * 2)..], unchecked((ushort)raw));
            }
            else
            {
                ModbusRegisters.WriteLong(data[(i * 4)..], raw, transposed);
            }
        }

        return new Preparation(status, pdu);
    }

    // [INTENT AND RATIONALE]
    // The slave keeps floats, and the master integers: the vendor help rounds the values "to the nearest whole value".
    // The length counts 16-bit registers, two for every float. An MF as the target is not in the help; it keeps the
    // fraction.
    private static Preparation ReadFloats(byte function, CompiledElement element, LadderExecution execution)
    {
        var start = execution.ReadLong(element.Operands[1]);
        var count = execution.ReadLong(element.Operands[2]);
        var status = CheckFloatRange(start, count, MaxReadRegisters);
        if (status != ModbusMasterStatus.Success)
        {
            return new Preparation(status);
        }

        var items = (int)count / 2;
        if (!VectorInstructions.TryRange(element, execution, element.Operands[3], 0, items, out var first))
        {
            return new Preparation(ModbusMasterStatus.IllegalAddress);
        }

        if (RegisterBytes.Size(first.Type) == 0)
        {
            return InvalidOperand(element, execution);
        }

        return new Preparation(
            ModbusMasterStatus.Success,
            ModbusMasterPdu.Create(function, (int)start, (int)count),
            (memory, answer) =>
            {
                var transposed = ModbusRegisters.IsTransposed(memory);
                for (var i = 0; i < items; i++)
                {
                    double value = BitConverter.UInt32BitsToSingle(ModbusRegisters.ReadLong(answer.AsSpan(2 + (i * 4)), transposed));
                    VectorInstructions.WriteReal(
                        memory,
                        VectorInstructions.At(first, i),
                        first.Type == OperandType.MF ? value : Math.Round(value, MidpointRounding.AwayFromZero));
                }
            });
    }

    private static Preparation WriteFloats(CompiledElement element, LadderExecution execution)
    {
        var start = execution.ReadLong(element.Operands[1]);
        var count = execution.ReadLong(element.Operands[3]);
        var status = CheckFloatRange(start, count, ModbusPdu.MaxWriteRegisters);
        if (status != ModbusMasterStatus.Success)
        {
            return new Preparation(status);
        }

        var items = (int)count / 2;
        if (!VectorInstructions.TryRange(element, execution, element.Operands[2], 0, items, out var first))
        {
            return new Preparation(ModbusMasterStatus.IllegalAddress);
        }

        if (first.Type.IsBit())
        {
            return InvalidOperand(element, execution);
        }

        var pdu = ModbusMasterPdu.CreateWriteMany(16, (int)start, (int)count, (int)count * 2);
        var data = pdu.AsSpan(ModbusMasterPdu.WriteDataOffset);
        var transposed = ModbusRegisters.IsTransposed(execution.Memory);
        for (var i = 0; i < items; i++)
        {
            var value = (float)VectorInstructions.ReadReal(execution.Memory, VectorInstructions.At(first, i));
            ModbusRegisters.WriteLong(data[(i * 4)..], BitConverter.SingleToUInt32Bits(value), transposed);
        }

        return new Preparation(status, pdu);
    }

    private static ModbusMasterStatus CheckFloatRange(long start, long count, int maxCount) =>
        count % 2 == 0 ? CheckRange(start, count, maxCount) : ModbusMasterStatus.IllegalMasterQuantity;

    private static Preparation ReadDataTable(CompiledElement element, LadderExecution execution)
    {
        var status = ReadDataTableRange(element, execution, out var slaveStart, out var masterStart, out var count);
        return status == ModbusMasterStatus.Success
            ? new Preparation(
                status,
                ModbusDataTablePdu.CreateRead(slaveStart, count),
                (memory, answer) => ModbusDataTablePdu.DataOf(answer).CopyTo(memory.DataTables.Cells[masterStart..]))
            : new Preparation(status);
    }

    private static Preparation WriteDataTable(CompiledElement element, LadderExecution execution)
    {
        var status = ReadDataTableRange(element, execution, out var slaveStart, out var masterStart, out var count);
        return status == ModbusMasterStatus.Success
            ? new Preparation(
                status,
                ModbusDataTablePdu.CreateWrite(slaveStart, execution.Memory.DataTables.Cells.Slice(masterStart, count)))
            : new Preparation(status);
    }

    // [ALGORITHM AND MATH]
    // Operands: slave start, slave offset, master start, master offset, length. All of them count bytes of the whole
    // Data Table area, without reference to the structure of the tables.
    private static ModbusMasterStatus ReadDataTableRange(
        CompiledElement element,
        LadderExecution execution,
        out int slaveStart,
        out int masterStart,
        out int count)
    {
        slaveStart = 0;
        masterStart = 0;
        count = 0;
        var length = execution.ReadLong(element.Operands[5]);
        if (length is < 1 or > ModbusDataTablePdu.MaxBytes)
        {
            return ModbusMasterStatus.IllegalMasterQuantity;
        }

        var slave = execution.ReadLong(element.Operands[1]) + execution.ReadLong(element.Operands[2]);
        var master = execution.ReadLong(element.Operands[3]) + execution.ReadLong(element.Operands[4]);
        if (slave is < 0 or > int.MaxValue || !ModbusDataTablePdu.Contains(execution.Memory.DataTables, master, (int)length))
        {
            return ModbusMasterStatus.IllegalAddress;
        }

        slaveStart = (int)slave;
        masterStart = (int)master;
        count = (int)length;
        return ModbusMasterStatus.Success;
    }

    private static Preparation ReadWriteMix(CompiledElement element, LadderExecution execution)
    {
        if (element.ModbusMix is not { } mix)
        {
            execution.ReportAnomaly(element, CoreText.Ladder_ModbusMixParameters);
            return new Preparation(ModbusMasterStatus.IllegalAddress);
        }

        if (!mix.Master.FitsBuffers)
        {
            return new Preparation(ModbusMasterStatus.IllegalMasterQuantity);
        }

        var memory = execution.Memory;
        if (!mix.Master.Reads.Concat(mix.Master.Writes).All(range => ModbusMixPdu.Contains(memory, range)))
        {
            return InvalidOperand(element, execution);
        }

        return new Preparation(
            ModbusMasterStatus.Success,
            ModbusMixPdu.Create(mix.Slave, mix.Master, memory),
            (target, answer) => ModbusMixPdu.Store(target, mix.Master, answer));
    }

    private static Preparation InvalidOperand(CompiledElement element, LadderExecution execution)
    {
        execution.ReportAnomaly(element, CoreText.Ladder_OperandInvalid);
        return new Preparation(ModbusMasterStatus.IllegalAddress);
    }
}
