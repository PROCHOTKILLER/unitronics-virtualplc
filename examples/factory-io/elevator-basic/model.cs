using System;
using System.Collections.Generic;

// [INTENT AND RATIONALE] Two lifts, three floors. All lengths are in scene units (0.125 m), along the pallet path:
// entry conveyor to 112, left platform 112-124, floors 124-155, right platform 155-167, exit conveyor from 167.
public sealed class Scene : SceneModel
{
    private const double Pallet = 9.6, Base = 2, FloorHeight = 25, Rolls = 3.6, Travel = 5.44, SlowTravel = 1.09, Tolerance = 0.6;

    private sealed class Load
    {
        public double Front;
        public int Floor = -1;
        public double Rear { get { return Front - Pallet; } }
        public bool Spans(double z) { return Front > z && Rear < z; }
    }

    private readonly List<Load> _pallets = new List<Load>();
    private double _emitter;
    private bool _inverted;
    public double Left = 14, Right = 40;
    public bool LeftMoves, RightMoves;
    public readonly List<int> Delivered = new List<int>();

    public Scene() : base(30, 29, 0, 0) { StartInput = 24; ResetInput = 25; StopInput = 26; EstopInput = 27; AutoInput = 28; }

    public int Count { get { lock (Sync) { return Delivered.Count; } } }

    /// <summary>A new start of the scene: no pallets, lifts between the floors.</summary>
    public void Restart(bool inverted)
    {
        lock (Sync) { _pallets.Clear(); _inverted = inverted; Left = 45; Right = 10; _emitter = 0; }
    }

    private static double Level(int floor) { return Base + FloorHeight * floor; }

    private double Lift(double height, bool up, bool down, bool slow, double dt, double edge1, double edge2, string name, out bool moves)
    {
        double speed = up == down ? 0 : (up ? 1 : -1) * (slow ? SlowTravel : Travel);
        double next = Math.Max(1, Math.Min(57, height + speed * dt));
        moves = next != height;
        if (up && down) { Violate(name + ": up and down at the same time"); }
        if (moves && _pallets.Exists(delegate(Load p) { return (p.Spans(edge1) || p.Spans(edge2)) && OnLift(p, edge1, edge2); })) { Violate(name + " moves with a pallet across its edge"); }
        return next;
    }

    // A pallet that waits at a sensor sticks out a little. The way it runs on after the sensor grows with the time scale of the test: 0.5 (6 cm) in real time.
    private double Overrun { get { return 0.5 * TimeScale; } }

    private bool OnLift(Load p, double edge1, double edge2) { return p.Front > edge1 + Overrun && p.Rear < edge2 - 0.1; }

    private double SpeedAt(Load p)
    {
        double centre = p.Front - Pallet / 2;
        if (centre < 112) { return O[0] ? Rolls : 0; }
        if (centre < 124) { return O[2] == O[1] ? 0 : (O[2] ? Rolls : -Rolls); }
        if (centre < 155) { return O[p.Floor == 0 ? 3 : 12 + p.Floor] ? Rolls : 0; }
        if (centre < 167) { return O[5] == O[4] ? 0 : (O[5] ? Rolls : -Rolls); }
        return O[6] ? Rolls : 0;
    }

    protected override void Move(double dt)
    {
        Left = Lift(Left, O[7], O[9], O[8], dt, 112, 124, "left lift", out LeftMoves);
        Right = Lift(Right, O[10], O[12], O[11], dt, 155, 167, "right lift", out RightMoves);

        _emitter -= dt;
        if (_emitter <= 0 && !_pallets.Exists(delegate(Load p) { return p.Rear < 112; }))
        {
            _pallets.Add(new Load { Front = 111.5 });
            _emitter = 1.5;
        }

        _pallets.Sort(delegate(Load a, Load b) { return b.Front.CompareTo(a.Front); });
        foreach (Load p in _pallets)
        {
            double speed = SpeedAt(p);
            // The roller of the platform also pulls a pallet whose front is already on it when the conveyor behind it stands.
            double next = p.Front + speed * dt;
            if (p.Floor < 0 && next > 124) { p.Floor = (int)Math.Round((Left - Base) / FloorHeight); }
            foreach (Load q in _pallets)
            {
                if (q == p || q.Front <= p.Front) { continue; }
                bool sameLane = q.Rear < 124 && p.Floor < 0 || p.Floor >= 0 && p.Floor == q.Floor && q.Rear < 155 || p.Front > 155;
                if (sameLane) { next = Math.Min(next, Math.Max(p.Front, q.Rear)); }
            }
            p.Front = next;
            if (p.Spans(112) && Math.Abs(Left - Level(0)) > Tolerance && p.Front > 112 + Overrun) { Violate("a pallet goes onto the left lift, which is not level"); }
            if (p.Spans(124) && Math.Abs(Left - Level(p.Floor)) > Tolerance) { Violate("a pallet leaves the left lift, which is not level"); }
            if (p.Spans(155) && p.Front > 155 + Overrun && Math.Abs(Right - Level(p.Floor)) > Tolerance) { Violate("a pallet goes onto the right lift, which is not level"); }
            if (p.Spans(167) && Math.Abs(Right - Level(0)) > Tolerance) { Violate("a pallet leaves the right lift, which is not level"); }
        }
        foreach (Load p in _pallets.FindAll(delegate(Load q) { return q.Front - Pallet / 2 > 178; }))
        {
            Delivered.Add(p.Floor);
            Log("delivered from floor " + p.Floor);
            _pallets.Remove(p);
        }
    }

    private bool At(double z, int floor) { return _pallets.Exists(delegate(Load p) { return p.Front >= z && p.Rear <= z && (floor < 0 || p.Floor == floor); }); }

    protected override void Sense()
    {
        I[0] = !At(112, -1);
        I[1] = At(113, -1) == _inverted;
        I[2] = At(123, -1) == _inverted;
        I[5] = At(156, -1) == _inverted;
        I[6] = At(166, -1) == _inverted;
        I[7] = !At(173, -1);
        for (int n = 0; n < 3; n++)
        {
            I[n == 0 ? 3 : 6 + 2 * n] = !At(124.1, n);
            I[n == 0 ? 4 : 7 + 2 * n] = !At(155, n);
            double low = 3 + FloorHeight * n, high = 6 + FloorHeight * n;
            I[12 + 2 * n] = Plate(Left, low);
            I[13 + 2 * n] = Plate(Left, high);
            I[18 + 2 * n] = Plate(Right, low);
            I[19 + 2 * n] = Plate(Right, high);
        }
    }

    // The metal plate that the inductive sensors see.
    private static bool Plate(double height, double sensor) { return height + 0.5 <= sensor && height + 4.5 >= sensor; }
}
