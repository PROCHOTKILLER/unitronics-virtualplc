using System;

public sealed class Scene : SceneModel
{
    // Positions on both lanes in metres from the emitters. The kind of an item is the code of the vision sensor.
    private const double EntryEnd = 2.0625, Vision = 1.75, Sensor = 2.0, PusherAt = 2.25, Passing = 2.625, LineEnd = 8.0, Size = 0.3, Stroke = 0.9;
    private static readonly int[][] Kinds = { new[] { 1, 4, 4, 1, 1, 4, 1 }, new[] { 4, 1, 4, 1, 4, 4, 1 } };
    public readonly Track[] Lanes = { new Track(EntryEnd, LineEnd), new Track(EntryEnd, LineEnd) };
    public readonly double[] Pusher = new double[2];
    /// <summary>When set, the next part on lane 1 has this code.</summary>
    public int NextKind;
    public int Blue, Green;
    private readonly int[] _fed = new int[2];
    private readonly Item[] _pushed = new Item[2];

    public Scene() : base(13, 9, 2, 2) { StartInput = 8; ResetInput = 9; StopInput = 10; EstopInput = 11; }

    /// <summary>The operator takes the parts with this code off lane 1.</summary>
    public void TakeOff(int kind) { lock (Sync) { Lanes[0].Items.RemoveAll(delegate(Item i) { return i.Kind == kind; }); } }

    protected override void Move(double dt)
    {
        for (int n = 0; n < 2; n++)
        {
            int kind = Kinds[n][_fed[n] % Kinds[n].Length];
            if (n == 0 && NextKind != 0) { kind = NextKind; }
            if (Lanes[n].Emit(Size, kind, 0.5)) { _fed[n]++; if (n == 0) { NextKind = 0; } }
            Lanes[n].Speed[0] = O[3 * n] ? 0.6 : 0;
            Lanes[n].Speed[1] = O[2 + 3 * n] ? 0.6 : 0;
        }
        for (int n = 0; n < 2; n++)
        {
            Track own = Lanes[n], other = Lanes[1 - n];
            double before = Pusher[n];
            Pusher[n] = Approach(before, O[1 + 3 * n] ? Stroke : 0, dt);
            if (Pusher[n] > 0.15 && before <= 0.15)
            {
                Item item = own.Items.Find(delegate(Item i) { return Math.Abs(i.Center - PusherAt) < 0.25; });
                if (item != null)
                {
                    Log("lane " + (n + 1) + ": part " + ((item.Center - PusherAt) * 1000).ToString("+0;-0") + " mm from the middle of the pusher");
                    if (Math.Abs(item.Center - PusherAt) > 0.12) { Violate("part not in front of the pusher"); }
                    if (own.Speed[1] != 0) { Violate("pushing on a moving conveyor"); }
                    own.Items.Remove(item);
                    _pushed[n] = item;
                }
            }
            if (_pushed[n] != null)
            {
                if (!other.Free(PusherAt - 0.2, PusherAt + 0.2)) { Violate("pushed part hits another part"); }
                if (Pusher[n] > 0.85) { other.Items.Add(_pushed[n]); _pushed[n] = null; Log("part pushed from lane " + (n + 1)); }
            }
            else if (Pusher[n] > 0.15 && !own.Free(PusherAt - 0.15, PusherAt + 0.15)) { Violate("part runs into the pusher"); }
        }
        for (int n = 0; n < 2; n++)
        {
            Lanes[n].Move(dt);
            Item gone = Lanes[n].TakePast(LineEnd - 0.5);
            if (gone == null) { continue; }
            if ((gone.Kind == 1) != (n == 0)) { Violate("part with code " + gone.Kind + " left on lane " + (n + 1)); }
            if (gone.Kind == 1) { Blue++; } else { Green++; }
        }
    }

    protected override void Sense()
    {
        for (int n = 0; n < 2; n++)
        {
            I[4 * n] = Lanes[n].Covers(Sensor);
            I[1 + 4 * n] = Pusher[n] > Stroke - 0.01; I[2 + 4 * n] = Pusher[n] < 0.01;
            I[3 + 4 * n] = Lanes[n].Covers(Passing);
            Item seen = Lanes[n].At(Vision);
            ToController[n] = seen == null ? 0 : seen.Kind;
        }
    }
}
