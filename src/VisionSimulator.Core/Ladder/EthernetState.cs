using VisionSimulator.Core.Memory;
using VisionSimulator.Core.Modbus;

namespace VisionSimulator.Core.Ladder;

/// <summary>Ethernet card and sockets of the controller, shown to the program in system operands.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// No socket is opened here. The addresses in the project are never used: a client socket is connected when the program has
/// executed TCP Connect, the socket belongs to a MODBUS Configuration, and the simulator has slaves in
/// <see cref="ProgramModbusOptions.Slaves"/>. A listening MODBUS socket is connected while a master is connected to
/// <see cref="ProgramModbusServer"/>.
/// The V700 has 8 sockets and shows their state only through the Read Socket Status block; the other controllers have
/// 4 sockets, shown in SB, SI and SDW.
/// [WARNINGS AND CONSEQUENCES]
/// Used only on the scan thread, under <see cref="PlcMemory.SyncRoot"/>.
/// </remarks>
internal sealed class EthernetState
{
    private const string SeparateStatusModel = "V700";
    private const int SeparateStatusSockets = 8;
    private const int StandardSockets = 4;

    private const int CardExistsBit = 141;
    private const int CardInitializedBit = 142;
    private const int SocketInitializedBits = 143;
    private const int SocketConnectedBits = 147;
    private const int LinkBit = 151;
    private const int FastLinkBit = 153;
    private const int UnicastBit = 159;
    private const int ConnectionClosedBits = 163;
    private const int ProtocolRegisters = 141;
    private const int StatusRegisters = 145;
    private const int SentCounters = 14;
    private const int ReceivedCounters = 18;
    private const int SlaveReceiveCounter = 37;
    private const int ErrorCounter = 39;

    private const int CardErrorShift = 24;
    private const int ConnectErrorShift = 8;

    private readonly Socket[] _sockets;
    private readonly bool _hasSocketOperands;
    private readonly ModbusSlaveLink? _slaves;
    private readonly ModbusProgramBus? _masters;
    private readonly Dictionary<ModbusInstance, Socket> _modbusSockets = [];

    private bool _cardChecked;
    private bool _cardInitialized;
    private uint _errors;

    public EthernetState(string? controllerModel = null, ModbusSlaveLink? slaves = null, ModbusProgramBus? masters = null)
    {
        _hasSocketOperands = PlcMemoryLayout.ForController(controllerModel)?.Model != SeparateStatusModel;
        _slaves = slaves;
        _masters = masters;
        _sockets = new Socket[_hasSocketOperands ? StandardSockets : SeparateStatusSockets];
        InitializeSockets();
    }

    public bool HasSocket(long socket) => socket >= 0 && socket < _sockets.Length;

    /// <summary>State before the program starts: no card, no sockets.</summary>
    public void Reset(PlcMemory memory)
    {
        _cardChecked = false;
        _cardInitialized = false;
        _errors = 0;
        _modbusSockets.Clear();
        InitializeSockets();
        Publish(memory);
        SetBit(memory, UnicastBit, true);
    }

    /// <summary>Shows the changes made outside the program, that is masters that connect or disconnect.</summary>
    public void Refresh(PlcMemory memory)
    {
        if (_cardChecked)
        {
            Publish(memory);
        }
    }

    /// <summary>Card Init; the result is false when the controller rejects the addresses.</summary>
    // [INTENT AND RATIONALE]
    // The operating system initializes all sockets together with the card, from the saved parameters, so a Socket Init
    // executed before Card Init stays valid.
    public bool InitializeCard(PlcMemory memory, bool validAddresses)
    {
        _cardChecked = true;
        _cardInitialized = validAddresses;
        foreach (var socket in _sockets)
        {
            socket.IsConnectRequested = false;
            socket.IsClosed = false;
        }

        if (!validAddresses)
        {
            CountError(CardErrorShift);
        }

        Publish(memory);
        return validAddresses;
    }

    public void InitializeSocket(PlcMemory memory, int index, EthernetProtocol protocol, bool isServer)
    {
        var socket = _sockets[index];
        socket.Protocol = protocol;
        socket.IsServer = isServer || protocol == EthernetProtocol.Http;
        socket.IsConnectRequested = false;
        socket.IsClosed = false;
        Publish(memory);
    }

    /// <summary>TCP Connect; the result is false when the controller rejects the address.</summary>
    public bool Connect(PlcMemory memory, int index, bool validAddress)
    {
        if (!validAddress)
        {
            CountError(ConnectErrorShift);
            Publish(memory);
            return false;
        }

        if (_cardInitialized)
        {
            var socket = _sockets[index];
            socket.IsServer = false;
            socket.IsConnectRequested = true;
            socket.IsClosed = false;
            if (!IsConnected(socket))
            {
                _slaves?.ReportNotConnected(index);
            }
        }

        Publish(memory);
        return true;
    }

    public void Close(PlcMemory memory, int index)
    {
        var socket = _sockets[index];
        socket.IsConnectRequested = false;
        socket.IsClosed = _cardInitialized;
        Publish(memory);
    }

    /// <summary>Whether TCP Connect can be used on the socket.</summary>
    public bool IsTcp(int index) => _sockets[index].Protocol is EthernetProtocol.Tcp or EthernetProtocol.TcpRaw;

    /// <summary>Gives a socket to a MODBUS IP Configuration; a number outside the controller is ignored.</summary>
    public void AssignModbus(PlcMemory memory, ModbusInstance instance, long index)
    {
        _modbusSockets.Remove(instance);
        if (HasSocket(index))
        {
            _modbusSockets.Add(instance, _sockets[index]);
        }

        Refresh(memory);
    }

