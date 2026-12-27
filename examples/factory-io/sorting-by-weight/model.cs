using System;

public sealed class Scene : SceneModel
{
    // Positions in metres from the start of the entry conveyor. The kind of an item is its weight in kg.
    private const double EntryEnd = 2.0, ScaleEnd = 3.125, WheelsEnd = 4.125, LineEnd = 8.0, Size = 0.5;
    private const double EntrySensor = 1.75, ScaleSensor = 2.75, ScaleExit = 3.15;
    private static readonly int[] Kinds = { 8, 15, 10, 15, 8, 10 };
    public readonly Track Main = new Track(EntryEnd, ScaleEnd, WheelsEnd, LineEnd);
    /// <summary>Side lanes: 0 = left, 1 = right; positions are distances from the middle of the sorter.</summary>
    public readonly Track[] Side = { new Track(0.6, 4.6), new Track(0.6, 4.6) };
    /// <summary>Weights of the boxes that left on the left, in front and on the right.</summary>
    public readonly int[][] Out = { new int[21], new int[21], new int[21] };
    public int Total;
    private double _scale, _wheels;
    private int _fed;

    public Scene() : base(14, 11, 1, 4) { StartInput = 9; ResetInput = 10; StopInput = 11; AutoInput = 12; }

    private void Leave(int place, Item item) { if (item != null) { Out[place][item.Kind]++; Total++; Log(item.Kind + " kg at exit " + (place + 1)); } }

    protected override void Move(double dt)
    {
        if (Main.Emit(Size, Kinds[_fed % Kinds.Length], 0.7)) { _fed++; }
        double wheels = O[6] || O[2] || O[4] ? 1.5 : 0;
        Main.Speed[0] = O[0] ? 0.6 : 0; Main.Speed[1] = O[1] ? 0.6 : 0; Main.Speed[2] = wheels; Main.Speed[3] = O[7] ? 0.6 : 0;
        Main.Move(dt);

        Item box = Main.At(3.6);
        double goal = O[2] ? -1 : O[4] ? 1 : 0;
        if (box != null && goal != _wheels) { Violate("wheels turn under a box"); }
        _wheels = Approach(_wheels, goal, 5 * dt);
        if (box != null && box.Center > 3.6 && goal != 0)
        {
            Main.Items.Remove(box);
            Side[goal < 0 ? 0 : 1].Items.Add(new Item(0.3, Size, box.Kind));
        }
        for (int n = 0; n < 2; n++)
        {
            Side[n].Speed[0] = wheels; Side[n].Speed[1] = O[3 + 2 * n] ? 0.6 : 0;
            Side[n].Move(dt);
            Leave(2 * n, Side[n].TakePast(4.0));
        }
        Leave(1, Main.TakePast(LineEnd - 0.4));

        Item weighed = Main.Items.Find(delegate(Item i) { return i.Center > EntryEnd && i.Center < ScaleEnd; });
        _scale += ((weighed == null ? 0 : weighed.Kind) - _scale) * Math.Min(1, dt / 0.15);
    }

    protected override void Sense()
    {
        I[0] = !Main.Covers(EntrySensor); I[1] = Main.Covers(ScaleSensor); I[2] = Main.Covers(ScaleExit);
        I[3] = Side[0].Covers(0.5); I[4] = !Side[0].Covers(3.2);
        I[5] = Main.Covers(WheelsEnd); I[6] = !Main.Covers(6.9);
        I[7] = Side[1].Covers(0.5); I[8] = !Side[1].Covers(3.2);
        SetVolts(0, _scale / 2);
    }
}
