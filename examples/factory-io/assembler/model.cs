using System;

public sealed class Scene : SceneModel
{
    // Positions on both lines in metres from the emitter, taken from the scene: the eye stands before the clamp, the arm grips behind it.
    // Kind 1 = lid or bare base, 2 = base with a lid.
    private const double Eye = 1.375, Arm = 1.625, Bar = 1.75, Leaving = 2.0, LineEnd = 3.5, Size = 0.3, StrokeX = 1.125, StrokeZ = 0.625;
    public readonly Track Lids = new Track(LineEnd), Bases = new Track(LineEnd);
    public double X, Z;
    public bool Carrying;
    public int Finished;
    /// <summary>Set by the test: the lid under the arm disappears.</summary>
    public volatile bool TakeLid;
    private double _clampLid, _clampBase, _raiseBase, _raiseLid;
    private bool _movingX, _movingZ, _grab;

    public Scene() : base(16, 12, 0, 1) { StartInput = 10; ResetInput = 11; StopInput = 12; EstopInput = 13; AutoInput = 14; }

    private static Item AtArm(Track line) { return line.Items.Find(delegate(Item i) { return Math.Abs(i.Center - Arm) < 0.15; }); }

    protected override void Move(double dt)
    {
        Lids.Emit(Size, 1, 0.6);
        Bases.Emit(Size, 1, 0.6);
        double x = Approach(X, O[0] ? StrokeX : 0, 2 * dt), z = Approach(Z, O[1] ? StrokeZ : 0, 2 * dt);
        _movingX = x != X; _movingZ = z != Z;
        if (_movingX && Z > 0.05) { Violate("arm travels sideways while it is down"); }
        X = x;
        Z = z;

        Item lid = AtArm(Lids), part = AtArm(Bases);
        if (TakeLid && lid != null) { Lids.Items.Remove(lid); lid = null; TakeLid = false; Log("lid taken away"); }
        if (O[2] && !_grab && Z > StrokeZ - 0.05 && X < 0.01 && lid != null) { Carrying = true; }
        if (Carrying && Lids.Items.Contains(lid) && lid != null && X < 0.01 && Z < StrokeZ - 0.2)
        {
            if (_clampLid > 0.1) { Violate("lid pulled out of a closed clamp"); }
            Lids.Items.Remove(lid);
        }
        if (!O[2] && Carrying)
        {
            Carrying = false;
            if (X < 0.01 && Z > StrokeZ - 0.2) { }
            else if (X > StrokeX - 0.01 && Z > StrokeZ - 0.01 && part != null && part.Kind == 1 && _clampBase > 0.99) { part.Kind = 2; Log("lid on base"); }
            else { Violate("lid dropped"); }
        }
        _grab = O[2];

        _clampLid = Approach(_clampLid, O[4] ? 1 : 0, 3 * dt);
        _clampBase = Approach(_clampBase, O[7] ? 1 : 0, 3 * dt);
        _raiseLid = Approach(_raiseLid, O[5] ? 1 : 0, 2 * dt);
        _raiseBase = Approach(_raiseBase, O[8] ? 1 : 0, 2 * dt);
        if (O[3] && _clampLid > 0.4) { Violate("lids conveyor runs with a closed clamp"); }
        if (O[6] && _clampBase > 0.4) { Violate("bases conveyor runs with a closed clamp"); }
        Lids.Speed[0] = O[3] ? 0.6 : 0;
        Bases.Speed[0] = O[6] ? 0.6 : 0;
        Lids.Barrier = _raiseLid > 0.99 ? -1 : Bar;
        Bases.Barrier = _raiseBase > 0.99 ? -1 : Bar;
        Lids.Move(dt);
        Bases.Move(dt);
        if (_raiseBase < 0.9 && Bases.Covers(Bar + 0.05) && !O[8]) { Violate("bar lowered onto a part"); }
        Item gone = Bases.TakePast(Leaving + 0.02);
        if (gone != null)
        {
            if (gone.Kind == 2) { Finished++; Log("part finished"); } else { Violate("base left without a lid"); }
        }
    }

    protected override void Sense()
    {
        I[0] = _movingX; I[1] = _movingZ;
        // The gripper reports an item only when it is really under it.
        I[2] = Z > StrokeZ - 0.05 && (Carrying || (X < 0.01 && AtArm(Lids) != null) || (X > StrokeX - 0.01 && AtArm(Bases) != null));
        I[3] = Lids.Covers(Eye); I[4] = _clampLid > 0.99;
        // The positioners report both end positions of the bar.
        I[5] = _raiseLid > 0.99 || _raiseLid < 0.01;
        I[6] = Bases.Covers(Eye); I[7] = _clampBase > 0.99; I[8] = _raiseBase > 0.99 || _raiseBase < 0.01;
        I[9] = Bases.Covers(Leaving);
    }
}