    /// <summary>Counts the transmissions of a MODBUS Configuration; without a socket (serial blocks) nothing happens.</summary>
    public void CountTraffic(PlcMemory memory, ModbusInstance instance, int sent, int received, bool isSlave = false)
    {
        if (_modbusSockets.TryGetValue(instance, out var socket))
        {
            socket.Sent += (uint)sent;
            socket.Received += (uint)received;
            if (isSlave)
            {
                socket.SlaveReceived += (uint)received;
            }

            Refresh(memory);
        }
    }

    /// <summary>Value given by the Read Socket Status block, or null for an unknown parameter number.</summary>
    public long? Query(int index, long parameter)
    {
        var socket = _sockets[index];
        return parameter switch
        {
            21 => 0,
            22 => _cardInitialized ? DetailedStatus(socket) : 0,
            38 => ProtocolType(socket),
            41 => socket.Sent,
            42 => socket.Received,
            _ => null,
        };
    }

    // [ALGORITHM AND MATH]
    // Default sockets after Card Init, from the descriptions of the system operands: 0 is UDP, the others listen on TCP.
    // On the V700 all sockets listen on TCP.
    private void InitializeSockets()
    {
        for (var i = 0; i < _sockets.Length; i++)
        {
            _sockets[i] = new Socket
            {
                Protocol = i == 0 && _hasSocketOperands ? EthernetProtocol.Udp : EthernetProtocol.Tcp,
                IsServer = true,
            };
        }
    }

    private bool IsModbus(Socket socket) =>
        socket.Protocol is EthernetProtocol.Tcp or EthernetProtocol.Udp && _modbusSockets.ContainsValue(socket);

    private bool IsConnected(Socket socket)
    {
        if (!_cardInitialized || socket.Protocol != EthernetProtocol.Tcp || !IsModbus(socket))
        {
            return false;
        }

        return socket.IsServer
            ? _masters is { ConnectedMasters: > 0 }
            : socket.IsConnectRequested && _slaves is { HasSlaves: true };
    }

    private int ProtocolType(Socket socket) => socket.Protocol switch
    {
        EthernetProtocol.UdpRaw => 4,
        EthernetProtocol.Http => 5,
        EthernetProtocol.TcpRaw => 7,
        EthernetProtocol.Icmp => 8,
        _ => IsModbus(socket) ? 1 : 0,
    };

    /// <summary>State in the SI of the socket.</summary>
    private int Status(Socket socket) => socket.Protocol switch
    {
        EthernetProtocol.Udp or EthernetProtocol.UdpRaw or EthernetProtocol.Icmp => 14,
        _ when IsConnected(socket) => 6,
        _ => socket.IsServer ? 2 : 0,
    };

    /// <summary>State given by the Read Socket Status block (parameter 22).</summary>
    private int DetailedStatus(Socket socket) => socket.Protocol switch
    {
        EthernetProtocol.Udp or EthernetProtocol.UdpRaw => 34,
        EthernetProtocol.Icmp => 50,
        _ when IsConnected(socket) => 23,
        _ => socket.IsServer ? 20 : 19,
    };

    private void CountError(int shift)
    {
        var count = ((_errors >> shift) + 1) & byte.MaxValue;
        _errors = (_errors & ~((uint)byte.MaxValue << shift)) | (count << shift);
    }

    private void Publish(PlcMemory memory)
    {
        SetBit(memory, CardExistsBit, _cardChecked);
        SetBit(memory, CardInitializedBit, _cardInitialized);
        SetBit(memory, LinkBit, _cardInitialized);
        SetBit(memory, FastLinkBit, _cardInitialized);
        SetNumber(memory, OperandType.SDW, ErrorCounter, _errors);

        // [ALGORITHM AND MATH]
        // SDW 37 has a 4-bit counter for every port; the Ethernet sockets 0..3 take the bits from 16 up.
        long received = 0;
        for (var i = 0; i < StandardSockets; i++)
        {
            received |= (long)(_sockets[i].SlaveReceived & 0xF) << (16 + (4 * i));
        }

        SetNumber(memory, OperandType.SDW, SlaveReceiveCounter, received);
        if (!_hasSocketOperands)
        {
            return;
        }

        for (var i = 0; i < _sockets.Length; i++)
        {
            var socket = _sockets[i];
            SetBit(memory, SocketInitializedBits + i, _cardInitialized);
            SetBit(memory, SocketConnectedBits + i, IsConnected(socket));
            SetBit(memory, ConnectionClosedBits + i, socket.IsClosed);
            SetNumber(memory, OperandType.SI, ProtocolRegisters + i, _cardInitialized ? ProtocolType(socket) : 0);
            SetNumber(memory, OperandType.SI, StatusRegisters + i, _cardInitialized ? Status(socket) : 0);
            SetNumber(memory, OperandType.SDW, SentCounters + i, socket.Sent);
            SetNumber(memory, OperandType.SDW, ReceivedCounters + i, socket.Received);
        }
    }

    private static void SetBit(PlcMemory memory, int index, bool value) =>
        memory.SetBit(new OperandAddress(OperandType.SB, index), value);

    private static void SetNumber(PlcMemory memory, OperandType type, int index, long value) =>
        memory.SetNumber(new OperandAddress(type, index), value);

    private sealed class Socket
    {
        public EthernetProtocol Protocol { get; set; }

        public bool IsServer { get; set; }

        /// <summary>TCP Connect was executed and TCP Close was not.</summary>
        public bool IsConnectRequested { get; set; }

        /// <summary>TCP Close was executed.</summary>
        public bool IsClosed { get; set; }

        public uint Sent { get; set; }

        public uint Received { get; set; }

        /// <summary>Requests received by the MODBUS slave of the program.</summary>
        public uint SlaveReceived { get; set; }
    }
}
