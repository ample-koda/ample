using System.Text.Json.Nodes;

namespace Ample.Lsp.Tests;

/// <summary>Completion and hover for the options of the 2.0 blocks: synth (FM operators, filter curves), sampler, delay, reverb and width.</summary>
public sealed class Instrument2CompletionTests
{
    private const string Uri = "file:///two.amplet";
    private const string Head = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\n";

    // "|" marks the cursor; it is removed from the text
    private static (string Text, int Line, int Ch) Cursor(string body)
    {
        string text = Head + body;
        int at = text.IndexOf('|', StringComparison.Ordinal);
        string before = text[..at];
        int line = before.Count(c => c == '\n');
        return (text.Remove(at, 1), line, at - (before.LastIndexOf('\n') + 1));
    }

    private static async Task<string[]> LabelsAsync(string body)
    {
        (string text, int line, int ch) = Cursor(body);
        await using LspClient c = await LspClient.StartAsync(projectExperimental: () => ["sections"]);
        await c.DiagnosticsAfterOpenAsync(Uri, text);
        JsonNode result = (await c.RequestAsync("textDocument/completion", new { textDocument = new { uri = Uri }, position = new { line, character = ch } }))!;
        JsonArray items = result is JsonArray a ? a : (JsonArray)result["items"]!;
        return [.. items.Select(i => (string)i!["label"]!)];
    }

    private static async Task<string> HoverAsync(string body)
    {
        (string text, int line, int ch) = Cursor(body);
        await using LspClient c = await LspClient.StartAsync(projectExperimental: () => ["sections"]);
        await c.DiagnosticsAfterOpenAsync(Uri, text);
        JsonNode? h = await c.RequestAsync("textDocument/hover", new { textDocument = new { uri = Uri }, position = new { line, character = ch } });
        return (string?)h?["contents"]?["value"] ?? "";
    }

