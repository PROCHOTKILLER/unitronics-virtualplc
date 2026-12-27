using System;
using System.Collections.Generic;

// [INTENT AND RATIONALE] One lift, floor 0 for the boxes and floors 1-3 with items. The box path is in scene units (0.125 m):
// entry conveyor to 145, platform 145-157, exit conveyor from 157. The item conveyors are in metres.
public sealed class Scene : SceneModel
{
    private const double BoxLength = 6, Rolls = 3.6, Travel = 5.44, SlowTravel = 1.09, Tolerance = 0.6, Fall = 1.5, ItemSensor = 1.875;
    private static readonly double[] Level = { 2, 6, 27, 48 };
    private static readonly int[] LowSensor = { 3, 7, 28, 49 }, HighSensor = { 6, 10, 31, 52 };
    private static readonly double[] Every = { 0, 7, 9, 3 };

    private sealed class Box
    {
        public double Front;
        public int Items;
        public double Rear { get { return Front - BoxLength; } }
        public bool Spans(double z) { return Front > z && Rear < z; }
    }

    private readonly List<Box> _boxes = new List<Box>();
    private readonly Track[] _belts = { null, new Track(2.0), new Track(2.0), new Track(2.0) };
    private readonly double[] _next = new double[4];
    private readonly List<double[]> _falling = new List<double[]>();
    private double _emitter;
    private bool _inverted;
    public double Lift = 16;
    public bool LiftMoves;
    /// <summary>Items in each box that left the scene, and items taken from each floor.</summary>
    public readonly List<int> Delivered = new List<int>();
    public readonly int[] Taken = new int[4];

    public Scene() : base(20, 26, 0, 1) { StartInput = 14; ResetInput = 15; StopInput = 16; EstopInput = 17; AutoInput = 18; }

    public int Count { get { lock (Sync) { return Delivered.Count; } } }

    /// <summary>A new start of the scene: no boxes and items, the lift between two floors.</summary>
    public void Restart(bool inverted)
    {
        lock (Sync)
        {
            _boxes.Clear(); _falling.Clear(); _emitter = 0; _inverted = inverted; Lift = 40;
            for (int n = 1; n < 4; n++) { _belts[n].Items.Clear(); }
        }
    }

    private double SpeedAt(Box b)
    {
        double centre = b.Front - BoxLength / 2;
        if (centre < 145) { return O[0] ? Rolls : 0; }
        if (centre < 157) { return O[5] == O[6] ? 0 : (O[5] ? Rolls : -Rolls); }
        return O[4] ? Rolls : 0;
    }

    private bool IsAt(int floor) { return Math.Abs(Lift - Level[floor]) <= Tolerance; }
    private Box OnLift() { return _boxes.Find(delegate(Box b) { return b.Front > 145.6 && b.Rear < 156.9; }); }

    protected override void Move(double dt)
    {
        double speed = O[7] == O[8] ? 0 : (O[7] ? 1 : -1) * (O[9] ? SlowTravel : Travel);
        if (O[7] && O[8]) { Violate("up and down at the same time"); }
        double before = Lift;
        Lift = Math.Max(1, Math.Min(55, Lift + speed * dt));
        LiftMoves = Lift != before;
        Box carried = OnLift();
        if (LiftMoves && carried != null && (carried.Spans(145) || carried.Spans(157))) { Violate("the lift moves with a box across its edge"); }
        if (LiftMoves && _falling.Count > 0) { Violate("the lift moves while an item falls"); }

        _emitter -= dt;
        if (_emitter <= 0 && !_boxes.Exists(delegate(Box b) { return b.Rear < 122; }))
        {
            _boxes.Add(new Box { Front = 121 });
            _emitter = 2;
        }
        _boxes.Sort(delegate(Box a, Box b) { return b.Front.CompareTo(a.Front); });
        double limit = double.MaxValue;
        foreach (Box b in _boxes)
        {
            b.Front = Math.Min(b.Front + SpeedAt(b) * dt, Math.Max(b.Front, limit));
            limit = b.Rear;
            if (b.Spans(145) && b.Front > 145.6 && !IsAt(0)) { Violate("a box goes onto the lift, which is not at floor 0"); }
            if (b.Spans(157) && !IsAt(0)) { Violate("a box leaves the lift, which is not at floor 0"); }
        }
        foreach (Box b in _boxes.FindAll(delegate(Box x) { return x.Rear > 165; }))
        {
            Delivered.Add(b.Items);
            Log("box out with " + b.Items + " items");
            _boxes.Remove(b);
        }

        for (int n = 1; n < 4; n++)
        {
            _next[n] -= dt;
            if (_next[n] <= 0 && _belts[n].Emit(0.2, 1, 0.15)) { _next[n] = Every[n]; }
            _belts[n].Speed[0] = O[n] ? 0.6 : 0;
            _belts[n].Move(dt);
            // An item leaves the belt over its end; from there it slides down the chute.
            if (_belts[n].TakePast(ItemSensor + 0.02) != null) { _falling.Add(new double[] { n, Fall }); }
        }
        foreach (double[] item in _falling.ToArray())
        {
            item[1] -= dt;
            if (item[1] > 0) { continue; }
            _falling.Remove(item);
            int floor = (int)item[0];
            Box box = OnLift();
            if (!IsAt(floor) || box == null || box.Rear < 145 || box.Front > 157) { Violate("an item of floor " + floor + " falls next to the box"); }
            else { box.Items++; Taken[floor]++; }
        }
    }

    private bool Covers(double z) { return _boxes.Exists(delegate(Box b) { return b.Front >= z && b.Rear <= z; }); }

    protected override void Sense()
    {
        for (int n = 1; n < 4; n++) { I[n - 1] = !_belts[n].Covers(ItemSensor); }
        I[3] = !Covers(145);
        I[4] = Covers(146) == _inverted;
        I[5] = Covers(156) == _inverted;
        for (int n = 0; n < 4; n++)
        {
            I[6 + 2 * n] = Plate(LowSensor[n]);
            I[7 + 2 * n] = Plate(HighSensor[n]);
        }
    }

    // The metal plate that the inductive sensors see.
    private bool Plate(double sensor) { return Lift + 0.5 <= sensor && Lift + 4.5 >= sensor; }
}
