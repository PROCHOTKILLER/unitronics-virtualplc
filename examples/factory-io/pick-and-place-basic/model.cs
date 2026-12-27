using System;

public sealed class Scene : SceneModel
{
    // Entry conveyor: sensor at 3.25 m; exit conveyor: the item is put down with its centre at 0.75 m, under the sensor.
    private const double Sensor = 3.25, PlaceAt = 0.75, LineEnd = 4.0, Size = 0.3, StrokeX = 1.125, StrokeZ = 0.625, Contact = 0.5;
    public readonly Track Entry = new Track(LineEnd), Exit = new Track(LineEnd);
    public double X, Z;
    public bool Carrying;
    public int Finished;
    private double _lastX, _lastZ;
    private bool _grab, _movingX, _movingZ;

    public Scene() : base(11, 8, 0, 1) { StartInput = 5; ResetInput = 6; StopInput = 7; EstopInput = 8; AutoInput = 9; }

    private Item Under() { return X < 0.01 ? Entry.Items.Find(delegate(Item i) { return Math.Abs(i.Center - (Sensor - Size / 2)) < 0.08; }) : null; }

    protected override void Move(double dt)
    {
        Entry.Emit(Size, 1, 0.6);
        Entry.Speed[0] = O[0] ? 0.6 : 0;
        Exit.Speed[0] = O[1] ? 0.6 : 0;
        X = Approach(X, O[2] ? StrokeX : 0, 2 * dt);
        Item item = Under();
        bool placeTaken = X > StrokeX - 0.01 && !Exit.Free(PlaceAt - 0.15, PlaceAt + 0.15);
        double limit = item != null || Carrying || placeTaken ? Contact : StrokeZ;
        Z = Math.Min(Approach(Z, O[3] ? StrokeZ : 0, 2 * dt), limit);
        _movingX = Math.Abs(X - _lastX) > 1e-6; _movingZ = Math.Abs(Z - _lastZ) > 1e-6;
        _lastX = X; _lastZ = Z;
        if (_movingX && Z > 0.05) { Violate("arm travels sideways while it is down"); }

        if (O[4] && !_grab && item != null && Z > Contact - 0.03)
        {
            if (Entry.Speed[0] != 0) { Violate("item gripped on a moving conveyor"); }
            Entry.Items.Remove(item);
            Carrying = true;
        }
        if (!O[4] && Carrying)
        {
            Carrying = false;
            if (X > StrokeX - 0.01 && Z > Contact - 0.03 && !placeTaken)
            {
                if (Exit.Speed[0] != 0) { Violate("item put down on a moving conveyor"); }
                Exit.Items.Add(new Item(PlaceAt + Size / 2, Size, 1));
                Log("item put down");
            }
            else { Violate("item dropped or put onto another one"); }
        }
        _grab = O[4];
        Entry.Move(dt);
        Exit.Move(dt);
        if (Entry.TakePast(LineEnd - 0.2) != null) { Violate("item left the entry conveyor"); }
        if (Exit.TakePast(LineEnd - 0.5) != null) { Finished++; }
    }

    protected override void Sense()
    {
        I[0] = Entry.Covers(Sensor); I[1] = Exit.Covers(PlaceAt);
        I[2] = _movingX; I[3] = _movingZ; I[4] = Carrying || (Under() != null && Z > Contact - 0.04);
    }
}
