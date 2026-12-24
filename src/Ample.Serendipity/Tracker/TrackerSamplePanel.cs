using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Ample.Audio.Engine;
using Ample.Engine.Tracker;
using Ample.Tracker;
using Ample.Tracker.Foundations;
using Microsoft.Win32;

namespace Ample.Serendipity.Tracker;

/// <summary>A sample: its wave with the loops, its values, where it comes from, and the operators of an FM sound.</summary>
public sealed class TrackerSamplePanel : TrackerPanel
{
    private readonly ComboBox which;
    private readonly TextBlock facts;
    private readonly TrackerSampleWave wave = new();
    private readonly TextBlock selected;
    private readonly WrapPanel looks;
    private readonly System.Windows.Controls.Primitives.ToggleButton draw;
    private readonly Dictionary<string, TrackerFieldBox> loops = new(StringComparer.Ordinal);
    private readonly StackPanel loopArea = new();
    private readonly TrackerFieldPanel fields;
    private readonly OplPatchPanel opl;
    private int loopsOf = -1;

    /// <summary>Initializes a new instance of the <see cref="TrackerSamplePanel"/> class.</summary>
    /// <param name="view">The workspace.</param>
    public TrackerSamplePanel(TrackerView view)
        : base(view)
    {
        which = Choice("Sample", number =>
        {
            Controller.Sample = number;
            if (Module?.ByInstruments == false) Controller.Set(g => g with { Instrument = number });
            Refresh();
        });
        Bar(
            TrackerView.Tool("Load…", "Load a sample", "A sound file of this computer in this number", () => _ = LoadAsync(null)),
            TrackerView.Tool("From a pack…", "Load from a pack", "A sound of the installed audio packs", () => _ = FromPackAsync()),
            TrackerView.Tool("From the song…", "Sample from the song", "The sound of a block, or of the whole song, in some bars", () => _ = View.SampleFromSongAsync()),
            TrackerView.Tool("Record…", "Record a sample", "With the microphone, in this number", () => _ = RecordAsync()),
            TrackerView.Tool("New FM sound", "New FM sound", "A sound of two waves that is made while it plays, behind the last sample", () => _ = NewFmAsync()),
            TrackerView.Tool("Save…", "Save the sample", "Writes the sample to a WAV file", () => _ = SaveAsync()),
            More("Sample", "Sound"));
        facts = Line();
        Children.Add(wave);
        draw = TrackerView.Toggle("Draw", "Draw in the wave", "A drag writes the wave instead of selecting", on => wave.Drawing = on);
        looks = Bar(
            draw,
            TrackerView.Tool("-", "Zoom out", "Zoom out", () => wave.Zoom(1 / 0.7)),
            TrackerView.Tool("+", "Zoom in", "Zoom in", () => wave.Zoom(0.7)),
            TrackerView.Tool("All", "Show all", "The whole sample", () => wave.Look(false)),
            TrackerView.Tool("Loop", "Show the loop", "The loop from near", () => wave.Look(true)),
            Command("Crop", "crop"), Command("Reverse", "reverse-sample"), Command("Normalize", "normalize-sample"), Command("Fade…", "fade"), Command("Silence", "silence"));
        selected = Line();
        wave.Selected += ShowSelected;
        wave.Looped += (sustain, start, end) => _ = SetLoopAsync(Number, sustain, start, end, null, null);
        wave.Drew += (at, values) =>
        {
            // what the hand makes is as long as it is; the text of one command stays small
            if (values.Count > 1 << 20) view.Controller.Do((g, _) => new TrackerGridStep(g, null, "That is too much to draw at once: zoom in first."));
            else if (View.Allowed()) _ = Controller.Run(new TrackerEditCommand.Draw(Number, at, [.. values]), "Drew in the wave");
        };
        Children.Add(loopArea);
        fields = new TrackerFieldPanel(Controller, "sample");
        Children.Add(fields);
        opl = new OplPatchPanel(new OplPanelActions((field, value, words) => OplValues(Number, [(field, value)], words), ConnectOpl, ReplaceOpl, Grows: false));
        Children.Add(opl);
    }

    private int Number => Controller.Sample;

