using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Draft, live and bare metal (the web's risk pill, plan/native-studio-assistant.md R2/R3): the state reaches Codex, a live proposal is taken over at once with a way
/// back, the acknowledgement is asked once, the state is remembered and held to known values, and Koda looks as the web Koda does in each state.
/// </summary>
[Collection("Fake Codex (process-wide environment variables)")]
public sealed class KodaRiskTests : IDisposable
{
    private static readonly string[] States = ["safe", "unsafe", "bare", "nonsense"];

    private readonly string temp = Path.Combine(Path.GetTempPath(), "ample-risk-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string project;
    private readonly string work;
    private readonly string fake;

    public KodaRiskTests()
    {
        project = Path.Combine(temp, "project");
        work = Path.Combine(temp, "work");
        Directory.CreateDirectory(Path.Combine(project, ".ample"));
        File.WriteAllText(Path.Combine(project, "song.amplet"), "tempo 120\n");
        File.WriteAllText(Path.Combine(project, "old.txt"), "old\n");
        File.WriteAllText(Path.Combine(project, ".ample", "private.txt"), "secret\n");
        fake = Path.Combine(temp, "fake-codex.js");
        File.WriteAllText(fake, AssistantTests.FakeCodex);
    }

    public void Dispose()
    {
        try { Directory.Delete(temp, recursive: true); }
        catch (IOException) { /* a process still holds a file: the temp folder is left */ }
    }

    [Theory]
    [InlineData("explain", "auto", "safe", "never", "read-only")]
    [InlineData("explain", "manual", "bare", "never", "read-only")]   // a question stays read-only whatever the switch says
    [InlineData("do", "auto", "safe", "on-request", "workspace-write")]
    [InlineData("do", "manual", "safe", "untrusted", "workspace-write")]
    [InlineData("do", "auto", "unsafe", "never", "workspace-write")]
    [InlineData("do", "manual", "bare", "never", "workspace-write")]   // live never asks, the sandbox stays on the copy
    [InlineData("koda", "auto", "unsafe", "never", "workspace-write")]
    [InlineData("do", "auto", "root", "on-request", "workspace-write")]   // an unknown state is draft
    public void What_codex_may_do_follows_the_kind_the_mode_and_the_switch(string kind, string mode, string risk, string approval, string sandbox) =>
        Assert.Equal((approval, sandbox), KodaRisk.ThreadPolicy(kind, mode, risk));

    [Fact]
    public void Every_button_of_the_bubble_is_whole() => WpfThread.Run(() =>
    {
        KodaLayer layer = new();
        layer.SetShown(true);
        layer.ToggleBubble();
        layer.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        layer.Arrange(new Rect(layer.DesiredSize));
        layer.UpdateLayout();
        List<Button> buttons = [.. All(layer).OfType<Button>().Where(b => b is { ActualWidth: > 0 } && b.Visibility == Visibility.Visible)];
        Assert.Contains(buttons, b => b.Content as string == "Mute" || (b.Content as TextBlock)?.Text == "Mute");
        Assert.All(buttons, b => Assert.Null(System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(b)));
        foreach (Button button in buttons)
        {
            Panel row = (Panel)VisualTreeHelper.GetParent(button);
            Assert.True(button.TranslatePoint(new Point(button.ActualWidth, 0), row).X <= row.ActualWidth + 0.5, $"{button.Content} sticks out");
        }

        layer.SetShown(false);

        static IEnumerable<DependencyObject> All(DependencyObject from) =>
            Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(from)).Select(i => VisualTreeHelper.GetChild(from, i)).SelectMany(c => All(c).Prepend(c));
    });

    [Fact]
    public void The_switch_cycles_draft_live_bare_metal_and_holds_anything_else_to_draft()
    {
        Assert.Equal(["unsafe", "bare", "safe", "unsafe"], States.Select(KodaRisk.Next));
        Assert.Equal(["draft", "live", "bare metal", "draft"], States.Select(KodaRisk.Label));
        foreach (string? state in States)
        {
            string[] lines = KodaRisk.HintOf(state).Split('\n');   // what holds now, and under it what a click chooses
            Assert.Equal(2, lines.Length);
            Assert.StartsWith(KodaRisk.Label(state) + ":", lines[0], StringComparison.OrdinalIgnoreCase);
            Assert.StartsWith("Click for " + KodaRisk.Label(KodaRisk.Next(state)) + ":", lines[1], StringComparison.Ordinal);
        }
        Assert.Equal((false, true, true), (KodaRisk.IsLive("safe"), KodaRisk.IsLive("unsafe"), KodaRisk.IsLive("bare")));
        Assert.Equal((false, false, true), (KodaRisk.IsBare("safe"), KodaRisk.IsBare("unsafe"), KodaRisk.IsBare("bare")));
        Assert.StartsWith("live, bare metal", KodaRisk.ModeLine("bare"), StringComparison.Ordinal);
    }

    [Fact]
    public void Live_is_acknowledged_once_and_a_refusal_or_no_way_to_ask_keeps_draft()
    {
        AssistantSettings s = new();
        int asked = 0;
        Assert.Equal("safe", KodaRisk.Choose(s, "unsafe", null));   // nobody can be asked: draft stays
        Assert.Equal("safe", KodaRisk.Choose(s, "bare", _ => { asked++; return false; }));
        Assert.Equal(("safe", false, 1), (s.Risk, s.LiveAcknowledged, asked));
        Assert.Equal("unsafe", KodaRisk.Choose(s, "unsafe", _ => { asked++; return true; }));
        Assert.True(s.LiveAcknowledged);
        Assert.Equal("bare", KodaRisk.Choose(s, "bare", _ => { asked++; return false; }));   // asked once only
        Assert.Equal("safe", KodaRisk.Choose(s, "safe", _ => { asked++; return false; }));   // back to draft never asks
        Assert.Equal(2, asked);
    }

    [Fact]
    public void The_state_is_remembered_in_the_settings_and_a_file_cannot_skip_the_acknowledgement()
    {
        string file = Path.Combine(temp, "settings.json");
        File.WriteAllText(file, "{\"assistant\":{\"risk\":\"bare\"}}");
        Assert.Equal("safe", StudioSettings.Load(file).Assistant.Risk);   // not acknowledged: draft
        File.WriteAllText(file, "{\"assistant\":{\"risk\":\"everything\",\"liveAcknowledged\":true}}");
        Assert.Equal("safe", StudioSettings.Load(file).Assistant.Risk);
        StudioSettings settings = StudioSettings.Load(file);
        KodaRisk.Choose(settings.Assistant, "bare", _ => true);
        Assert.True(settings.Save(file));
        StudioSettings again = StudioSettings.Load(file);
        Assert.Equal(("bare", true), (again.Assistant.Risk, again.Assistant.LiveAcknowledged));
        SettingItem item = SettingsCatalog.Items.Single(i => i.Id == "assistant.changes");
        Assert.Equal(["safe", "unsafe", "bare"], item.Choices!().Select(c => c.Value));
        StudioSettings fresh = new();
        item.Set(fresh, "unsafe");   // the window has not given the settings a way to ask: refused
        Assert.Equal("safe", (string)item.Get(fresh));
    }

    [Theory]
    [InlineData("safe", "on-request", false)]
    [InlineData("unsafe", "never", false)]
    [InlineData("bare", "never", true)]
    public async Task Every_state_reaches_codex_and_bare_metal_tells_the_model_to_be_quick(string risk, string approval, bool bareText)
    {
        string log = Path.Combine(temp, "calls-" + risk + ".jsonl");
        Environment.SetEnvironmentVariable("FAKE_CODEX_LOG", log);
        try
        {
            await using CodexAssistantBackend backend = new(project, work, fake, () => new AssistantOptions(Risk: risk));
            AssistantTask task = await WaitAsync(backend, (await backend.StartAsync(new AssistantRequest("Add a comment.", "song.amplet"), CancellationToken.None)).Id);
            Assert.Equal("ready", task.Status);
            string[] calls = File.ReadAllLines(log);
            JsonNode thread = JsonNode.Parse(calls.First(c => c.Contains("\"kind\":\"thread\"", StringComparison.Ordinal)))!;
            JsonNode turn = JsonNode.Parse(calls.First(c => c.Contains("\"kind\":\"turn\"", StringComparison.Ordinal)))!;
            Assert.Equal((approval, "workspace-write"), ((string?)thread["params"]!["approvalPolicy"], (string?)thread["params"]!["sandbox"]));
            string said = (string)turn["params"]!["input"]![0]!["text"]!;
            Assert.Equal(bareText, said.Contains("BARE METAL mode", StringComparison.Ordinal));
            Assert.Equal("tempo 120\n", File.ReadAllText(Path.Combine(project, "song.amplet")));   // Codex itself never writes the project
        }
        finally
        {
            Environment.SetEnvironmentVariable("FAKE_CODEX_LOG", null);
        }
    }

    [Fact]
    public async Task Koda_in_live_mode_may_change_its_copy_and_never_asks()
    {
        string log = Path.Combine(temp, "calls-koda.jsonl");
        Environment.SetEnvironmentVariable("FAKE_CODEX_LOG", log);
        try
        {
            await using CodexAssistantBackend backend = new(project, work, fake, () => new AssistantOptions(Mode: "manual", Risk: "unsafe"));
            AssistantRequest request = new("Add a comment.", "song.amplet", "file", null, "koda");
            AssistantTask task = await WaitAsync(backend, (await backend.StartAsync(request, CancellationToken.None)).Id);
            JsonNode thread = JsonNode.Parse(File.ReadAllLines(log).First(c => c.Contains("\"kind\":\"thread\"", StringComparison.Ordinal)))!;
            Assert.Equal(("never", "workspace-write"), ((string?)thread["params"]!["approvalPolicy"], (string?)thread["params"]!["sandbox"]));
            Assert.Contains("You are Koda", (string?)thread["params"]!["developerInstructions"], StringComparison.Ordinal);
            Assert.Contains("live mode", (string?)thread["params"]!["developerInstructions"], StringComparison.Ordinal);
            Assert.True(KodaRisk.ShouldAutoApply("unsafe", task));
        }
        finally
        {
            Environment.SetEnvironmentVariable("FAKE_CODEX_LOG", null);
        }
    }

    [Fact]
    public async Task A_live_proposal_is_taken_over_at_once_and_one_undo_brings_every_file_back()
    {
        await using CodexAssistantBackend backend = new(project, work, fake, () => new AssistantOptions(Risk: "bare"));
        AssistantTask task = await WaitAsync(backend, (await backend.StartAsync(new AssistantRequest("Add a comment. NEW DELETE", "song.amplet"), CancellationToken.None)).Id);
        Assert.False(KodaRisk.ShouldAutoApply("safe", task));   // draft: the person decides
        Assert.True(KodaRisk.ShouldAutoApply("bare", task));
        (AssistantAccepted done, LiveChange change) = await LiveApply.AcceptAllAsync(backend, task, project, CancellationToken.None);
        Assert.Equal(["new.amplet", "old.txt", "song.amplet"], done.Paths);
        Assert.Equal(done.Paths, change.Paths.Order(StringComparer.Ordinal));
        Assert.Contains("# a comment from the fake Codex", File.ReadAllText(Path.Combine(project, "song.amplet")), StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(project, "new.amplet")));
        Assert.False(File.Exists(Path.Combine(project, "old.txt")));
        (IReadOnlyList<string> restored, IReadOnlyList<string> skipped) = change.Undo();
        Assert.Equal(3, restored.Count);
        Assert.Empty(skipped);
        Assert.Equal("tempo 120\n", File.ReadAllText(Path.Combine(project, "song.amplet")));
        Assert.False(File.Exists(Path.Combine(project, "new.amplet")));   // what the live change added is gone again
        Assert.Equal("old\n", File.ReadAllText(Path.Combine(project, "old.txt")));
        Assert.Empty(change.Undo().Restored);   // once
        Assert.Equal("Undone: 3 file(s) are as they were.", LiveApply.UndoMessage(restored, skipped));
    }

    [Fact]
    public async Task Undo_leaves_a_file_that_changed_after_the_live_change_and_says_so()
    {
        await using CodexAssistantBackend backend = new(project, work, fake, () => new AssistantOptions(Risk: "unsafe"));
        AssistantTask task = await WaitAsync(backend, (await backend.StartAsync(new AssistantRequest("Add a comment. NEW", "song.amplet"), CancellationToken.None)).Id);
        (_, LiveChange change) = await LiveApply.AcceptAllAsync(backend, task, project, CancellationToken.None);
        File.WriteAllText(Path.Combine(project, "song.amplet"), "tempo 99\n");   // the person changed it after
        (IReadOnlyList<string> restored, IReadOnlyList<string> skipped) = change.Undo();
        Assert.Equal(["new.amplet"], restored);
        Assert.Contains(skipped, s => s.StartsWith("song.amplet: it changed since", StringComparison.Ordinal));
        Assert.Equal("tempo 99\n", File.ReadAllText(Path.Combine(project, "song.amplet")));
    }

    [Fact]
    public void A_live_change_never_captures_or_writes_a_path_outside_the_project_or_in_its_private_folder()
    {
        string outside = Path.Combine(temp, "outside.txt");
        File.WriteAllText(outside, "mine\n");
        string[] hostile = ["../outside.txt", "..\\outside.txt", outside, ".ample/private.txt", "./.ample/private.txt", ".AMPLE/private.txt", "a/../.ample/private.txt"];
        LiveChange change = LiveChange.Capture(project, hostile);
        change.Taken(hostile);
        Assert.Empty(change.Paths);
        Assert.Empty(change.Undo().Restored);
        Assert.Equal("mine\n", File.ReadAllText(outside));
        Assert.Equal("secret\n", File.ReadAllText(Path.Combine(project, ".ample", "private.txt")));
    }

    [RepoFileFact("web/app/koda-art.js")]   // a packaged Studio has no web folder (#2523: Skipped there, not passed)
    public void The_live_tail_and_the_transformation_use_the_numbers_of_the_web()
    {
        string root = StudioSession.FindAmpleRoot();
        string art = Path.Combine(root, "web", "app", "koda-art.js");
        string css = Path.Combine(root, "web", "styles", "koda-layer.css");
        string js = File.ReadAllText(art);
        Match tail = Regex.Match(js, @"stiff: calm\.stiff \* ([\d.]+), amp: calm\.amp \* ([\d.]+)");
        Assert.True(tail.Success);
        double webStiff = double.Parse(tail.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        double webAmp = double.Parse(tail.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal((webStiff, webAmp), (KodaTail.LiveStiff, KodaTail.LiveAmp));
        Assert.Matches(@"delete s\.dataset\.xf; \}, 1100\)", js);
        Assert.Equal(1.1, KodaLook.TransformSeconds);
        KodaTailShape calm = KodaTail.ShapeOf("neutral"), live = KodaTail.ShapeOf("neutral", 0.5, live: true);
        Assert.Equal((calm.Stiff * 1.6, calm.Amp * 0.6), (live.Stiff, live.Amp));
        Assert.Equal(calm with { Stiff = live.Stiff, Amp = live.Amp }, live);   // only the stiffness and the sway change
        string styles = File.ReadAllText(css);
        string[] rules =
        [
            "k-xring .6s cubic-bezier(.1,.7,.3,1) .14s both;stroke:#ffd166", "k-xspark .65s cubic-bezier(.1,.8,.3,1)", "k-xin .55s ease-in", "k-xspark .5s ease-out",
            "k-xflash .6s ease-out", "k-tie .5s cubic-bezier(.2,1.5,.4,1) .12s", "--xc:#ff4a5f", "--xc:#5b8cff",
            "@keyframes k-xring{0%{transform:scale(.4);opacity:.95;stroke-width:7}100%{transform:scale(5.2);opacity:0;stroke-width:1}}",
            ".koda .pet .band{transition:opacity .35s}", "k-tails 1.3s ease-in-out",
        ];
        foreach (string rule in rules) Assert.Contains(rule, styles, StringComparison.Ordinal);
        Assert.Contains("fill=\"#e5233a\" stroke=\"#a3121f\"", js, StringComparison.Ordinal);
        Assert.Equal(-18, KodaLook.BareHue);
        Assert.Equal(1.25, KodaLook.BareSaturate);
    }

    [Fact]
    public void The_transformation_runs_as_the_web_keyframes_and_reduced_motion_is_settled_at_once()
    {
        KodaLookFrame start = KodaLook.At(true, 0, false);
        Assert.True(start.Transforming);
        Assert.Equal((0.4, 0.95, 7.0), (start.Ring1.Scale, start.Ring1.Opacity, start.Ring1.Stroke));
        Assert.Equal(0.4, KodaLook.At(true, 0.1, false).Ring2.Scale);   // the gold ring waits .14 s at its first keyframe (fill both)
        Assert.Equal(KodaLook.GoldColor, start.Ring2.Color);
        Assert.Equal(5.2, KodaLook.At(true, 0.6, false).Ring1.Scale, 6);
        Assert.Equal(0, KodaLook.At(true, 0.6, false).Ring1.Opacity, 6);
        Assert.Equal(0, KodaLook.At(true, 0.12, false).Tie, 6);   // the headband is tied on after .12 s
        Assert.Equal(1, KodaLook.At(true, 0.62, false).Tie, 6);
        Assert.Equal(1.9, KodaLook.At(true, 0.15, false).Brightness, 6);   // the flash peaks at 25 % of .6 s
        KodaLookFrame settled = KodaLook.At(true, 2, false);
        Assert.Equal((false, 1.0, 1.0, 0.7, 0.82), (settled.Transforming, settled.Band, settled.Sharp, Math.Round(settled.EyeScaleY, 6), settled.PupilScale));
        KodaLookFrame off = KodaLook.At(false, 0.3, false);
        Assert.Equal(KodaLook.DraftColor, off.Ring1.Color);
        Assert.Equal(0, off.Ring2.Opacity);   // switching off has one ring only
        Assert.Equal((false, 0.0, 1.0), (KodaLook.At(false, 5, false).Transforming, KodaLook.At(false, 5, false).Band, KodaLook.At(false, 5, false).EyeScaleY));
        Assert.Equal(KodaLook.At(true, 1000, false), KodaLook.At(true, 0, true));   // reduced motion stands still
        Assert.False(KodaLook.At(true, double.PositiveInfinity, false).Transforming);
        Assert.Equal(KodaMotion.Body("neutral", 0, still: true, live: true), new KodaPose(0, Sx: 1.02, Sy: 0.98));   // k-stance
        Assert.Equal(-6, KodaMotion.Body("confused", 1.4 * 0.3, live: true).Rot, 6);   // k-turn holds (steps(1, end))
        Assert.Equal(5, KodaMotion.Body("confused", 1.4 * 0.4, live: true).Rot, 6);
        Assert.Equal(-30, KodaMotion.Body("happy", 1.3 * 0.34, live: true).Ty, 6);   // k-kiai at 34 %
    }

    [Fact]
    public void The_css_filters_of_bare_metal_keep_grey_grey_and_leave_a_colour_alone_at_zero()
    {
        Color teal = Color.FromRgb(0x19, 0xE3, 0xC8), grey = Color.FromRgb(120, 120, 120);
        Assert.Equal(teal, KodaLook.HueRotate(teal, 0));
        Assert.Equal(teal, KodaLook.Saturate(teal, 1));
        Assert.Equal(grey, KodaLook.Bare(grey));   // every row of the matrices adds up to one
        Color band = KodaLook.Bare(KodaLook.BandColor);
        Assert.True(band.B > KodaLook.BandColor.B, $"bare metal turns the red band towards pink and purple ({band})");
        Assert.Equal(Color.FromRgb(255, 255, 255), KodaLook.Brighten(Color.FromRgb(200, 200, 200), 1.9));
    }

    [Fact]
    public void Every_emotion_draws_in_draft_live_and_bare_metal_and_in_the_transformation() => OnSta(() =>
    {
        foreach (KodaEmotion emotion in Enum.GetValues<KodaEmotion>())
        {
            (int safeRed, _, int safeOrange) = Draw(emotion, false, false, double.PositiveInfinity);
            (int liveRed, int livePink, int liveOrange) = Draw(emotion, true, false, double.PositiveInfinity);
            (int bareRed, int barePink, int bareOrange) = Draw(emotion, true, true, double.PositiveInfinity);
            Draw(emotion, true, false, 0.3);
            Draw(emotion, false, false, 0.2);
            Assert.True(safeRed < 5, $"{emotion}: {safeRed} red pixels in draft");
            Assert.True(liveRed > 40, $"{emotion}: only {liveRed} pixels of the red headband");
            Assert.True(safeOrange < 20 && liveOrange < 20, $"{emotion}: fire in draft ({safeOrange}) or live ({liveOrange})");
            Assert.True(bareOrange > 60, $"{emotion}: only {bareOrange} pixels of the fire of bare metal");   // the fire burns down from the top of the stem
            Assert.True(bareRed > liveRed / 2, $"{emotion}: the red headband is gone in bare metal ({bareRed})");   // the headband stays
            Assert.True(barePink > livePink + 4, $"{emotion}: no pink stripe of the sweatband on the stem ({barePink} against {livePink})");
        }
    });

    [Fact]
    public void The_pill_asks_for_the_next_state_and_the_dot_and_the_look_follow_the_state() => OnSta(() =>
    {
        KodaLayer layer = new();
        List<string> asked = [];
        layer.RiskRequested += asked.Add;
        Assert.Equal(("draft", false, false), (layer.PillLabel, layer.DotShown, layer.Face.Live));
        layer.PressPill();
        Assert.Equal(["unsafe"], asked);
        Assert.Equal("safe", layer.Risk);   // the window decides (and asks the acknowledgement); the pill only asks
        layer.SetRisk("bare");
        Assert.Equal(("bare metal", true, true, true), (layer.PillLabel, layer.DotShown, layer.Face.Live, layer.Face.BareMetal));
        layer.PressPill();
        Assert.Equal("safe", asked[^1]);
        layer.SetRisk("unsafe");
        Assert.Equal(("live", true, false), (layer.PillLabel, layer.Face.Live, layer.Face.BareMetal));
        Assert.True(layer.PillShown);
        layer.SetRisk("safe");
        Assert.False(layer.DotShown);
        AssistantPanel panel = new();
        List<string> panelAsked = [];
        panel.RiskRequested += panelAsked.Add;
        panel.SetRisk("unsafe");
        Assert.Equal("unsafe", panel.Risk);
    });

    [Fact]
    public void The_assistant_and_its_settings_are_chosen_in_the_panel() => WpfThread.Run(() =>
    {
        AssistantPanel panel = new();
        List<string> asked = [];
        int settings = 0;
        panel.WhoRequested += asked.Add;
        panel.SettingsRequested += () => settings++;
        MenuItem Item(string header) => panel.WhoMenu().Items.OfType<MenuItem>().Single(i => (string)i.Header == header);
        void Press(string header) => Item(header).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Press("Codex");   // it is that one already
        Assert.Empty(asked);
        Press("Claude");
        Assert.Equal(["claude"], asked);
        Assert.True(Item("Codex").IsChecked);   // the window decides: Claude is accepted first
        panel.SetWho("claude");
        Assert.True(Item("Claude").IsChecked);
        Press("Assistant settings…");
        Assert.Equal(1, settings);
    });

    // the menu of the panel in the real window: it writes the setting, and the panel shows the choice
    [Fact]
    public void Claude_is_chosen_in_the_panel_of_the_window() => MainWindowRig.Check(rig =>
    {
        Func<bool, bool>? before = AssistantSettingsLists.AcknowledgeClaude;
        AssistantSettingsLists.AcknowledgeClaude = _ => true;
        try
        {
            MenuItem Item(string header) => rig.Window.AssistantView.WhoMenu().Items.OfType<MenuItem>().Single(i => (string)i.Header == header);
            Assert.True(Item("Codex").IsChecked);
            Item("Claude").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.True(Item("Claude").IsChecked);
            Item("Codex").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.True(Item("Codex").IsChecked);
        }
        finally
        {
            AssistantSettingsLists.AcknowledgeClaude = before;
        }
    });

    // draws Koda in a state; gives the pixels of the red headband and the pinkish ones (much red and blue, little green)
    private static (int Red, int Pink, int Orange) Draw(KodaEmotion emotion, bool live, bool bare, double sinceSwitch)
    {
        KodaView koda = new() { Emotion = emotion };
        koda.SetRisk(live, bare);
        koda.Measure(new Size(koda.Width, koda.Height));
        koda.Arrange(new Rect(0, 0, koda.Width, koda.Height));
        koda.Freeze(2.5, sinceSwitch);
        koda.UpdateLayout();   // draw the frozen frame (the first drawing, in Arrange, was at time 0, before bare metal had faded in)
        RenderTargetBitmap picture = new((int)koda.Width, (int)Math.Ceiling(koda.Height), 96, 96, PixelFormats.Pbgra32);
        picture.Render(koda);
        byte[] pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
        picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
        int red = 0, pink = 0, orange = 0, any = 0;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            byte b = pixels[i], g = pixels[i + 1], r = pixels[i + 2], a = pixels[i + 3];
            if (a > 200 && r > 190 && g < 70 && b < 90) red++;
            if (a > 200 && r > 150 && b > 90 && g < 80) pink++;
            if (a > 200 && r > 220 && g > 120 && g < 215 && b < 110) orange++;
            if (a > 0) any++;
        }

        Assert.True(any > 1000, $"{emotion}: nothing drawn");
        return (red, pink, orange);
    }

    private static async Task<AssistantTask> WaitAsync(CodexAssistantBackend backend, string id)
    {
        DateTime end = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < end)
        {
            AssistantTask task = await backend.GetAsync(id, 0, CancellationToken.None);
            if (!task.Active) return task;
            await Task.Delay(50);
        }

        throw new TimeoutException("The task did not finish in 30 seconds.");
    }

    private static void OnSta(Action body)
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try { body(); }
            catch (Exception exception) { failure = exception; }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }
}
