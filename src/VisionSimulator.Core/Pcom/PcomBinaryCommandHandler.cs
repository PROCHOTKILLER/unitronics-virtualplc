using System.Buffers.Binary;
using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Pcom;

/// <summary>
/// Executes PCOM Binary commands on the simulator memory: 77 (read operands of several types), 4 (read Data Tables) and
/// 68 (write Data Tables).
/// </summary>
/// <remarks>
/// [WARNINGS AND CONSEQUENCES]
/// The protocol description does not define the answer to a wrong request or to a write. The simulator answers with command
/// 0xFF without details to a request it cannot execute, and with an empty details section to a write.
/// </remarks>
internal sealed class PcomBinaryCommandHandler(PlcMemory memory)
{
    public const byte ReadOperandsCommand = 77;
    public const byte ReadTablesCommand = 4;
    public const byte WriteTablesCommand = 68;

    /// <summary>Length of the table parameters; the written cells follow them.</summary>
    public const int TableParametersLength = 32;

    /// <summary>Added to the operand type when only the first address of adjacent operands is given.</summary>
    public const byte VectorFlag = 0x80;

    private const int BlockHeaderLength = 4;
    private const int AddressLength = 2;
    private const int BlockCountOffset = 4;

    private static readonly Dictionary<int, (OperandType Type, int Bits, Func<PlcMemory, int, uint> Read)> Operands = new()
    {
        [1] = Bit(OperandType.MB),
        [2] = Bit(OperandType.SB),
        [3] = Number(OperandType.MI, 16),
        [4] = Number(OperandType.SI, 16),
        [5] = Number(OperandType.ML, 32),
        [6] = Number(OperandType.SL, 32),
        [7] = (OperandType.MF, 32, static (source, index) =>
            PcomValue.SwapWords(PcomValue.ReadRaw(source, new OperandAddress(OperandType.MF, index)))),
        [9] = Bit(OperandType.I),
        [10] = Bit(OperandType.O),
        [11] = (OperandType.T, 1, static (source, index) => source.GetTimer(index).Output ? 1u : 0u),
        [12] = (OperandType.C, 1, static (source, index) => source.GetCounter(index).Output ? 1u : 0u),
        [16] = Number(OperandType.DW, 32),
        [17] = Number(OperandType.SDW, 32),
        [18] = (OperandType.C, 16, static (source, index) => unchecked((uint)source.GetCounter(index).Current)),
        [19] = (OperandType.C, 16, static (source, index) => unchecked((uint)source.GetCounter(index).Preset)),
        [20] = (OperandType.T, 32, static (source, index) => unchecked((uint)source.GetTimer(index).Current)),
        [21] = (OperandType.T, 32, static (source, index) => unchecked((uint)source.GetTimer(index).Preset)),
    };

    private readonly PlcMemory _memory = memory ?? throw new ArgumentNullException(nameof(memory));

    /// <summary>Processes one request and returns the response message.</summary>
    /// <exception cref="InvalidDataException">The bytes are not a PCOM Binary message, so there is nothing to answer.</exception>
    public byte[] Handle(ReadOnlySpan<byte> message)
    {
        if (!PcomBinaryCodec.IsMessage(message))
        {
            throw new InvalidDataException(CoreText.Pcom_BinaryInvalid);
        }

        var details = PcomBinaryCodec.IsIntact(message) ? Execute(message) : null;
        return details is null ? PcomBinaryCodec.BuildError(message) : PcomBinaryCodec.BuildResponse(message, details);
    }

    /// <summary>Details of the response, or null when the request cannot be executed.</summary>
    private byte[]? Execute(ReadOnlySpan<byte> message)
    {
        var parameters = PcomBinaryCodec.Parameters(message);
        var details = PcomBinaryCodec.Details(message);
        return PcomBinaryCodec.Command(message) switch
        {
            ReadOperandsCommand => ReadOperands(ReadUInt16(parameters, BlockCountOffset), details),
            ReadTablesCommand => TransferCells(parameters, details, write: false),
            WriteTablesCommand => TransferCells(parameters, details, write: true),
            _ => null,
        };
    }

