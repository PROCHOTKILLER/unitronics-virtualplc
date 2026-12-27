using System;

public sealed class Scene : SceneModel
{
    // Positions in metres from the emitter: feeder 0-2, entry conveyor 2-8, turntable 8-10. Kind 1 = low box, 2 = high box.
    private const double FeederEnd = 2.0, TableStart = 8.0, TableEnd = 10.0, Curtain = 2.875, TableEntry = 7.875, FrontAt = 9.6, Size = 1.2, HalfBox = 0.25;
    private static readonly int[] Kinds = { 1, 2, 2, 1, 2, 1, 1, 2 };
    public readonly Track Entry = new Track(FeederEnd, TableStart, TableEnd + 0.5);
    /// <summary>Exit lanes: 0 = left, 1 = right; positions are distances from the middle of the turntable.</summary>
    public readonly Track[] Exit = { new Track(1.0, 6.5), new Track(1.0, 6.5) };
    public readonly int[][] Out = { new int[3], new int[3] };
    /// <summary>Side to which the rollers move a pallet with the output Load after the turn: 0 = left, 1 = right.</summary>
    public int LoadSide;
    public int Total, MostWaiting;
    /// <summary>0 = load position, 1 = turned by 90 degrees.</summary>
    public double Angle;
    private Item _onTable;
    private double _shift;
    private int _fed;

    public Scene() : base(17, 13, 0, 1) { StartInput = 11; ResetInput = 12; StopInput = 13; EstopInput = 14; AutoInput = 15; }

    protected override void Move(double dt)
    {
        if (Entry.Emit(Size, Kinds[_fed % Kinds.Length], 0.5)) { _fed++; }
        double rollers = (O[2] ? 0.45 : 0) - (O[3] ? 0.45 : 0);
        double before = Angle;
        Angle = Approach(Angle, O[4] ? 1 : 0, 0.7 / 1.5708 * dt);
        bool turning = Angle != before;
        if (turning && rollers != 0) { Violate("rollers run while the table turns"); }

        Entry.Speed[0] = O[0] ? 0.45 : 0;
        Entry.Speed[1] = O[1] ? 0.45 : 0;
        Entry.Speed[2] = Angle < 0.01 ? rollers : 0;
        Entry.Move(dt);
        MostWaiting = Math.Max(MostWaiting, Entry.Items.FindAll(delegate(Item i) { return i.Center > Curtain && i.Center < TableStart; }).Count);

        if (Angle > 0.02)
        {
            if (!Entry.Free(TableStart + 0.05, TableEnd))
            {
                Item item = Entry.Items.Find(delegate(Item i) { return i.Center > TableStart; });
                if (item == null || item.Front - item.Length < TableStart - 0.03 || item.Front > TableEnd + 0.03) { Violate("the table turns while a pallet is not completely on it"); }
                if (item != null) { Entry.Items.Remove(item); _onTable = item; _shift = 0; }
            }
        }
        if (_onTable != null && Angle > 0.99 && rollers != 0)
        {
            _shift += rollers * dt * (LoadSide == 0 ? -1 : 1);
            if (Math.Abs(_shift) > 0.7)
            {
                int side = _shift < 0 ? 0 : 1;
                Exit[side].Items.Add(new Item(0.7 + Size / 2, Size, _onTable.Kind));
                _onTable = null;
            }
        }
        for (int side = 0; side < 2; side++)
        {
            double outwards = Angle > 0.99 ? rollers * (LoadSide == side ? 1 : -1) : 0;
            Exit[side].Speed[0] = Math.Max(0, outwards);
            Exit[side].Speed[1] = O[5 + side] ? 0.45 : 0;
            if (turning && Exit[side].Covers(0.98)) { Violate("the table turns while a pallet leaves it"); }
            Exit[side].Move(dt);
            Item gone = Exit[side].TakePast(5.0);
            if (gone != null) { Out[side][gone.Kind]++; Total++; Log((gone.Kind == 1 ? "low" : "high") + " box at exit " + (side == 0 ? "left" : "right")); }
        }
        if (Entry.Items.Exists(delegate(Item i) { return i.Front > TableEnd + 0.2; })) { Violate("pallet ran over the turntable"); }
    }

    private bool LaneEntry(int side)
    {
        double edge = _onTable == null ? 0 : _shift * (side == 0 ? -1 : 1) + Size / 2;
        return Exit[side].Covers(1.0) || edge >= 1.0;
    }

    protected override void Sense()
    {
        Item seen = Entry.At(Curtain);
        bool box = seen != null && Math.Abs(seen.Center - Curtain) < HalfBox;
        I[0] = Entry.Covers(FeederEnd);
        I[1] = box; I[2] = box && seen.Kind == 2;
        I[3] = Entry.Covers(TableEntry);
        I[4] = Angle < 0.01; I[5] = Angle > 0.99;
        I[6] = Entry.Covers(FrontAt) || (_onTable != null && Math.Abs(_shift) < 0.05);
        I[7] = LaneEntry(1); I[8] = LaneEntry(0);
        I[9] = Exit[1].Covers(4.875); I[10] = Exit[0].Covers(4.875);
    }
}