    /// <inheritdoc/>
    public override void Refresh()
    {
        if (Module is not { } module) return;
        Fill(which, [.. module.Samples.Select((x, i) => (i + 1, x.Name))], Number);
        TrackerSample? s = Number >= 1 && Number <= module.Samples.Length ? module.Samples[Number - 1] : null;
        bool sound = s is { Opl: null };
        facts.Text = s is null ? "This module has no samples yet. Load one." : Facts(s);
        wave.Visibility = looks.Visibility = selected.Visibility = loopArea.Visibility = sound ? Visibility.Visible : Visibility.Collapsed;
        wave.Show(sound ? s : null);
        ShowSelected();
        ShowLoops(sound ? s : null);
        fields.Show(s is null ? -1 : Number);
        int number = Number;
        opl.Show(s?.Opl, Controller.Editable, new OplLearn(
            TrackerCells.Number(number), field => Controller.Host.LearnOf($"sample {number} {field}"), Controller.Host.Refused, (field, value, words) => OplValues(number, [(field, value)], words)));
    }

    /// <summary>The selected part as the values that a sound command begins with; the whole sample when nothing is selected.</summary>
    /// <returns>The values.</returns>
    internal IReadOnlyDictionary<string, string> RangeValues()
    {
        (int from, int to) = wave.Range;
        if (to <= from) (from, to) = (0, Module is { } m && Number >= 1 && Number <= m.Samples.Length ? Math.Max(1, m.Samples[Number - 1].Frames) : 1);
        return new Dictionary<string, string>(StringComparer.Ordinal) { ["from"] = TrackerCells.Number(from), ["to"] = TrackerCells.Number(to) };
    }

    /// <summary>Puts a file of the project or of this computer in the sample that is chosen, or behind the last one when it holds a sound already and the person wants that.</summary>
    /// <param name="file">The file, or null to ask.</param>
    /// <returns>Whether it is there.</returns>
    internal async Task<bool> LoadAsync(string? file)
    {
        if (!View.Allowed() || Module is not { } module) return false;
        int number = Number;
        bool full = number >= 1 && number <= module.Samples.Length && (module.Samples[number - 1].Frames > 0 || module.Samples[number - 1].Opl is not null);
        string? path = file is null ? await View.BrowseSampleAsync() : await View.TakeAsync(file);
        if (path is null) return false;
        int answer = !full ? 1 : View.Ask("Load a sample", $"Sample {TrackerCells.Number(number)} has a sound.", ["Replace it", "As a new sample", "Cancel"]);
        TrackerEditCommand? command = (full, answer) switch
        {
            (true, 0) => new TrackerEditCommand.SampleReplace(number, path),
            (true, 1) => new TrackerEditCommand.SampleAdd(path, FileKinds.SafeStem(Path.GetFileNameWithoutExtension(path))),
            (false, _) => new TrackerEditCommand.SampleAdd(path, FileKinds.SafeStem(Path.GetFileNameWithoutExtension(path)), number >= 1 && number <= module.Samples.Length ? number : null),
            _ => null,
        };
        if (command is null || !await Controller.Run(command, "Loaded a sample")) return false;
        if (command is TrackerEditCommand.SampleAdd { At: null } && Module is { } now) Controller.Sample = now.Samples.Length;
        Refresh();
        return true;
    }

    /// <summary>Puts a plain FM sound behind the last sample; the dials then make it another one.</summary>
    /// <returns>Whether it is there.</returns>
    internal async Task<bool> NewFmAsync()
    {
        if (!View.Allowed() || Module is not { } module) return false;
        int number = module.Samples.Length + 1;
        if (!await Controller.Run(new TrackerEditCommand.OplSet(number, "feedback", "0"), "Made an FM sound")) return false;
        Controller.Sample = number;
        Refresh();
        return true;
    }

    private static string Facts(TrackerSample s)
    {
        if (s.Opl is not null) return "An FM sound: two waves, one bends the other. The dials below make it.";
        if (s.Missing) return $"The file of this sample is not there: {s.ExternalPath}. Load one, or pick the file in Compatibility.";
        string sides = s.Channels == 2 ? "stereo" : "mono", bits = s.Encoding == default ? "8 bits" : "16 bits";
        return s.Frames == 0 ? "Empty. Load a sound." : string.Create(
            CultureInfo.InvariantCulture,
                $"{s.Frames} frames, {s.Frames / (double)Math.Max(1, s.C5Rate):0.###} s at C-5, {bits}, {sides}{(s.TextPath.Length > 0 ? ". File: " + s.TextPath : string.Empty)}");
    }

