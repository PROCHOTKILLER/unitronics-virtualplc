using System.Buffers.Binary;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Project;
using static VisionSimulator.Tests.LadderTestKit;

namespace VisionSimulator.Tests;

/// <summary>Builder of the MODBUS "Read/Write Mix" block with its request list, as VisiLogic stores them.</summary>
internal static class ModbusMixTestKit
{
    public const int SerialMix = 160118;
    public const int IpMix = 160318;

    /// <summary>One request of the list.</summary>
    /// <param name="Master">First operand of the master.</param>
    /// <param name="Slave">First operand of the slave.</param>
    /// <param name="Length">Number of bits, or number of bytes of registers.</param>
    public readonly record struct Request(ElementOperand Master, ElementOperand Slave, int Length);

    /// <summary>Memory operand with the type code of VisiLogic, which the request list repeats.</summary>
    public static ElementOperand Coded(OperandType type, int index) => Mem(type, index) with
    {
        TypeCode = type switch
        {
            OperandType.MB => 1,
            OperandType.MI => 3,
            OperandType.ML => 5,
            OperandType.I => 9,
            OperandType.O => 10,
            OperandType.DW => 16,
            OperandType.MF => 7,
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
        },
    };

    /// <summary>Block with the results in MI 0, DW 0 and DW 1.</summary>
    public static LadderElement MixBlock(int id, int opcode, int slaveId, Request[] reads, Request[] writes)
    {
        Request[] requests = [.. reads, .. writes];
        return WithParams(
            id,
            opcode,
            RequestList(reads.Length, requests),
            [
                Const(slaveId),
                Mem(OperandType.MI, 0),
                Mem(OperandType.DW, 0),
                Mem(OperandType.DW, 1),
                .. requests.SelectMany(request => new[] { request.Master, request.Slave }),
            ]);
    }

    private static byte[] RequestList(int reads, Request[] requests)
    {
        var data = new byte[6 + (8 * requests.Length)];
        data[0] = 0x64;
        data[2] = (byte)reads;
        data[3] = (byte)(requests.Length - reads);
        for (var i = 0; i < requests.Length; i++)
        {
            var record = data.AsSpan(6 + (8 * i), 8);
            record[0] = (byte)requests[i].Master.TypeCode;
            record[1] = (byte)requests[i].Slave.TypeCode;
            BinaryPrimitives.WriteUInt16LittleEndian(record[2..], (ushort)requests[i].Master.Address);
            BinaryPrimitives.WriteUInt16LittleEndian(record[4..], (ushort)requests[i].Slave.Address);
            BinaryPrimitives.WriteUInt16LittleEndian(record[6..], (ushort)requests[i].Length);
        }

        return data;
    }
}
