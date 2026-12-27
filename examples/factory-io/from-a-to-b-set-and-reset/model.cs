public sealed class Scene : SceneModel
{
    public readonly Track Line = new Track(4.0);

    public Scene() : base(3, 1, 0, 0) { }

    /// <summary>Takes the box that waits at sensor B.</summary>
    public void TakeBox() { lock (Sync) { Line.Items.Remove(Line.At(3.9)); } }
    public bool PutBox() { lock (Sync) { return Line.Emit(0.6, 1, 0); } }

    protected override void Move(double dt)
    {
        Line.Speed[0] = O[0] ? 0.45 : 0;
        Line.Move(dt);
        if (Line.Items.Exists(delegate(Item i) { return i.Front > 4.2; })) { Violate("the box fell off the conveyor"); }
    }

    protected override void Sense() { I[0] = !Line.Covers(0.3); I[1] = !Line.Covers(3.9); }
}
