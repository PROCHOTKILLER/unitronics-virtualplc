using System;

public sealed class Scene : SceneModel
{
    // Positions in metres from the start of the entry conveyor; the transfer is at 4.0-5.0. Kind 1 = low box, 2 = high box.
    private const double Transfer = 4.0, TransferEnd = 5.0, Curtain = 3.875, LoadedAt = 5.0, Size = 0.8, Half = 0.4;
    private static readonly int[] Kinds = { 1, 2, 2, 1, 2, 1 };
    public readonly Track Entry = new Track(Transfer, TransferEnd + 0.5);
    /// <summary>Exit lanes: 0 = left, 1 = right; positions are distances from the middle of the transfer.</summary>
    public readonly Track[] Exit = { new Track(0.6, 5), new Track(0.6, 5) };
    public readonly int[][] Out = { new int[3], new int[3] };
    public int Total;
    private double _shift;
    private int _fed;

    public Scene() : base(14, 10, 0, 1) { StartInput = 8; ResetInput = 9; StopInput = 10; EstopInput = 11; AutoInput = 12; }

    protected override void Move(double dt)
    {
        if (Entry.Emit(Size, Kinds[_fed % Kinds.Length], 0.7)) { _fed++; }
        double rollers = (O[1] ? 0.45 : 0) - (O[2] ? 0.45 : 0), chain = (O[4] ? 0.45 : 0) - (O[3] ? 0.45 : 0);
        Entry.Speed[0] = O[0] ? 0.45 : 0;
        Entry.Speed[1] = rollers;
        Item box = Entry.Items.Find(delegate(Item i) { return i.Center > Transfer; });
        if (box == null) { _shift = 0; }
        else if (chain != 0)
        {
            if (box.Front - box.Length < Transfer - 0.03) { Violate("sideways while the pallet is still on the entry conveyor"); }
            if (rollers != 0) { Violate("rollers and chains at the same time"); }
            _shift += chain * dt;
            if (Math.Abs(_shift) > 0.3)
            {
                int side = _shift < 0 ? 0 : 1;
                Entry.Items.Remove(box);
                Exit[side].Items.Add(new Item(0.3 + Half, Size, box.Kind));
                _shift = 0;
            }
        }
        for (int side = 0; side < 2; side++)
        {
            Exit[side].Speed[0] = O[3 + side] ? 0.45 : 0;
            Exit[side].Speed[1] = O[5 + side] ? 0.45 : 0;
            Exit[side].Move(dt);
            Item gone = Exit[side].TakePast(4.0);
            if (gone != null) { Out[side][gone.Kind]++; Total++; Log((gone.Kind == 1 ? "low" : "high") + " box at exit " + (side == 0 ? "left" : "right")); }
        }
        Entry.Move(dt);
        if (Entry.Items.Exists(delegate(Item i) { return i.Front > TransferEnd + 0.2; })) { Violate("pallet ran over the transfer"); }
    }

    protected override void Sense()
    {
        Item seen = Entry.At(Curtain);
        bool box = seen != null && Curtain < seen.Front - 0.1 && Curtain > seen.Front - seen.Length + 0.1;
        I[0] = box && seen.Kind == 2; I[1] = box; I[2] = seen != null;
        I[3] = Entry.Covers(LoadedAt) && Math.Abs(_shift) < 0.2;
        for (int side = 0; side < 2; side++) { I[4 + 2 * side] = !Exit[side].Covers(0.5) && Math.Abs(_shift) < 0.1; I[5 + 2 * side] = !Exit[side].Covers(3.25); }
    }
}