    // [ALGORITHM AND MATH]
    // A block is: operand count (16 bits), operand type, 0xFF and the addresses (16 bits each); a vector block has only the
    // first address. The response holds the values alone, in the order of the request. Bits of adjacent blocks are packed
    // together from the least significant one and padded to a 16-bit word.
    private byte[]? ReadOperands(int blockCount, ReadOnlySpan<byte> details)
    {
        if (blockCount == 0)
        {
            return null;
        }

        var response = new ValueList();
        var position = 0;
        lock (_memory.SyncRoot)
        {
            for (var block = 0; block < blockCount; block++)
            {
                if (details.Length - position < BlockHeaderLength)
                {
                    return null;
                }

                int count = ReadUInt16(details, position);
                int type = details[position + 2];
                position += BlockHeaderLength;
                var isVector = (type & VectorFlag) != 0;
                var addressCount = isVector ? 1 : count;
                if (count == 0
                    || !Operands.TryGetValue(type & ~VectorFlag, out var operand)
                    || details.Length - position < addressCount * AddressLength)
                {
                    return null;
                }

                var capacity = _memory.GetCapacity(operand.Type);
                for (var i = 0; i < count; i++)
                {
                    var index = isVector
                        ? ReadUInt16(details, position) + i
                        : ReadUInt16(details, position + (i * AddressLength));
                    if (index >= capacity)
                    {
                        return null;
                    }

                    response.Add(operand.Read(_memory, index), operand.Bits);
                    if (response.Length > PcomBinaryCodec.MaxDetailsLength)
                    {
                        return null;
                    }
                }

                position += addressCount * AddressLength;
            }
        }

        return position == details.Length ? response.ToArray() : null;
    }

    // [ALGORITHM AND MATH]
    // The address space of the Data Tables has all tables one after another, row by row, without the "Part of Project"
    // columns. A request takes the same part of several rows: bytes per row, number of rows and the full row length.
    // [ERROR HANDLING AND EDGE CASES]
    // The numbers come from the network, so the range is computed as 64-bit numbers and checked before the first write.
    private byte[]? TransferCells(ReadOnlySpan<byte> parameters, ReadOnlySpan<byte> details, bool write)
    {
        if (details.Length < TableParametersLength)
        {
            return null;
        }

        long start = BinaryPrimitives.ReadUInt32LittleEndian(parameters);
        int bytesPerRow = ReadUInt16(details, 0);
        int rows = ReadUInt16(details, 2);
        long rowLength = BinaryPrimitives.ReadUInt32LittleEndian(details[4..]);
        var length = (long)bytesPerRow * rows;
        if (length == 0
            || length > PcomBinaryCodec.MaxDetailsLength
            || (rows > 1 && rowLength < bytesPerRow)
            || details.Length != TableParametersLength + (write ? length : 0))
        {
            return null;
        }

        var response = write ? [] : new byte[length];
        lock (_memory.SyncRoot)
        {
            var cells = _memory.DataTables.Cells;
            if (start + ((rows - 1) * rowLength) + bytesPerRow > cells.Length)
            {
                return null;
            }

            for (var row = 0; row < rows; row++)
            {
                var part = cells.Slice((int)(start + (row * rowLength)), bytesPerRow);
                if (write)
                {
                    details.Slice(TableParametersLength + (row * bytesPerRow), bytesPerRow).CopyTo(part);
                }
                else
                {
                    part.CopyTo(response.AsSpan(row * bytesPerRow));
                }
            }
        }

        return response;
    }

    private static (OperandType Type, int Bits, Func<PlcMemory, int, uint> Read) Bit(OperandType type) =>
        (type, 1, (source, index) => source.GetBit(new OperandAddress(type, index)) ? 1u : 0u);

    private static (OperandType Type, int Bits, Func<PlcMemory, int, uint> Read) Number(OperandType type, int bits) =>
        (type, bits, (source, index) => PcomValue.ReadRaw(source, new OperandAddress(type, index)));

    private static ushort ReadUInt16(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(bytes[offset..]);

    /// <summary>Response values: packed bits and little-endian numbers, aligned to 16-bit words.</summary>
    private sealed class ValueList
    {
        private const int WordBits = 16;
        private const int ByteBits = 8;

        private readonly List<byte> _bytes = [];
        private int _bitInWord;

        public int Length => _bytes.Count;

        public void Add(uint value, int bits)
        {
            if (bits == 1)
            {
                AddBit(value != 0);
                return;
            }

            _bitInWord = 0;
            for (var shift = 0; shift < bits; shift += ByteBits)
            {
                _bytes.Add(unchecked((byte)(value >> shift)));
            }
        }

        public byte[] ToArray() => [.. _bytes];

        private void AddBit(bool value)
        {
            if (_bitInWord == 0)
            {
                _bytes.Add(0);
                _bytes.Add(0);
            }

            if (value)
            {
                _bytes[^(2 - (_bitInWord / ByteBits))] |= (byte)(1 << (_bitInWord % ByteBits));
            }

            _bitInWord = (_bitInWord + 1) % WordBits;
        }
    }
}
