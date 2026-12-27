using System;

public sealed class Scene : SceneModel
{
    // Line 0 = lids, 1 = bases. The raw conveyor is 2 m long with its sensor at 1.875 m; behind it lies the entry bay of the center.
    private const double RawEnd = 2.0, RawSensor = 1.875, ExitSensor = 0.3, Size = 0.3;
    private static readonly double[] Machining = { 6, 3 };
    public readonly Track[] Raw = { new Track(RawEnd + 0.5), new Track(RawEnd + 0.5) };
    public readonly Track[] Exit = { new Track(2, 6), new Track(2, 6) };
    public readonly int[] Made = new int[2];
    /// <summary>How many times faster than in the scene the centers work.</summary>
    public double CenterSpeed = 1;
    /// <summary>When set, the next raw item of the bases line is a wrong one.</summary>
    public bool WrongNext;
    public int MostApart;
    private readonly bool[] _bay = new bool[2], _wrong = new bool[2], _on = new bool[2], _busy = new bool[2], _error = new bool[2];
    private readonly double[] _time = new double[2];

    public Scene() : base(9, 15, 0, 2) { }

    protected override void Move(double dt)
    {
        for (int n = 0; n < 2; n++)
        {
            int o = 7 * n;
            if (Raw[n].Emit(Size, n == 1 && WrongNext ? 2 : 1, 0.6) && n == 1) { WrongNext = false; }
            Raw[n].Speed[0] = O[o] ? 0.6 : 0;
            Raw[n].Move(dt);
            Item fed = Raw[n].TakePast(RawEnd - Size / 2);
            if (fed != null)
            {
                if (_bay[n] || _busy[n]) { Violate("raw material fed into an occupied center " + n); }
                _bay[n] = true;
                _wrong[n] = fed.Kind == 2;
            }
            if (O[o + 1] != (n == 0)) { Violate("wrong product selected at center " + n); }
            if (O[o + 2] && O[o + 4]) { Violate("start and stop at the same time"); }
            if (O[o + 2]) { _on[n] = true; }
            if (O[o + 4]) { _on[n] = false; }
            if (O[o + 3]) { _bay[n] = false; _busy[n] = false; _error[n] = false; _time[n] = 0; }
            if (_on[n] && _bay[n] && _wrong[n]) { _error[n] = true; }
            if (_on[n] && !_error[n] && (_bay[n] || _busy[n]))
            {
                _time[n] += dt * CenterSpeed;
                if (_time[n] > 2) { _busy[n] = true; _bay[n] = false; }
                if (_time[n] > 6 + Machining[n])
                {
                    if (!Exit[n].Free(0, 0.5)) { Violate("exit bay is occupied"); }
                    Exit[n].Items.Add(new Item(Size, Size, 1));
                    _busy[n] = false;
                    _time[n] = 0;
                    Made[n]++;
                    MostApart = Math.Max(MostApart, Math.Abs(Made[0] - Made[1]));
                    Log(n == 0 ? "lid finished" : "base finished");
                }
            }
            Exit[n].Speed[0] = O[o + 5] ? 0.6 : 0;
            Exit[n].Speed[1] = O[o + 6] ? 0.6 : 0;
            Exit[n].Move(dt);
            if (Exit[n].TakePast(5) != null && !O[14]) { Violate("the exit conveyor stands while a part arrives"); }
        }
    }

    protected override void Sense()
    {
        for (int n = 0; n < 2; n++)
        {
            I[4 * n] = !Raw[n].Covers(RawSensor);
            I[1 + 4 * n] = _busy[n];
            I[2 + 4 * n] = _error[n];
            I[3 + 4 * n] = !Exit[n].Covers(ExitSensor);
        }
    }
}
