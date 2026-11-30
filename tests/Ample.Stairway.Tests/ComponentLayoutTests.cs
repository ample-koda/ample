using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Ample.Audio.IO;
using Ample.Docs;
using Ample.Engine.Modules;
using Ample.Language;

namespace Ample.Stairway.Tests;

/// <summary>
/// The mini layout of a component in Properties (plan/native-studio-gaps.md F5, spec components-ui):
/// the component of the block, the widgets, and the values written as a component writes them.
/// </summary>
public sealed class ComponentLayoutTests : IDisposable
{
    // the component of the web spec components-ui ("a ui block")
    private const string Laid = "/** Laid out. */\n#[DisplayName(\"Laid out\")]\ncomponent koda.notes.laidOut version 1.0.0 current {\n  id \"demo.koda.notes.laid-out\"\n"
        + "  input source: Notes\n  #[MinValue(0%), MaxValue(100%)]\n  property amount: Percent = 30%\n  #[MinValue(-24dB), MaxValue(6dB)]\n  property level: Gain = -3dB\n"
        + "  #[MinValue(1), MaxValue(16)]\n  property copies: Int = 3\n  property tone: Percent = 50%\n  property depth: Percent = 10%\n  property flip: Bool = false\n"
        + "  #[Options(\"soft\", \"hard\")]\n  property shape: String = \"soft\"\n  property label: String = \"x\"\n  output notes: Notes\n  ui {\n    row {\n      knob amount size l\n"
        + "      slider level\n    }\n    group \"Voice\" {\n      toggle flip\n      choice shape\n      xy x=tone y=depth\n    }\n    knob copies\n"
        + "    card { knob amount size s  toggle flip }\n  }\n  process {\n    for i in 0..copies {\n      emit source |> shift(i * 1bar)\n    }\n  }\n}\n";

    private const string Song = "composition \"laid\" { ample 1  tempo 100  master-seed 1 }\nimport \"components/laid-out.amplec\"\nmidi-clip melody at 1 for 1 {\n"
        + "  notes 1:0:1:60:100\n}\nkoda.notes.laidOut laid at 2 for 3 {\n  from melody.notes -> source\n}\n";

    private static readonly string[] LaidOutNames = ["amount", "copies", "depth", "flip", "level", "shape", "tone"];

    private readonly string root = Path.Combine(Path.GetTempPath(), "ample-cui-" + Guid.NewGuid().ToString("N")[..8]);

    public ComponentLayoutTests()
    {
        Directory.CreateDirectory(Path.Combine(root, "components"));
        File.WriteAllText(Path.Combine(root, "components", "laid-out.amplec"), Laid);
        File.WriteAllText(Path.Combine(root, "song.amplet"), Song);
    }

    public void Dispose()
    {
        try { Directory.Delete(root, recursive: true); }
        catch (IOException) { /* left for the next clean-up */ }
    }

    [Fact]
    public void The_layout_of_the_block_names_its_properties_and_the_rest_keep_their_rows()
    {
        (ComponentDefinition definition, IReadOnlyList<ComponentUiNode> panel) = Load();
        Assert.True(ComponentLayout.UsesLayout(panel));
        Assert.Equal(LaidOutNames, ComponentLayout.PropertiesIn(panel).Order(StringComparer.Ordinal));
        var level = ComponentLayout.RangeOf(definition.Properties.Single(p => p.Name == "level"));
        Assert.Equal((-24.0, 6.0), (level.Min, level.Max));
        var tone = ComponentLayout.RangeOf(definition.Properties.Single(p => p.Name == "tone"));
        Assert.Equal((0.0, 100.0, 0), (tone.Min, tone.Max, tone.Decimals));   // a Percent without attributes
        Assert.Equal("70%", ComponentLayout.NumberText(70, "%"));
        Assert.Equal("-3.5dB", ComponentLayout.NumberText(-3.5, "dB"));
        Assert.Equal("\"0:0 0.5:1 1:0\"", ComponentLayout.CurveText(ComponentLayout.CurvePoints("\"0:0 0.5:1 1:0\"")));
        Assert.Equal(2, ComponentLayout.CurvePoints("nonsense").Count);
    }

    [Fact]
    public void A_toggle_a_choice_a_knob_and_an_xy_pad_write_the_way_the_song_writes_them()
    {
        (ComponentDefinition definition, IReadOnlyList<ComponentUiNode> panel) = Load();
        RunSta(() =>
        {
            List<IReadOnlyList<(string Name, string Value)>> writes = [];
            FrameworkElement built = ComponentLayout.Build(definition, panel, new Dictionary<string, string>(), writes.Add);
            Assert.Equal("Voice", Find<TextBlock>(built).First(t => t.FontWeight == FontWeights.SemiBold).Text);

            ToggleButton flip = Find<ToggleButton>(built).Single();
            ((IToggleProvider)UIElementAutomationPeer.CreatePeerForElement(flip).GetPattern(PatternInterface.Toggle)).Toggle();
            flip.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal([("flip", "true")], writes[^1]);

            ComboBox shape = Find<ComboBox>(built).Single();
            shape.SelectedItem = "hard";
            Assert.Equal([("shape", "\"hard\"")], writes[^1]);

            Knob amount = Find<Knob>(built).First(k => k.Label == "amount");
            amount.SetAndCommit(45);
            Assert.Equal([("amount", "45%")], writes[^1]);

            PlotHandle point = Find<EffectPlot>(built).Single().Handles.Single();
            point.Nudge(20, 5);
            point.Commit();
            Assert.Equal([("tone", "70%"), ("depth", "15%")], writes[^1]);   // both axes in one change
        });
    }

    private (ComponentDefinition Definition, IReadOnlyList<ComponentUiNode> Panel) Load()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        SpecData spec = SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
        using ModuleService modules = ModuleService.WithUserLibrary(root, new SystemClock());
        (IReadOnlyList<ComponentDefinition> components, _) = modules.ComponentsForEditors(Song, spec);
        AmpleDocument doc = Parser.Parse(Song, spec, new ParseOptions { Components = components });
        BlockNode laid = doc.Blocks.Single(b => b.Name == "laid");
        TemplateSpec template = ComponentTemplates.For(doc, laid, doc.Spec ?? spec)!;
        ComponentDefinition definition = ComponentLayout.DefinitionOf(doc, laid, template)!;
        Assert.NotNull(definition);
        return (definition, ComponentUiReader.Effective(definition).Panel);
    }

    private static IEnumerable<T> Find<T>(DependencyObject root)
        where T : DependencyObject
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject d) continue;
            if (d is T t) yield return t;
            foreach (T inner in Find<T>(d)) yield return inner;
        }
    }

    private static void RunSta(Action body)
    {
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try { body(); }
            catch (Exception exception) { failure = exception; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }
}
