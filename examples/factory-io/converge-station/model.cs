using System;

public sealed class Scene : SceneModel
{
    // Positions in metres from the start of each path; the transfers are at 4.000-4.875, the exit conveyor behind them.
    private const double Transfer = 4.0, TransferEnd = 4.875, Entry = 3.875, Exit = 4.875, LineEnd = 8.875, Size = 0.75, Side = 1.125;
    public readonly Track First = new Track(Transfer, TransferEnd, LineEnd), Second = new Track(Transfer, TransferEnd + 1);
    public bool FeedFirst = true, FeedSecond = true;
    public int From1, From2;
    /// <summary>Way of the item that goes from transfer 2 to transfer 1, in metres.</summary>
    public double Shift;

    public Scene() : base(11, 14, 0, 1) { StartInput = 5; ResetInput = 6; StopInput = 7; EstopInput = 8; AutoInput = 9; }

    private static double Chain(bool plus, bool minus) { return (plus ? 0.45 : 0) - (minus ? 0.45 : 0); }

    protected override void Move(double dt)
    {
        if (FeedFirst) { First.Emit(Size, 1, 0.8); }
        if (FeedSecond) { Second.Emit(Size, 2, 0.8); }
        First.Speed[0] = O[0] ? 0.45 : 0; First.Speed[1] = Chain(O[1], O[2]); First.Speed[2] = O[10] ? 0.45 : 0;
        Second.Speed[0] = O[5] ? 0.45 : 0; Second.Speed[1] = Chain(O[6], O[7]);

        Item side = Second.Items.Find(delegate(Item i) { return i.Center > Transfer; });
        double left = Shift < Side / 2 ? Chain(O[9], O[8]) : Chain(O[4], O[3]);
        if (left != 0)
        {
            if (side != null)
            {
                if (side.Front - side.Length < Transfer - 0.05) { Violate("sideways while the item is still on conveyor 2"); }
                if (!First.Free(Transfer, TransferEnd)) { Violate("collision on transfer 1"); }
                Shift = Math.Max(0, Shift + left * dt);
                if (Shift >= Side) { Second.Items.Remove(side); First.Items.Add(new Item(side.Front, side.Length, side.Kind)); Shift = 0; Log("item on transfer 1"); }
            }
        }
        if (Shift > 0 && Second.Speed[1] != 0) { Violate("forward and sideways at the same time"); }
        First.Move(dt);
        Second.Move(dt);
        if (Second.Items.Exists(delegate(Item i) { return i.Front > TransferEnd + 0.15; })) { Violate("item fell off transfer 2"); }
        Item gone = First.TakePast(LineEnd - 0.1);
        if (gone != null) { if (gone.Kind == 1) { From1++; } else { From2++; } Log("item out from path " + gone.Kind); }
    }

    protected override void Sense()
    {
        I[0] = First.Covers(Entry); I[1] = Second.Covers(Entry);
        I[2] = First.Covers(4.5) || Shift > Side - 0.15; I[3] = Second.Covers(TransferEnd) && Shift < 0.5; I[4] = First.Covers(Exit + 0.02);
    }
}