    private void ShowSelected()
    {
        (int from, int to) = wave.Range;
        selected.Text = to > from ? string.Create(CultureInfo.InvariantCulture, $"Selected: {from} to {to} ({to - from} frames)")
            : "Drag to select a part; without one a command takes the whole sample.";
    }

    // the loops as numbers, next to the handles in the wave
    private void ShowLoops(TrackerSample? s)
    {
        if (s is null) return;
        if (loopsOf != Number)
        {
            loopsOf = Number;
            loopArea.Children.Clear();
            loops.Clear();
            foreach (bool sustain in new[] { false, true }) LoopRow(Number, sustain);
        }

        foreach (bool sustain in new[] { false, true })
        {
            string p = sustain ? "sustain-" : "loop-";
            TrackerLoop? l = sustain ? s.Sustain : s.Loop;
            loops[p + "kind"].Show(l is null ? "off" : l.Value.Kind == LoopKind.PingPong ? "forth and back" : "forward");
            loops[p + "start"].Show(TrackerCells.Number(l?.Start ?? 0));
            loops[p + "end"].Show(TrackerCells.Number(l?.End ?? 0));
            loops[p + "start"].IsEnabled = loops[p + "end"].IsEnabled = l is not null && Controller.Editable;
            loops[p + "kind"].IsEnabled = Controller.Editable && s.Frames > 1;
        }
    }

    private void LoopRow(int number, bool sustain)
    {
        string p = sustain ? "sustain-" : "loop-", title = sustain ? "Loop while the key is down" : "Loop";
        Grid row = new() { Margin = new Thickness(0, 0, 0, 6) };
        for (int i = 0; i < 3; i++) row.ColumnDefinitions.Add(new ColumnDefinition());
        void Put(string name, TrackerField field, string label, int column, Action<string> write)
        {
            TrackerFieldBox box = new(field, label, field.Default, write) { Margin = new Thickness(0, 0, 4, 0) };
            loops[p + name] = box;
            StackPanel part = new();
            part.Children.Add(new TextBlock { Text = column == 0 ? title : field.Title, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = title });
            part.Children.Add(box);
            Grid.SetColumn(part, column);
            row.Children.Add(part);
        }

        Put("kind", new TrackerField("kind", title, "choice", Default: "off", Choices: "off,forward,forth and back"), title, 0, text => _ = SetLoopAsync(number, sustain, null, null, text, null));
        Put("start", new TrackerField("start", "First frame", "int", 0, int.MaxValue, "0"), title + " start", 1, text => _ = SetLoopAsync(number, sustain, int.Parse(text,
            CultureInfo.InvariantCulture), null, null, "start"));
        Put("end", new TrackerField("end", "Behind the last", "int", 0, int.MaxValue, "0"), title + " end", 2, text => _ = SetLoopAsync(number, sustain, null, int.Parse(text,
            CultureInfo.InvariantCulture), null, "end"));
        loopArea.Children.Add(row);
    }

    private async Task SetLoopAsync(int number, bool sustain, int? start, int? end, string? kind, string? typed)
    {
        bool done = false;
        if (View.Allowed())
        {
            done = await Controller.Run(
                (_, module) =>
                {
                    if (number > module.Samples.Length) return (null, null);
                    TrackerSample s = module.Samples[number - 1];
                    TrackerLoop now = (sustain ? s.Sustain : s.Loop) ?? new TrackerLoop(0, s.Frames);
                    if (kind == "off") return (new TrackerEditCommand.LoopSet(number, 0, 0, Sustain: sustain), null);
                    int a = start ?? now.Start, b = end ?? now.End;
                    if (typed is not null && (a >= b || b > s.Frames)) return (null, $"A loop goes from a first frame to a later one, at most {TrackerCells.Number(s.Frames)}.");
                    bool both = kind is null ? now.Kind == LoopKind.PingPong : kind == "forth and back";
                    return (new TrackerEditCommand.LoopSet(number, a, b, both, sustain, now.OneShotFirst && !sustain), null);
                },
                sustain ? "Set the loop while the key is down" : "Set the loop");
        }

        // a refusal: the boxes show the module again
        if (!done && number == Number) Refresh();
    }

    // the values of an FM sound that are not the ones it has, as one change
    private Task<bool> OplValues(int number, IEnumerable<(string Field, int Value)> values, string words)
    {
        if (!View.Allowed() || Module is not { } module || number < 1 || number > module.Samples.Length || module.Samples[number - 1].Opl is not { } now) return Task.FromResult(false);
        TrackerEditCommand[] commands =
        [
            .. values.Where(x => now.Get(x.Field) != x.Value).Select(x => new TrackerEditCommand.OplSet(number, x.Field, TrackerCells.Number(x.Value))),
        ];
        return commands.Length == 0 ? Task.FromResult(true) : Controller.RunAll(commands, words);
    }

