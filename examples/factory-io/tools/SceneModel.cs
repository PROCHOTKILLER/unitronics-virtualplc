// [INTENT AND RATIONALE] Base of the simplified scene models: a Modbus TCP client that behaves like the Factory I/O driver,
// conveyors with items, and a PCOM client that reads the controller.
// [WARNINGS AND CONSEQUENCES] Compiled by Add-Type in Windows PowerShell 5.1, so C# 5 only.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

public sealed class PcomClient : IDisposable
{
    private readonly TcpClient _tcp;
    private readonly NetworkStream _stream;

    public PcomClient(int port)
    {
        _tcp = new TcpClient();
        _tcp.NoDelay = true;
        _tcp.ReceiveTimeout = 3000;
        _tcp.Connect("127.0.0.1", port);
        _stream = _tcp.GetStream();
    }

    private string Send(string command, string data)
    {
        string body = "00" + command + data;
        int sum = 0;
        foreach (char c in body) { sum += c; }
        byte[] frame = Encoding.ASCII.GetBytes("/" + body + (sum & 0xFF).ToString("X2") + "\r");
        _stream.Write(frame, 0, frame.Length);
        var answer = new StringBuilder();
        while (true)
        {
            int value = _stream.ReadByte();
            if (value < 0) { throw new IOException("PCOM: connection closed"); }
            if (value == '\r') { break; }
            answer.Append((char)value);
        }
        string text = answer.ToString();
        if (!text.StartsWith("/A00" + command, StringComparison.Ordinal)) { throw new IOException("PCOM: " + command + data + " -> " + text); }
        return text.Substring(4 + command.Length, text.Length - 6 - command.Length);
    }

    private static string Range(int address, int count) { return address.ToString("X4") + count.ToString("X2"); }

    public int Read(string operand)
    {
        string[] parts = operand.Split(' ');
        int address = int.Parse(parts[1]);
        switch (parts[0])
        {
            case "MB": return int.Parse(Send("RB", Range(address, 1)));
            case "I": return int.Parse(Send("RE", Range(address, 1)));
            case "O": return int.Parse(Send("RA", Range(address, 1)));
            case "MI": return short.Parse(Send("RW", Range(address, 1)), NumberStyles.HexNumber);
            default: throw new ArgumentException("Operand not supported: " + operand);
        }
    }

    public void Write(string operand, int value)
    {
        string[] parts = operand.Split(' ');
        int address = int.Parse(parts[1]);
        switch (parts[0])
        {
            case "MB": Send("SB", Range(address, 1) + (value != 0 ? "1" : "0")); break;
            case "MI": Send("SW", Range(address, 1) + ((ushort)(short)value).ToString("X4")); break;
            default: throw new ArgumentException("Operand not supported: " + operand);
        }
    }

    public void Dispose() { _tcp.Close(); }
}

/// <summary>An item on a conveyor; Front is the leading edge in metres from the start of the track.</summary>
public sealed class Item
{
    public double Front, Length;
    public int Kind;
    public Item(double front, double length, int kind) { Front = front; Length = length; Kind = kind; }
    public double Center { get { return Front - Length / 2; } }
}

/// <summary>A line of conveyors. Every section has its own speed; items do not overtake or overlap each other.</summary>
public sealed class Track
{
    private readonly double[] _ends;
    public readonly double[] Speed;
    public readonly List<Item> Items = new List<Item>();
    /// <summary>Position of a lowered barrier; items whose front has not passed it are held. Negative = no barrier.</summary>
    public double Barrier = -1;
    /// <summary>In the last step a moving item was held back by the item in front of it.</summary>
    public bool Pushed;

    public Track(params double[] sectionEnds) { _ends = sectionEnds; Speed = new double[sectionEnds.Length]; }
    public double End { get { return _ends[_ends.Length - 1]; } }

