public sealed class Scene : SceneModel
{
    public readonly Track Line = new Track(2.0, 6.0);
    public int Delivered;

    public Scene() : base(4, 2, 0, 0) { }

    protected override void Move(double dt)
    {
        if (Line.Emit(0.6, 1, 0.5)) { Log("box"); }
        Line.Speed[0] = O[0] ? 0.45 : 0;
        Line.Speed[1] = O[1] ? 0.45 : 0;
        Line.Move(dt);
        if (Line.Pushed) { Violate("boxes push each other"); }
        if (Line.TakePast(5.75) != null) { Delivered++; Log("unloaded"); }
    }

    protected override void Sense() { I[0] = !Line.Covers(0.5); I[1] = !Line.Covers(2.0); I[2] = !Line.Covers(5.9); }
}
