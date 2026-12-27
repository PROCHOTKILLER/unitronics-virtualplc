public sealed class Scene : SceneModel
{
    public readonly Track Line = new Track(4.0);
    public bool Emit = true;

    public Scene() : base(2, 1, 0, 0) { }

    /// <summary>Takes the box that waits at the sensor.</summary>
    public void TakeBox() { lock (Sync) { Line.Items.Remove(Line.At(3.9)); } }

    protected override void Move(double dt)
    {
        if (Emit && Line.Items.Count == 0) { Line.Emit(0.6, 1, 0); Log("box at A"); }
        Line.Speed[0] = O[0] ? 0.45 : 0;
        Line.Move(dt);
        if (Line.Items.Exists(delegate(Item i) { return i.Front > 4.2; })) { Violate("the box fell off the conveyor"); }
    }

    protected override void Sense() { I[0] = !Line.Covers(3.9); }
}
