using System;

public sealed class Scene : SceneModel
{
    // Positions on both lines in metres from the emitter; kind 1 = lid or bare base, 2 = base with a lid.
    private const double Blade = 2.0, Sensor = 1.875, Leaving = 2.125, LineEnd = 4.0, Size = 0.3;
    // Positions of the arm above both lines: 1.1 V and 8.85 V of the stroke, neither is an end position.
    private const double StrokeX = 1.125, StrokeZ = 0.625, LidX = 0.124, BaseX = 0.996, Contact = 0.55;
    public readonly Track Lids = new Track(Blade, LineEnd), Bases = new Track(Blade, LineEnd);
    public double X, Z;
    public bool Carrying;
    public int Finished;
    private double _blade1, _blade2;
    private bool _grab;

    public Scene() : base(10, 10, 2, 3) { StartInput = 4; ResetInput = 5; StopInput = 6; EstopInput = 7; AutoInput = 8; }

    private static Item AtBlade(Track line) { return line.Items.Find(delegate(Item i) { return Math.Abs(i.Front - Blade) < 0.02; }); }

    protected override void Move(double dt)
    {
        Lids.Emit(Size, 1, 0.6);
        Bases.Emit(Size, 1, 0.9);
        double x = Approach(X, Volts(0) / 10 * StrokeX, 2 * dt);
        if (Math.Abs(x - X) > 1e-6 && Z > 0.05) { Violate("arm travels sideways while it is down"); }
        X = x;
        Item lid = AtBlade(Lids), part = AtBlade(Bases);
        bool atLids = Math.Abs(X - LidX) < 0.02, overLid = atLids && lid != null, overBase = Math.Abs(X - BaseX) < 0.02 && part != null;
        // The arm stops when the gripper or the carried lid touches an item.
        Z = Math.Min(Approach(Z, Volts(1) / 10 * StrokeZ, 2 * dt), overLid ? Contact : overBase ? Contact - 0.05 : StrokeZ);

        if (O[6] && !_grab && overLid && Z > Contact - 0.03) { Carrying = true; }
        if (Carrying && lid != null && atLids && Z < Contact - 0.1) { Lids.Items.Remove(lid); }
        if (!O[6] && Carrying)
        {
            Carrying = false;
            if (atLids && Z > Contact - 0.1) { }
            else if (overBase && Z > Contact - 0.08 && part.Kind == 1) { part.Kind = 2; Log("lid on base"); }
            else { Violate("lid dropped"); }
        }
        _grab = O[6];

        _blade1 = Approach(_blade1, O[1] ? 1 : 0, 4 * dt);
        _blade2 = Approach(_blade2, O[4] ? 1 : 0, 4 * dt);
        if (_blade2 > 0.1 && _blade2 < 0.9 && O[4] && Bases.Covers(Blade)) { Violate("blade raised under a base"); }
        Lids.Speed[0] = O[0] ? 0.6 : 0; Lids.Speed[1] = O[2] ? 0.6 : 0;
        Bases.Speed[0] = O[3] ? 0.6 : 0; Bases.Speed[1] = O[5] ? 0.6 : 0;
        Lids.Barrier = _blade1 > 0.5 ? Blade : -1;
        Bases.Barrier = _blade2 > 0.5 ? Blade : -1;
        Lids.Move(dt);
        Bases.Move(dt);
        if (Lids.TakePast(LineEnd - 0.4) != null) { Violate("lid left the station"); }
        Item gone = Bases.TakePast(Leaving + 0.02);
        if (gone != null)
        {
            if (gone.Kind == 2) { Finished++; Log("part finished"); } else { Violate("base left without a lid"); }
        }
    }

    protected override void Sense()
    {
        I[0] = Z > Contact - 0.06 && (Carrying || (Math.Abs(X - LidX) < 0.02 && AtBlade(Lids) != null));
        I[1] = Lids.Covers(Sensor); I[2] = Bases.Covers(Sensor); I[3] = Bases.Covers(Leaving);
        SetVolts(0, X / StrokeX * 10); SetVolts(1, Z / StrokeZ * 10);
    }
}
