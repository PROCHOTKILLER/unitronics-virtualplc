using System;
using System.Collections.Generic;

public sealed class Scene : SceneModel
{
    // Pallet line in metres: feeder 0-4.05, elevator 4.05-5.35, exit conveyor from 5.35. Box line: feeder 0-4, load belt 4-5.6.
    private const double ElevatorStart = 4.05, ElevatorEnd = 5.35, PalletSize = 1.2, BoxSize = 0.3, BeltStart = 4.0, BeltEnd = 5.5;
    private const int Bottom = 7;
    public readonly Track Pallets = new Track(ElevatorStart, ElevatorEnd, 9.4), Boxes = new Track(BeltStart, BeltEnd + 0.1);
    /// <summary>Boxes per layer of each finished pallet.</summary>
    public readonly List<string> Finished = new List<string>();
    /// <summary>The two sensors with an uncertain polarity are inverted.</summary>
    public bool Inverted;
    /// <summary>Elevator position in steps: 0 = at the plate, 7 = down.</summary>
    public double Elevator = Bottom;
    public double Pusher;
    private readonly List<int> _layers = new List<int>();
    private double _plate, _clamp, _goal = Bottom;
    private int _onPlate;
    private bool _moving, _up, _down, _pushed, _toEnd;

    public Scene() : base(14, 16, 0, 0) { StartInput = 8; ResetInput = 9; StopInput = 10; EstopInput = 11; AutoInput = 12; }

    /// <summary>A new start of the scene: all items are gone and the parts are in their initial position.</summary>
    public void Restart(bool inverted)
    {
        lock (Sync)
        {
            Pallets.Items.Clear(); Boxes.Items.Clear(); _layers.Clear();
            _onPlate = 0; Pusher = 0; _plate = 0; _clamp = 0; Elevator = Bottom; _goal = Bottom; Inverted = inverted;
        }
    }

    private Item OnElevator() { return Pallets.Items.Find(delegate(Item i) { return i.Center > ElevatorStart && i.Center <= ElevatorEnd; }); }

    protected override void Move(double dt)
    {
        Pallets.Emit(PalletSize, 1, 0.5);
        Boxes.Emit(BoxSize, 1, 0.3);

        // Elevator: one step per command, or to the end while "Move to limit" is on.
        // Without the command the move to the end stops at once; a started step is finished.
        if (O[3]) { _goal = O[4] ? 0 : O[5] ? Bottom : Elevator; _toEnd = true; }
        else if (_toEnd) { _goal = Elevator; _toEnd = false; }
        else if (O[4] && !_up) { _goal = Math.Max(0, Math.Round(Elevator) - 1); }
        else if (O[5] && !_down) { _goal = Math.Min(Bottom, Math.Round(Elevator) + 1); }
        _up = O[4]; _down = O[5];
        double before = Elevator;
        Elevator = Approach(Elevator, _goal, 4 * dt);
        _moving = Elevator != before;
        Item pallet = OnElevator();
        if (_moving && pallet != null && (pallet.Front > ElevatorEnd + 0.2 || pallet.Front - pallet.Length < ElevatorStart - 0.1)) { Violate("the elevator moves with a pallet across its edge"); }
        if (_moving && Elevator < before && _plate > 0.05) { Violate("the elevator goes up with an open plate"); }

        bool down = Elevator > Bottom - 0.01;
        Pallets.Speed[0] = O[0] ? 0.45 : 0;
        Pallets.Speed[1] = O[1] ? 0.45 : 0;
        Pallets.Speed[2] = O[2] ? 0.45 : 0;
        if (!down && O[1]) { Violate("the chain runs while the elevator is not down"); }
        if (!down && O[0]) { Violate("a pallet is fed while the elevator is not down"); }
        Pallets.Move(dt);
        pallet = OnElevator();
        if (pallet == null && _layers.Count > 0)
        {
            Finished.Add(string.Join("+", _layers.ConvertAll<string>(delegate(int n) { return n.ToString(); }).ToArray()));
            Log("pallet out with " + Finished[Finished.Count - 1]);
            _layers.Clear();
        }
        Pallets.TakePast(8);

        Boxes.Speed[0] = O[6] ? 0.6 : 0;
        Boxes.Speed[1] = O[9] ? 0.6 : 0;
        Boxes.Barrier = BeltEnd;
        Boxes.Move(dt);
        Pusher = Approach(Pusher, O[8] ? 1 : 0, 1.5 * dt);
        if (Pusher > 0.02 && O[9]) { Violate("the load belt runs while the pusher is out"); }
        if (Pusher > 0.5 && !_pushed)
        {
            _pushed = true;
            List<Item> row = Boxes.Items.FindAll(delegate(Item i) { return i.Front > BeltStart; });
            if (row.Count == 0 || row.Exists(delegate(Item i) { return i.Front - i.Length < BeltStart; })) { Violate("no row, or a box lies across the edge of the load belt"); }
            if (row.Count > 0 && Math.Abs(row[0].Front - BeltEnd) > 0.01) { Violate("the row has not reached the end of the belt"); }
            if (_plate > 0.02) { Violate("boxes are pushed onto an open plate"); }
            foreach (Item box in row) { Boxes.Items.Remove(box); _onPlate++; }
        }
        if (Pusher == 0) { _pushed = false; }

        _clamp = Approach(_clamp, O[10] ? 1 : 0, 2 * dt);
        _plate = Approach(_plate, O[11] ? 1 : 0, 1.2 * dt);
        if (_plate > 0.3 && Pusher > 0.02) { Violate("the plate opens while the pusher is out"); }
        if (_plate > 0.8 && _onPlate > 0)
        {
            if (_clamp < 0.99) { Violate("the plate opens without the clamp"); }
            if (pallet == null || Math.Abs(Elevator - _layers.Count) > 0.05) { Violate("layer " + _layers.Count + " drops onto nothing, elevator at " + Elevator); }
            _layers.Add(_onPlate);
            _onPlate = 0;
        }
    }

    protected override void Sense()
    {
        I[0] = !Pallets.Covers(3.875); I[1] = !Pallets.Covers(5.45);
        I[2] = Pallets.Covers(5.28) != Inverted;
        I[3] = !Boxes.Covers(3.75);
        I[4] = Pusher == 0 || Pusher == 1;
        // Normal: on at both ends of the movement. Inverted: off only when the plate is fully open.
        I[5] = Inverted ? _plate != 1 : _plate == 0 || _plate == 1;
        I[6] = _clamp == 1; I[7] = _moving;
    }
}