    public void Move(double dt)
    {
        Items.Sort(delegate(Item a, Item b) { return b.Front.CompareTo(a.Front); });
        double limit = double.MaxValue;
        Pushed = false;
        foreach (Item item in Items)
        {
            int section = 0;
            while (section < _ends.Length - 1 && item.Center > _ends[section]) { section++; }
            double next = item.Front + Speed[section] * dt;
            if (Barrier >= 0 && item.Front <= Barrier + 1e-6) { next = Math.Min(next, Barrier); }
            if (next > item.Front) { Pushed |= next > limit; next =Math.Max(item.Front, Math.Min(next, limit)); }
            item.Front = next;
            limit = item.Front - item.Length;
        }
    }

    public Item At(double position) { return Items.Find(delegate(Item i) { return i.Front >= position && i.Front - i.Length <= position; }); }
    public bool Covers(double position) { return At(position) != null; }
    public bool Free(double from, double to) { return !Items.Exists(delegate(Item i) { return i.Front > from && i.Front - i.Length < to; }); }

    /// <summary>Puts an item at the start when there is room for it.</summary>
    public bool Emit(double length, int kind, double gap)
    {
        if (!Free(-10, length + gap)) { return false; }
        Items.Add(new Item(length, length, kind));
        return true;
    }

    /// <summary>Removes and returns the item that has passed the given position completely, or null.</summary>
    public Item TakePast(double position)
    {
        Item item = Items.Find(delegate(Item i) { return i.Front - i.Length >= position; });
        if (item != null) { Items.Remove(item); }
        return item;
    }
}

public abstract class SceneModel
{
    private readonly object _sync = new object();
    private readonly int _inputs, _outputs, _analogInputs, _analogOutputs;
    private readonly List<string> _events = new List<string>();
    private readonly List<string> _violations = new List<string>();
    private readonly DateTime _start = DateTime.Now;
    private Thread _thread;
    private volatile bool _stop;

    /// <summary>Controller inputs, controller outputs, Holding Registers (to the controller) and Input Registers (from it).</summary>
    public readonly bool[] I, O;
    public readonly int[] ToController, FromController;
    /// <summary>Panel: a button is pressed, the E-STOP is pressed, the selector is in AUTO, the scene is in Run mode.</summary>
    public volatile bool Start, Reset, Stop, Estop, Auto = true, Running = true;
    public double TimeScale = 1;
    public string Error;
    public int Cycles;
    /// <summary>Longest time between two exchanges and the number of those over 100 ms. Large values mean that the computer is overloaded and the test result is not reliable.</summary>
    public int LongestGap, SlowExchanges;
    protected int StartInput = -1, ResetInput = -1, StopInput = -1, EstopInput = -1, AutoInput = -1;

    protected SceneModel(int inputs, int outputs, int analogInputs, int analogOutputs)
    {
        _inputs = inputs; _outputs = outputs; _analogInputs = analogInputs; _analogOutputs = analogOutputs;
        I = new bool[inputs]; O = new bool[outputs]; ToController = new int[analogInputs]; FromController = new int[analogOutputs];
    }

    protected abstract void Move(double dt);
    protected abstract void Sense();

    public string[] Events { get { lock (_sync) { return _events.ToArray(); } } }
    public string[] Violations { get { lock (_sync) { return _violations.ToArray(); } } }
    public object Sync { get { return _sync; } }

    protected double Volts(int analogOutput) { return FromController[analogOutput] / 100.0; }
    protected void SetVolts(int analogInput, double volts) { ToController[analogInput] = (int)Math.Round(Math.Max(0, Math.Min(10, volts)) * 100); }
    protected static double Approach(double value, double goal, double delta) { return Math.Abs(goal - value) <= delta ? goal : value + Math.Sign(goal - value) * delta; }

    protected void Log(string text) { _events.Add((DateTime.Now - _start).TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "s " + text); }
    protected void Violate(string text)
    {
        if (_violations.Count < 10 && (_violations.Count == 0 || !_violations[_violations.Count - 1].EndsWith(text, StringComparison.Ordinal)))
        {
            _violations.Add((DateTime.Now - _start).TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "s " + text);
        }
    }

