using System;

public sealed class Scene : SceneModel
{
    // The axes are modelled in volts: 10 V = 2.125 m (X), 1.25 m (Y) and 0.5 m (Z) at 1.5 m/s.
    private static readonly double[] Speed = { 7.06, 12, 30 };
    private const double PartSensor = 3.5, Size = 0.4, PalletSensor = 3.9, PalletSize = 1.2;
    public readonly Track Parts = new Track(4.0), Pallets = new Track(6.0);
    public readonly double[] Axis = new double[3];
    /// <summary>Real position of the box to pick, and of the first place on the pallet; Z is the height at which the box is reached.</summary>
    public double[] Pick = { 8.3, 5.5, 5.3 }, Place = { 3.1, 3.8, 10 }, Pitch = { 3.5, 2.9, 5 };
    public int Columns = 1, Rows = 2, OnPallet, Moved;
    public readonly System.Collections.Generic.List<int> Finished = new System.Collections.Generic.List<int>();
    public bool Carrying;
    public double Turn;
    private bool _grab;

    public Scene() : base(10, 11, 3, 4) { StartInput = 4; ResetInput = 5; StopInput = 6; EstopInput = 7; AutoInput = 8; }

    private static bool Near(double a, double b, double tolerance) { return Math.Abs(a - b) <= tolerance; }
    private Item Waiting() { return Parts.Items.Find(delegate(Item i) { return i.Front >= PartSensor && i.Front < PartSensor + 0.25; }); }
    private Item PalletHere() { return Pallets.Items.Find(delegate(Item i) { return Near(i.Front, PalletSensor + 0.05, 0.25); }); }
    private bool Reached() { return Waiting() != null && Near(Axis[0], Pick[0], 0.2) && Near(Axis[1], Pick[1], 0.2) && Near(Axis[2], Pick[2], 0.2); }

    protected override void Move(double dt)
    {
        Parts.Emit(Size, 1, 0.6);
        Pallets.Emit(PalletSize, 1, 0.8);
        bool sideways = false;
        for (int n = 0; n < 3; n++)
        {
            double before = Axis[n];
            Axis[n] = Approach(before, Volts(n), Speed[n] * dt);
            if (n < 2 && Math.Abs(Axis[n] - before) > 0.02) { sideways = true; }
        }
        // In manual mode the operator may shift the lowered gripper to teach a position.
        if (sideways && Auto && Axis[2] > 0.3) { Violate("arm travels sideways while the gripper is down"); }
        Turn = Approach(Turn, O[3] ? 1 : 0, 2.9 * dt);

        if (O[4] && !_grab && Reached())
        {
            if (O[1]) { Violate("box gripped on a moving conveyor"); }
            Parts.Items.Remove(Waiting());
            Carrying = true;
        }
        if (!O[4] && Carrying)
        {
            Carrying = false;
            int column = OnPallet % Columns, row = OnPallet / Columns % Rows, layer = OnPallet / (Columns * Rows);
            if (PalletHere() == null) { Violate("box released without a pallet"); }
            else if (!Near(Axis[0], Place[0] + column * Pitch[0], 0.1) || !Near(Axis[1], Place[1] + row * Pitch[1], 0.1) || !Near(Axis[2], Place[2] - layer * Pitch[2], 0.1))
            {
                Violate("box " + OnPallet + " released at " + Axis[0].ToString("0.00") + " / " + Axis[1].ToString("0.00") + " / " + Axis[2].ToString("0.00"));
            }
            if (O[0]) { Violate("box put onto a moving pallet"); }
            OnPallet++; Moved++;
            Log("box put down");
        }
        _grab = O[4];

        Parts.Speed[0] = O[1] ? 0.6 : 0;
        Parts.Move(dt);
        if (Parts.TakePast(3.8) != null) { Violate("box fell off the part conveyor"); }
        if (O[0] && Axis[2] > 0.3 && Axis[0] < 6) { Violate("pallet moves under the lowered gripper"); }
        Pallets.Speed[0] = O[0] ? 0.45 : 0;
        Pallets.Move(dt);
        if (Pallets.TakePast(PalletSensor + 0.05) != null)
        {
            if (!O[2]) { Violate("exit conveyor stands"); }
            Finished.Add(OnPallet);
            Log("pallet out with " + OnPallet + " boxes");
            OnPallet = 0;
        }
    }

    protected override void Sense()
    {
        I[0] = !Pallets.Covers(PalletSensor);
        I[1] = !Parts.Covers(PartSensor);
        I[2] = Carrying || Reached();
        I[3] = Turn >= 1;
        for (int n = 0; n < 3; n++) { SetVolts(n, Axis[n]); }
    }
}
