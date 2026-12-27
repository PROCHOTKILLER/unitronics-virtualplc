using System;

public sealed class Scene : SceneModel
{
    // Positions in metres from the start of the buffer conveyor.
    private const double Entry = 1.25, BufferExit = 3.875, Blade = 4.0, Exit = 8.0, LineEnd = 8.125, Size = 0.5;
    public readonly Track Line = new Track(Blade, LineEnd);
    public double Knob = 5;
    public int Finished;
    private double _blade;

    public Scene() : base(9, 4, 1, 3) { StartInput = 3; ResetInput = 4; StopInput = 5; AutoInput = 6; EstopInput = 7; }

    protected override void Move(double dt)
    {
        Line.Emit(Size, 1, 0.25);
        _blade = Approach(_blade, O[0] ? 1 : 0, 4 * dt);
        if (_blade > 0.1 && _blade < 0.9 && O[0] && Line.Covers(Blade + 0.03)) { Violate("blade raised under a box"); }
        Line.Barrier = _blade > 0.5 ? Blade : -1;
        Line.Speed[0] = Volts(0) / 10 * 3;
        Line.Speed[1] = Volts(1) / 10 * 3;
        Line.Move(dt);
        if (Line.Items.FindAll(delegate(Item i) { return i.Center > Blade; }).Count > 1) { Violate("two boxes on the exit conveyor"); }
        if (Line.TakePast(Exit + 0.02) != null) { Finished++; Log("box out"); }
    }

    protected override void Sense()
    {
        I[0] = Line.Covers(Entry); I[1] = !Line.Covers(BufferExit); I[2] = !Line.Covers(Exit);
        SetVolts(0, Knob);
    }
}