    [Fact]
    public async Task Midi_clip_offers_loop_and_explains_it()
    {
        Assert.Contains("loop", await LabelsAsync("midi-clip m {\n  melody \"c4:1\"\n  |\n}\n"));
        Assert.Contains("until 8", await HoverAsync("midi-clip m {\n  melody \"c4:1\"\n  lo|op until 8\n}\n"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Synth_operator_section_offers_the_fm_options()
    {
        string[] labels = await LabelsAsync("synth s {\n  op 1 {\n    |\n  }\n}\n");
        Assert.Subset(new HashSet<string>(labels), new HashSet<string> { "ratio", "fixed", "level", "output", "feedback", "key-break", "attack", "velocity",
            "coarse", "fine", "detune", "points", "quality" });
    }

    [Fact]
    public async Task Synth_link_section_offers_the_modulation_matrix_options()
    {
        string[] labels = await LabelsAsync("synth s {\n  link 1 {\n    |\n  }\n}\n");
        Assert.Subset(new HashSet<string>(labels), new HashSet<string> { "from", "to", "type", "index", "depth" });
        Assert.Equal(["phase", "frequency", "ring", "amplitude"], await ChoiceAsync("synth s {\n  link 1 { type | }\n}\n"));
    }

    [Fact]
    public async Task Synth_algorithm_section_and_the_new_operator_choices()
    {
        Assert.Equal(["number", "index"], await LabelsAsync("synth s {\n  algorithm {\n    |\n  }\n}\n"));
        Assert.Contains("drawn", await LabelsAsync("synth s {\n  op 1 { wave | }\n}\n"));
        Assert.Contains("high", await LabelsAsync("synth s {\n  op 1 { quality | }\n}\n"));
        Assert.Contains("32 connection schemes", await HoverAsync("synth s {\n  algorithm { num|ber 5 }\n}\n"), StringComparison.Ordinal);
        Assert.Contains("DX7 style", await HoverAsync("synth s {\n  op 1 { coa|rse 3 }\n}\n"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Synth_mod_destination_hover_names_the_operator_and_link_destinations()
    {
        string hover = await HoverAsync("synth s {\n  mod 1 { from lfo1  t|o link1.index }\n}\n");
        Assert.Contains("opN.level, output, ratio, feedback, detune", hover, StringComparison.Ordinal);
        Assert.Contains("linkN.index, depth", hover, StringComparison.Ordinal);
    }

    private static async Task<string[]> ChoiceAsync(string body) => await LabelsAsync(body);

    [Fact]
    public async Task Synth_hover_on_feedback_and_on_the_cutoff_curve()
    {
        Assert.Contains("modulates its own phase", await HoverAsync("synth s {\n  op 1 { feedb|ack 2 }\n}\n"), StringComparison.Ordinal);
        string cutoff = await HoverAsync("synth s {\n  filter 1 { cut|off 500 Hz }\n}\n");
        Assert.Contains("Takes a curve: auto(1:200, 5:4000), lfo or env", cutoff, StringComparison.Ordinal);
        Assert.Contains("Takes a curve", await HoverAsync("synth s {\n  filter 1 { reson|ance 30 % }\n}\n"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sampler_sections_offer_play_choke_and_amp_options()
    {
        Assert.Subset(new HashSet<string>(await LabelsAsync("sampler p {\n  play {\n    |\n  }\n}\n")), new HashSet<string> { "start", "end", "reverse", "fit", "stretch" });
        Assert.Equal(["self", "fade"], (await LabelsAsync("sampler p {\n  choke {\n    |\n  }\n}\n")).Where(l => l is "self" or "fade").ToArray());
        Assert.Contains("attack", await LabelsAsync("sampler p {\n  amp {\n    |\n  }\n}\n"));
        Assert.Contains("pan", await LabelsAsync("sampler p {\n  amp {\n    |\n  }\n}\n"));
        Assert.Equal(["resample", "keep-pitch"], await LabelsAsync("sampler p {\n  play { stretch | }\n}\n"));
    }

    [Fact]
    public async Task Sampler_loop_tracking_velocity_filter_and_matrix_options()
    {
        string nl = "\n";
        Assert.Equal(["mode", "start", "end", "crossfade", "release"], await LabelsAsync("sampler p {" + nl + "  loop {" + nl + "    |" + nl + "  }" + nl + "}" + nl));
        Assert.Equal(["off", "forward", "ping-pong", "backward"], await LabelsAsync("sampler p {" + nl + "  loop { mode | }" + nl + "}" + nl));
        Assert.Equal(["pitch", "tune", "formant"], await LabelsAsync("sampler p {" + nl + "  tracking {" + nl + "    |" + nl + "  }" + nl + "}" + nl));
        Assert.Equal(["pitch", "start"], await LabelsAsync("sampler p {" + nl + "  velocity {" + nl + "    |" + nl + "  }" + nl + "}" + nl));
        Assert.Contains("cutoff", await LabelsAsync("sampler p {" + nl + "  filter 1 {" + nl + "    |" + nl + "  }" + nl + "}" + nl));
        Assert.Contains("shape", await LabelsAsync("sampler p {" + nl + "  lfo 1 {" + nl + "    |" + nl + "  }" + nl + "}" + nl));
        Assert.Contains("amp.level, amp.pan, amp.pitch", await HoverAsync("sampler p {" + nl + "  mod 1 { t|o amp.level }" + nl + "}" + nl), StringComparison.Ordinal);
        Assert.Contains("How the part between start and end repeats", await HoverAsync("sampler p {" + nl + "  loop { mo|de forward }" + nl + "}" + nl), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sampler_slices_zone_release_sample_and_sfz_options()
    {
        string nl = "\n";
        Assert.Equal(["count", "mode", "sensitivity", "gap", "first-key", "points"], await LabelsAsync("sampler p {" + nl + "  slices {" + nl + "    |" + nl + "  }" + nl + "}" + nl));
        Assert.Subset(new HashSet<string>(await LabelsAsync("sampler p {" + nl + "  zone 1 {" + nl + "    |" + nl + "  }" + nl + "}" + nl)), new HashSet<string>
            { "file", "keys", "velocity", "root", "tune", "gain", "pan", "group", "cuts" });
        Assert.Equal(["file", "gain", "velocity"], await LabelsAsync("sampler p {" + nl + "  release-sample {" + nl + "    |" + nl + "  }" + nl + "}" + nl));
        Assert.Equal(["file"], await LabelsAsync("sampler p {" + nl + "  sfz {" + nl + "    |" + nl + "  }" + nl + "}" + nl));
        string[] zoneLoop = await LabelsAsync("sampler p {" + nl + "  zone 1 {" + nl + "    loop {" + nl + "      |" + nl + "    }" + nl + "  }" + nl + "}" + nl);
        Assert.Subset(new HashSet<string>(zoneLoop), new HashSet<string> { "mode", "start", "end", "crossfade", "release" });
        Assert.Contains("choke group of the zone", await HoverAsync("sampler p {" + nl + "  zone 1 { gr|oup 3 }" + nl + "}" + nl), StringComparison.Ordinal);
        Assert.Contains("equal parts", await HoverAsync("sampler p {" + nl + "  slices { co|unt 4 }" + nl + "}" + nl), StringComparison.Ordinal);
        Assert.Contains("An SFZ file", await HoverAsync("sampler p {" + nl + "  sfz { fi|le a.sfz }" + nl + "}" + nl), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sampler_hover_on_start_fit_and_choke_self()
    {
        Assert.Contains("Where in the file a note starts", await HoverAsync("sampler p {\n  play { st|art 120 ms }\n}\n"), StringComparison.Ordinal);
        Assert.Contains("The length of the part at the root note", await HoverAsync("sampler p {\n  play { f|it 1/4 }\n}\n"), StringComparison.Ordinal);
        Assert.Contains("cuts the notes that still sound", await HoverAsync("sampler p {\n  choke { se|lf on }\n}\n"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Delay_sections_offer_their_options_and_modes()
    {
        Assert.Subset(new HashSet<string>(await LabelsAsync("delay d {\n  echo {\n    |\n  }\n}\n")), new HashSet<string> { "mode", "left", "right", "pan", "count", "dry" });
        Assert.Subset(new HashSet<string>(await LabelsAsync("delay d {\n  loop {\n    |\n  }\n}\n")), new HashSet<string> { "input", "low-cut", "high-cut", "saturation", "freeze" });
        Assert.Subset(new HashSet<string>(await LabelsAsync("delay d {\n  wobble {\n    |\n  }\n}\n")), new HashSet<string> { "rate", "depth" });
        Assert.Subset(new HashSet<string>(await LabelsAsync("delay d {\n  duck {\n    |\n  }\n}\n")), new HashSet<string> { "amount", "release" });
        Assert.Equal(["mono", "stereo", "pingpong", "inverted", "cross", "alternate"], await LabelsAsync("delay d {\n  echo { mode | }\n}\n"));
    }

    [Fact]
    public async Task Delay_hover_on_pingpong_time_and_saturation()
    {
        Assert.Contains("The time of the left side", await HoverAsync("delay d {\n  echo { le|ft 1/8d }\n}\n"), StringComparison.Ordinal);
        Assert.Contains("Soft clipping of every repeat", await HoverAsync("delay d {\n  loop { satur|ation 20 % }\n}\n"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reverb_sections_offer_their_options_and_hover_shows_the_doc()
    {
        Assert.Subset(new HashSet<string>(await LabelsAsync("reverb r {\n  room {\n    |\n  }\n}\n")), new HashSet<string> { "time", "predelay", "damping", "diffusion", "dry", "type", "freeze" });
        Assert.Subset(new HashSet<string>(await LabelsAsync("reverb r {\n  tone {\n    |\n  }\n}\n")), new HashSet<string> { "low-cut", "high-cut", "colour" });
        Assert.Equal(["early", "late"], await LabelsAsync("reverb r {\n  reflections {\n    |\n  }\n}\n"));
        Assert.Equal(["width"], await LabelsAsync("reverb r {\n  image {\n    |\n  }\n}\n"));
        Assert.Equal(["rate", "depth"], await LabelsAsync("reverb r {\n  modulation {\n    |\n  }\n}\n"));
        Assert.Equal(["room", "hall", "plate", "chamber", "spring"], await LabelsAsync("reverb r {\n  room { type | }\n}\n"));
        Assert.Contains("Tilts the tail", await HoverAsync("reverb r {\n  tone { col|our 10 % }\n}\n"), StringComparison.Ordinal);
        Assert.Contains("fall by 60 dB", await HoverAsync("reverb r {\n  room { ti|me 0.4 s }\n}\n"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Width_image_section_offers_width_and_hover_names_the_range()
    {
        Assert.Subset(new HashSet<string>(await LabelsAsync("width w {\n  image {\n    |\n  }\n}\n")), new HashSet<string> { "mid", "side", "mono-below" });
        Assert.Contains("lows stay in the middle", await HoverAsync("width w {\n  image { mono-b|elow 120 Hz }\n}\n"), StringComparison.Ordinal);
        Assert.Contains("0 to 1000", await HoverAsync("width w {\n  image { wid|th 400 }\n}\n"), StringComparison.Ordinal);
    }
}
