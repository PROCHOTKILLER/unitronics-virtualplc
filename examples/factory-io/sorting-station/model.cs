using System;

public sealed class Scene : SceneModel
{
    // Positions in metres from the start of the entry conveyor. The kind of an item is its code (1-6).
    private const double Blade = 4.0, Sensor = 3.75, Vision = 3.7, LineEnd = 8.125, Size = 0.3;
    private static readonly double[] SorterAt = { 4.9, 6.3, 7.7 };
    private static readonly int[] Kinds = { 1, 5, 3, 4, 2, 6 };
    public readonly Track Line = new Track(Blade, LineEnd);
    /// <summary>Items taken off by the sorters, per code; the last row counts the items at the end of the conveyor.</summary>
    public readonly int[][] Taken = { new int[7], new int[7], new int[7], new int[7] };
    public int Total;
    private readonly double[] _arm = new double[3];
    private double _blade;
    private int _fed;

    public Scene() : base(7, 12, 1, 3) { StartInput = 1; ResetInput = 2; StopInput = 3; EstopInput = 4; AutoInput = 5; }

    private void Take(int place, Item item) { Taken[place][item.Kind]++; Total++; Log("code " + item.Kind + " at place " + (place + 1)); }

    protected override void Move(double dt)
    {
        if (Line.Emit(Size, Kinds[_fed % Kinds.Length], 0.7)) { _fed++; }
        _blade = Approach(_blade, O[1] ? 1 : 0, 4 * dt);
        if (O[1] && _blade > 0.1 && _blade < 0.9 && Line.Covers(Blade + 0.03)) { Violate("blade raised under an item"); }
        Line.Barrier = _blade > 0.5 ? Blade : -1;
        Line.Speed[0] = O[0] ? 0.6 : 0;
        Line.Speed[1] = O[2] ? 0.6 : 0;
        Line.Move(dt);
        if (Line.Items.FindAll(delegate(Item i) { return i.Center > Blade; }).Count > 1) { Violate("two items on the exit conveyor"); }
        for (int n = 0; n < 3; n++)
        {
            _arm[n] = Approach(_arm[n], O[3 + 2 * n] ? 1 : 0, 5 * dt);
            Item item = Line.At(SorterAt[n]);
            if (item == null || item.Center < SorterAt[n]) { continue; }
            if (_arm[n] > 0.9 && O[4 + 2 * n]) { Line.Items.Remove(item); Take(n, item); }
            else if (_arm[n] > 0.1) { Violate("sorter " + (n + 1) + " moves while an item passes"); }
        }
        Item last = Line.TakePast(LineEnd - 0.3);
        if (last != null) { Take(3, last); }
    }

    protected override void Sense()
    {
        I[0] = !Line.Covers(Sensor);
        Item seen = Line.At(Vision);
        ToController[0] = seen == null ? 0 : seen.Kind;
    }
}
