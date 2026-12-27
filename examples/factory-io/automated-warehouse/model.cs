using System;
using System.Collections.Generic;

// Crane with forks and a lifting platform, a rack of 9 x 6 cells, one conveyor line in and one out. Lengths in metres.
public sealed class Scene : SceneModel
{
    private const double CraneX = 1.4, CraneZ = 1.7, ForkSpeed = 0.5, ForkReach = 1.2, LiftTime = 0.4, Belt = 0.45;
    private const double LoadStop = 4.0, PalletLength = 1.2;

    private readonly List<double> _inbound = new List<double>();
    private readonly List<double> _outbound = new List<double>();
    private double _lift, _emitTimer = 100;
    private bool _movingX, _movingZ;

    public readonly bool[] Cells = new bool[55];
    public double X, Z, Fork;
    public bool Carry;
    public volatile bool Emit = true, ForkJam, ExitJam;
    public volatile int Stored, Picked, Delivered, LastPicked;

    public Scene() : base(15, 10, 0, 1) { StartInput = 9; ResetInput = 10; StopInput = 11; EstopInput = 12; AutoInput = 13; }

    private bool AtMiddle { get { return Math.Abs(Fork) < 0.005; } }
    private bool AtRest { get { return Math.Abs(X) < 0.005 && Math.Abs(Z) < 0.005; } }
    private static double CellX(int cell) { return 10.5 * ((cell - 1) % 9 + 1) / 9.0; }
    private static double CellZ(int cell) { return 6.625 * ((cell - 1) / 9) / 5.0; }

    public int CurrentCell
    {
        get
        {
            for (int k = 1; k <= 54; k++) { if (Math.Abs(X - CellX(k)) < 0.005 && Math.Abs(Z - CellZ(k)) < 0.005) { return k; } }
            return 0;
        }
    }

    public int Count { get { lock (Sync) { int n = 0; foreach (bool c in Cells) { if (c) { n++; } } return n; } } }

    protected override void Sense()
    {
        I[0] = !_inbound.Exists(delegate(double p) { return p >= 0.3 && p <= 1.5; });
        I[1] = !_inbound.Exists(delegate(double p) { return p >= LoadStop; });
        I[2] = Fork <= -ForkReach + 0.001;
        I[3] = AtMiddle;
        I[4] = Fork >= ForkReach - 0.001;
        I[5] = !_outbound.Exists(delegate(double p) { return p <= 1.0; });
        I[6] = !_outbound.Exists(delegate(double p) { return p >= 7.0 && p <= 8.2; });
        I[7] = _movingX;
        I[8] = _movingZ;
    }

    protected override void Move(double dt)
    {
        int target = FromController[0];
        bool left = O[2], right = O[3];
        if (left && right) { Violate("forks to both sides"); }
        if (target < 0 || target > 55) { Violate("target position out of range"); }

        // Target 0 stops the crane, 1-54 is a cell, above 54 is the rest position.
        double oldX = X, oldZ = Z;
        if (target != 0)
        {
            X = Approach(X, target > 54 ? 0 : CellX(target), CraneX * dt);
            Z = Approach(Z, target > 54 ? 0 : CellZ(target), CraneZ * dt);
        }
        _movingX = Math.Abs(X - oldX) > 1e-9;
        bool travelZ = Math.Abs(Z - oldZ) > 1e-9;
        if ((_movingX || travelZ) && !AtMiddle) { Violate("travel with the forks out"); }

        double oldFork = Fork;
        if (!ForkJam) { Fork = Approach(Fork, left == right ? 0 : (left ? -ForkReach : ForkReach), ForkSpeed * dt); }
        if (oldFork != Fork && (_movingX || travelZ)) { Violate("forks move during travel"); }

        // The pallet changes its place in the middle of the lift stroke.
        double oldLift = _lift;
        _lift = Approach(_lift, O[4] ? 1 : 0, dt / LiftTime);
        bool lifting = oldLift != _lift;
        _movingZ = travelZ || lifting;
        if (lifting && (_movingX || oldFork != Fork)) { Violate("lift moves during travel or with moving forks"); }
        if (oldLift < 0.5 && _lift >= 0.5) { Raise(); }
        if (oldLift >= 0.5 && _lift < 0.5) { Lower(); }

        _emitTimer += dt;
        if (Emit && _emitTimer >= 4.5 && !_inbound.Exists(delegate(double p) { return p < PalletLength + 0.3; })) { _inbound.Add(0); _emitTimer = 0; }
        if (O[1] && AtRest && Fork < -0.05) { Violate("load conveyor runs under the forks"); }
        double limit = double.MaxValue;
        for (int i = 0; i < _inbound.Count; i++)
        {
            double next = _inbound[i] + ((_inbound[i] < 2.0 ? O[0] : O[1]) ? Belt * dt : 0);
            _inbound[i] = Math.Max(_inbound[i], Math.Min(next, limit));
            limit = _inbound[i] - PalletLength;
            if (_inbound[i] > LoadStop + 0.35) { Violate("pallet passed the end of the load conveyor"); _inbound[i] = LoadStop + 0.35; }
        }

        if (O[5] && AtRest && Fork > 0.05) { Violate("unload conveyor runs under the forks"); }
        for (int i = _outbound.Count - 1; i >= 0; i--)
        {
            if (_outbound[i] < 3.6 ? O[5] : O[6] && !ExitJam) { _outbound[i] += Belt * dt; }
            if (_outbound[i] > 8.4) { _outbound.RemoveAt(i); Delivered++; Log("delivered"); }
        }
    }

    private void Raise()
    {
        if (AtMiddle) { return; }
        int cell = CurrentCell;
        if (Carry) { Violate("lifting with a pallet already on the forks"); return; }
        if (Fork <= -ForkReach + 0.001 && AtRest)
        {
            int index = _inbound.FindIndex(delegate(double p) { return p >= LoadStop - 0.05; });
            if (index < 0) { Violate("lifting without a pallet at Load"); return; }
            _inbound.RemoveAt(index);
            Carry = true;
            Log("taken from Load");
        }
        else if (Fork >= ForkReach - 0.001 && cell > 0)
        {
            if (!Cells[cell]) { Violate("lifting in the empty cell " + cell); return; }
            Cells[cell] = false;
            Carry = true;
            LastPicked = cell;
            Picked++;
            Log("taken from cell " + cell);
        }
        else { Violate("lifting in a wrong position"); }
    }

    private void Lower()
    {
        int cell = CurrentCell;
        if (AtMiddle) { if (Carry) { Violate("lowering a pallet with the forks in"); } return; }
        if (!Carry) { Violate("lowering without a pallet"); return; }
        if (Fork >= ForkReach - 0.001 && cell > 0)
        {
            if (Cells[cell]) { Violate("lowering into the occupied cell " + cell); return; }
            Cells[cell] = true;
            Stored++;
            Log("stored in cell " + cell);
        }
        else if (Fork >= ForkReach - 0.001 && AtRest)
        {
            if (_outbound.Exists(delegate(double p) { return p < 1.4; })) { Violate("lowering onto the occupied unload conveyor"); }
            _outbound.Add(0);
            Log("at Unload");
        }
        else { Violate("lowering in a wrong position"); }
        Carry = false;
    }
}
