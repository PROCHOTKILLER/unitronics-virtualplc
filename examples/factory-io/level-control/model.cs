using System;

public sealed class Scene : SceneModel
{
    // Tank data from the Factory I/O manual: 3 m high, 2 m wide, inflow up to 0.25 m3/s, outflow up to 0.3543 m3/s when full.
    private const double Height = 3, Area = Math.PI, MaxIn = 0.25, MaxOut = 0.3543;
    public double Level, Knob = 5, HighestLevel;
    private double _flow;

    public Scene() : base(4, 3, 3, 4) { StartInput = 0; ResetInput = 1; StopInput = 2; }

    /// <summary>Level in 0.1 % of the height.</summary>
    public double Percent10 { get { return Level / Height * 1000; } }
    public double Flow10 { get { return _flow / MaxOut * 1000; } }

    protected override void Move(double dt)
    {
        _flow = MaxOut * Volts(1) / 10 * Math.Sqrt(Level / Height);
        Level = Math.Max(0, Level + (MaxIn * Volts(0) / 10 - _flow) / Area * dt);
        HighestLevel = Math.Max(HighestLevel, Percent10);
        if (Level > Height) { Level = Height; Violate("the tank is full"); }
    }

    protected override void Sense()
    {
        SetVolts(0, Level / Height * 10); SetVolts(1, _flow / MaxOut * 10); SetVolts(2, Knob);
    }
}
