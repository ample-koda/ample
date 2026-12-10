namespace Ample.Serendipity;

/// <summary>Where a stroke of the draw list goes.</summary>
public enum DrawLayer : byte
{
    /// <summary>Into the feedback canvas (it takes part in the trails) and again sharp on top: what every built-in scene does.</summary>
    Both = 0,

    /// <summary>Into the feedback canvas only (it leaves ghost copies and has no sharp copy).</summary>
    Canvas = 1,

    /// <summary>On top only, sharp, with no trail.</summary>
    Overlay = 2,
}

/// <summary>How a stroke is mixed into what is there.</summary>
public enum DrawBlend : byte
{
    /// <summary>Light is added and saturates (the look of every built-in scene).</summary>
    Additive = 0,

    /// <summary>The colour is laid over what is there, as much as the opacity says (in the canvas; on top it is a normal stroke as always).</summary>
    Normal = 1,
}

/// <summary>
/// The list of strokes that a scene fills each frame: a reused buffer of structs (the same <see cref="VisualiserEngine.MarkCount"/> slots for every scene, so any two
/// scenes can morph). It wraps an array, so making one costs nothing.
/// </summary>
/// <param name="Marks">The buffer.</param>
public readonly record struct DrawList(Mark[] Marks)
{
    /// <summary>Gets the number of slots.</summary>
    public int Count => Marks.Length;
}

/// <summary>What a scene may read of the stage in a frame: the signals, the stems, the look-ahead and the clock. It only reads; a scene never changes the stage.</summary>
public readonly struct SceneFrame
{
    private readonly VisualiserEngine? engine;

    /// <summary>Initializes a new instance of the <see cref="SceneFrame"/> struct.</summary>
    /// <param name="engine">The stage.</param>
    public SceneFrame(VisualiserEngine engine) => this.engine = engine;

    /// <summary>Gets a frame with no stage behind it (the recipes of the built-in scenes do not need one).</summary>
    public static SceneFrame None => default;

    /// <summary>Gets the stage (null in <see cref="None"/>).</summary>
    public VisualiserEngine? Engine => engine;

    /// <summary>Gets the signals of the frame (kick, snare, energy, build-up ...; zeros without a stage).</summary>
    public FeedbackSignals Signals => engine?.Signals ?? default;

    /// <summary>Gets the seconds since the last frame.</summary>
    public double Dt => engine?.Dt ?? 0;

    /// <summary>Gets the seconds on the clock of the window.</summary>
    public double Time => engine?.Wall ?? 0;
}

/// <summary>What a scene says about how the picture behaves: always the recipe, and when it wants it, the warp and the composite themselves.</summary>
public struct SceneLook
{
    /// <summary>The recipe (zoom, turn, decay, colour, mirror, echo, bloom ...).</summary>
    public FeedbackRecipe Recipe;

    /// <summary>The warp of this frame, used when <see cref="HasWarp"/> is set; otherwise it is worked out from the recipe and the signals.</summary>
    public WarpParams Warp;

    /// <summary>The composite of this frame, used when <see cref="HasComposite"/> is set.</summary>
    public CompositeParams Composite;

    /// <summary>Gets or sets a value indicating whether <see cref="Warp"/> is given.</summary>
    public bool HasWarp;

    /// <summary>Gets or sets a value indicating whether <see cref="Composite"/> is given.</summary>
    public bool HasComposite;

    /// <summary>The per-point motion of the warp grid, or null for none.</summary>
    public IWarpVertexFunction? Vertex;
}

/// <summary>A function on the points of the warp grid: where a point of the new picture takes its colour from, changed per point.</summary>
public interface IWarpVertexFunction
{
    /// <summary>Changes the motion of one grid point. Called for every point of the grid in each frame, so it must not allocate.</summary>
    /// <param name="x">The x of the point, in half short sides from the centre.</param>
    /// <param name="y">The y.</param>
    /// <param name="radius">The distance from the centre.</param>
    /// <param name="angle">The angle from the centre, in radians.</param>
    /// <param name="dx">An extra move in x (start 0).</param>
    /// <param name="dy">An extra move in y (start 0).</param>
    /// <param name="zoom">An extra zoom about the centre (start 1).</param>
    /// <param name="rotation">An extra turn about the centre, in radians (start 0).</param>
    void Apply(float x, float y, float radius, float angle, ref float dx, ref float dy, ref float zoom, ref float rotation);
}

/// <summary>
/// A scene: it gives a look (the recipe), fills the draw list, and may give a vertex function. The engine keeps the canvas, the warp, the composite, the morph, the quality,
/// the full screen and the text. Nothing here loads code from outside: the registry holds the built-in scenes.
/// </summary>
public interface IVisualiserScene
{
    /// <summary>Gets the name of the scene.</summary>
    string Name { get; }

    /// <summary>Gives the look of the scene in a frame.</summary>
    /// <param name="frame">The read-only frame.</param>
    /// <param name="look">The look to fill (it holds the defaults of a scene with no feedback).</param>
    void Look(in SceneFrame frame, ref SceneLook look);

    /// <summary>Fills the draw list for a frame (the list is cleared before the call and reused).</summary>
    /// <param name="frame">The read-only frame.</param>
    /// <param name="list">The strokes.</param>
    void Draw(in SceneFrame frame, DrawList list);
}

/// <summary>The scenes the visualiser knows, in order. The built-in ones are in it from the start; nothing is loaded from outside.</summary>
public static class SceneRegistry
{
    private static readonly List<IVisualiserScene> Scenes = MakeBuiltIn();

    /// <summary>Gets the number of scenes.</summary>
    public static int Count => Scenes.Count;

    /// <summary>Gets a scene by its number (any number, it wraps around).</summary>
    /// <param name="index">The number.</param>
    /// <returns>The scene.</returns>
    public static IVisualiserScene Get(int index) => Scenes[((index % Scenes.Count) + Scenes.Count) % Scenes.Count];

    /// <summary>Adds a scene after the others (for the later steps; the window does not offer it yet).</summary>
    /// <param name="scene">The scene.</param>
    /// <returns>Its number.</returns>
    internal static int Register(IVisualiserScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        Scenes.Add(scene);
        return Scenes.Count - 1;
    }

    private static List<IVisualiserScene> MakeBuiltIn()
    {
        List<IVisualiserScene> list = [];
        for (int i = 0; i < VisualiserScenes.Names.Length; i++) list.Add(new BuiltInScene(i));
        return list;
    }

    private sealed class BuiltInScene(int index) : IVisualiserScene
    {
        public string Name => VisualiserScenes.Names[index];

        public void Look(in SceneFrame frame, ref SceneLook look) => look.Recipe = VisualiserScenes.BuiltInRecipe(index);

        public void Draw(in SceneFrame frame, DrawList list) => VisualiserScenes.FillBuiltIn(index, frame.Engine!, list.Marks);
    }
}