    public void Connect(int port) { _stop = false; Error = null; _thread = new Thread(delegate() { Run(port); }); _thread.IsBackground = true; _thread.Start(); }
    public void Disconnect() { _stop = true; if (_thread != null) { _thread.Join(3000); } }

    private void Run(int port)
    {
        try
        {
            using (var tcp = new TcpClient())
            {
                tcp.NoDelay = true;
                tcp.ReceiveTimeout = 3000;
                tcp.Connect("127.0.0.1", port);
                var stream = tcp.GetStream();
                var last = DateTime.UtcNow;
                while (!_stop)
                {
                    lock (_sync)
                    {
                        Sense();
                        I[_inputs - 1] = Running;
                        if (StartInput >= 0) { I[StartInput] = Start; }
                        if (ResetInput >= 0) { I[ResetInput] = Reset; }
                        if (StopInput >= 0) { I[StopInput] = !Stop; }
                        if (EstopInput >= 0) { I[EstopInput] = !Estop; }
                        if (AutoInput >= 0) { I[AutoInput] = Auto; }
                    }
                    int bytes = (_inputs + 7) / 8;
                    var coils = new byte[6 + bytes];
                    coils[0] = 15; coils[4] = (byte)_inputs; coils[5] = (byte)bytes;
                    for (int i = 0; i < _inputs; i++) { if (I[i]) { coils[6 + i / 8] |= (byte)(1 << (i % 8)); } }
                    Request(stream, coils);
                    if (_analogInputs > 0)
                    {
                        var write = new byte[6 + 2 * _analogInputs];
                        write[0] = 16; write[4] = (byte)_analogInputs; write[5] = (byte)(2 * _analogInputs);
                        for (int i = 0; i < _analogInputs; i++) { write[6 + 2 * i] = (byte)(ToController[i] >> 8); write[7 + 2 * i] = (byte)ToController[i]; }
                        Request(stream, write);
                    }
                    byte[] bits = Request(stream, new byte[] { 2, 0, 0, 0, (byte)_outputs });
                    byte[] words = _analogOutputs > 0 ? Request(stream, new byte[] { 4, 0, 0, 0, (byte)_analogOutputs }) : null;
                    var now = DateTime.UtcNow;
                    double dt = Math.Min(0.1, (now - last).TotalSeconds) * TimeScale;
                    int gap = (int)(now - last).TotalMilliseconds;
                    if (gap > LongestGap) { LongestGap = gap; }
                    if (gap > 100) { SlowExchanges++; }
                    last = now;
                    lock (_sync)
                    {
                        for (int i = 0; i < _outputs; i++) { O[i] = (bits[2 + i / 8] & (1 << (i % 8))) != 0; }
                        for (int i = 0; i < _analogOutputs; i++) { FromController[i] = (short)((words[2 + 2 * i] << 8) | words[3 + 2 * i]); }
                        if (Running) { Move(dt); }
                        Cycles++;
                    }
                    Thread.Sleep(5);
                }
            }
        }
        catch (Exception ex) { Error = ex.GetType().Name + ": " + ex.Message; }
    }

    private static byte[] Request(NetworkStream stream, byte[] pdu)
    {
        var frame = new byte[7 + pdu.Length];
        frame[5] = (byte)(pdu.Length + 1);
        frame[6] = 1;
        pdu.CopyTo(frame, 7);
        stream.Write(frame, 0, frame.Length);
        byte[] header = ReadExact(stream, 7);
        byte[] body = ReadExact(stream, ((header[4] << 8) | header[5]) - 1);
        if ((body[0] & 0x80) != 0) { throw new IOException("Modbus exception " + body[1] + " for function " + pdu[0]); }
        return body;
    }

    private static byte[] ReadExact(NetworkStream stream, int count)
    {
        var buffer = new byte[count];
        int offset = 0;
        while (offset < count)
        {
            int read = stream.Read(buffer, offset, count - offset);
            if (read == 0) { throw new IOException("Modbus: connection closed"); }
            offset += read;
        }
        return buffer;
    }
}
