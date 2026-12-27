using System;

public sealed class Scene : SceneModel
{
    public double Level;
    public bool Fill, Discharge;

    public Scene() : base(3, 4, 0, 0) { }

    protected override void Move(double dt)
    {
        if (O[0] && O[2]) { Violate("both valves open"); }
        double area = Math.PI;
        if (O[0]) { Level += 0.25 * dt / area; }
        if (O[2]) { Level -= 0.3543 * Math.Sqrt(Math.Max(0, Level) / 3) * dt / area; }
        if (Level > 3) { Level = 3; Violate("the tank overflows"); }
        if (Level < 0) { Level = 0; }
    }

    protected override void Sense() { I[0] = Fill; I[1] = !Discharge; }
}