    private Task<bool> ConnectOpl(string word)
    {
        (bool four, int first, int second) = OplPresets.BitsOf(word);
        return OplValues(Number, four ? [("additive", first), ("additive2", second)] : [("additive", first)], "connection");
    }

    private Task<bool> ReplaceOpl(OplPatch patch, string words) =>
        OplValues(Number, OplPatch.Fields.Where(f => patch.FourOperators || !SecondPair(f.Name)).Select(f => (f.Name, patch.Get(f.Name))), words);

    private static bool SecondPair(string field) =>
        field is "feedback2" or "additive2" || field.StartsWith("modulator2-", StringComparison.Ordinal) || field.StartsWith("carrier2-", StringComparison.Ordinal);

    private async Task FromPackAsync()
    {
        if (!View.Allowed()) return;
        string root = Controller.Host.ProjectRoot;
        IReadOnlyList<string> packs = await Task.Run(() => SampleLibrary.PackFiles(root));
        if (packs.Count == 0)
        {
            View.Ask("From a pack", "There are no audio packs on this computer. The Samples window installs them.", ["OK"]);
            return;
        }

        if (TrackerPickWindow.Ask(Window.GetWindow(View), "A sound of a pack", packs) is not { } chosen) return;
        string folder = Controller.Host.SampleFolder(), name = FileKinds.SafeStem(chosen[(chosen.LastIndexOf('/') + 1)..]) + ".wav";
        try
        {
            string? path = await Task.Run(() => SampleLibrary.Read(root, chosen) is { } bytes ? TrackerNewFiles.Put(root, folder, name, bytes) : null);
            if (path is not null) await LoadAsync(Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar)));
        }
        catch (IOException ex)
        {
            View.Ask("From a pack", ex.Message, ["OK"]);
        }
    }

    /// <summary>Gets or sets what records instead of the window: from the project folder and a folder in it to the path of the recording in the project, or null. For tests.</summary>
    internal Func<string, string, string?>? Recorder { get; set; }

    /// <summary>Records with the microphone into the folder of the samples and takes the recording as a sample. Without a recording nothing is written.</summary>
    /// <returns>Whether it is there.</returns>
    internal async Task<bool> RecordAsync()
    {
        if (!View.Allowed()) return false;
        string root = Controller.Host.ProjectRoot, folder = Controller.Host.SampleFolder();
        try
        {
            Directory.CreateDirectory(Ample.Audio.IO.ProjectPath.Resolve(new Ample.Audio.IO.PhysicalFileSystem(), root, folder));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Ample.Core.Abstractions.AmpleException)
        {
            View.Ask("Record a sample", ex.Message, ["OK"]);
            return false;
        }

        string? saved = Recorder is { } other ? other(root, folder) : WithTheWindow(root, folder);
        return saved is not null && await LoadAsync(Path.IsPathRooted(saved) ? saved : ProjectPathRules.Resolve(root, saved));
    }

    // the window says itself when there is no microphone
    private string? WithTheWindow(string root, string folder)
    {
        RecorderWindow window = new(root, folder) { Owner = Window.GetWindow(View) };
        window.ShowDialog();
        return window.Saved;
    }

    private async Task SaveAsync()
    {
        if (Module is not { } module || Number < 1 || Number > module.Samples.Length) return;
        TrackerSample s = module.Samples[Number - 1];
        if (s.Frames == 0)
        {
            View.Ask("Save the sample", s.Opl is null ? "There is no sound in it." : "An FM sound is made while it plays; it has no wave.", ["OK"]);
            return;
        }

        SaveFileDialog dialog = new() { Title = "Save the sample", Filter = "WAV|*.wav", FileName = FileKinds.SafeStem(s.Name.Length > 0 ? s.Name : "sample") + ".wav" };
        if (dialog.ShowDialog(Window.GetWindow(View)) != true) return;
        try
        {
            string file = dialog.FileName;
            await Task.Run(() => Ample.Audio.IO.AtomicFile.WriteNew(file, TrackerSongActions.WavOf(s), overwrite: true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            View.Ask("Save the sample", ex.Message, ["OK"]);
        }
    }
}
