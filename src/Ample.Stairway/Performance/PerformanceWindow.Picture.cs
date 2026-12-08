using System.Windows;

namespace Ample.Stairway.Performance;

/// <summary>The picture mode of the Perform screen (<c>AMPLE_STUDIO_SHOT_PERFORM</c>): the views with a made-up state, so a picture of the window can be compared with the mockups without a
/// sound device.</summary>
public sealed partial class PerformanceWindow
{
    /// <summary>Puts a view in a made-up state and gives back the window to take the picture of.</summary>
    /// <param name="view"><c>pads</c>, <c>quick</c>, <c>stage</c> or <c>decks</c>.</param>
    /// <returns>The window to draw (this one, the Quick start dialog or the stage).</returns>
    public Window ShowForPicture(string view)
    {
        if (layout.Lanes.Count == 0 && host.Quick is { } make)
        {
            QuickPlan plan = make(0);
            Keep(plan.Layout, plan.Style);
        }

        editPlay.IsChecked = false;
        ApplyEditMode();
        DemoPads();
        switch (view)
        {
            case "quick" when host.Quick is { } quick:
                QuickStartWindow dialog = new(host.SongName, quick) { Owner = this };
                dialog.Show();
                dialog.UpdateLayout();
                return dialog;
            case "stage":
                OpenStage();
                stage!.Show(DemoStage());
                stage.UpdateLayout();
                return stage;
            case "decks" when decks is not null:
                ShowDecks(true);
                decks.ShowForPicture(DemoWave(0.5f), DemoWave(0.35f), layout);
                UpdateLayout();
                return this;
            default:
                UpdateLayout();
                return this;
        }
    }

    // some pads play, one waits, one renders: the states of the mockup
    private void DemoPads()
    {
        string[] badges = ["LIVE", "LIVE", "TAKE", "LIVE", "RENDER"];
        for (int l = 0; l < layout.Lanes.Count; l++)
        {
            PerformanceLane lane = layout.Lanes[l];
            for (int c = 0; c < lane.Clips.Count; c++)
            {
                if (!pads.TryGetValue(Key(lane.Name, lane.Clips[c].Id), out PadButton? pad)) continue;
                PadView state = PadView.Idle with { Badge = c == 0 || l % 2 == 1 ? "TAKE" : string.Empty };
                if (c == 0 && l is 0 or 1 or 3) state = new PadView(PadKind.Playing, badges[l], 0.72, 3, 0, "lap 3/4");
                else if (c == 2 && l == 0) state = new PadView(PadKind.Queued, "LIVE", 0, 0, 2, "next bar");
                else if (c == 1 && l == 1) state = new PadView(PadKind.Render, "RENDER", 0, 0, 0, "RENDER");
                PadStyle look = style.Of(lane.Name, lane.Clips[c].Id);
                uint color = PerformancePalette.ColorOf(look.Tint ?? style.Lanes.GetValueOrDefault(lane.Name), lane.Name);
                string glyph = PerformanceStyleIcons.GlyphOf(look.Icon);
                string key = PerformanceKeys.KeyOf(l, c)?.ToString() ?? string.Empty;
                pad.Look(look.Caption ?? lane.Clips[c].Label, (key + (state.Detail.Length > 0 ? " · " + state.Detail : string.Empty)).Trim(' ', '·'), glyph, null, color);
                pad.Show(state, false);
            }
        }

        clock.Text = "17.3";
        clockNote.Text = ClockNote(null);
        dots.Show([false, false, true, false]);
        nowText.Text = "Four floor · Walk · Warm";
        nextText.Text = "Fill · Hook → scene Break";
        meter.Show(0.72, 0.8);
        meterNote.Text = "peak -0.8 dB";
        List<RibbonBar> bars = [new(0, 0, 3, false), new(0, 3.2, 4.2, true), new(1, 0, 5, false), new(2, 4, 6, true), new(3, 0, 6.5, false)];
        ribbon.Show([.. layout.Lanes.Select(l => (l.Name, PerformancePalette.ColorOf(style.Lanes.GetValueOrDefault(l.Name), l.Name)))], bars, 16, 1.4);
        deckText.Text = DeckText();
        deckText2.Text = DeckText();
        if (layout.Scenes.Count > 2 && sceneCards.TryGetValue(layout.Scenes[2].Id, out System.Windows.Controls.Border? now))
        {
            now.BorderBrush = PerformancePalette.Cyan;
            now.Background = PerformancePalette.Solid(0x2DE2FF, 28);
            now.Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = System.Windows.Media.Color.FromRgb(0x2D, 0xE2, 0xFF), BlurRadius = 16, ShadowDepth = 0, Opacity = 0.55 };
            if (now.Tag is System.Windows.Controls.TextBlock sub) sub.Text = "playing · bar 17";
        }

        if (layout.Scenes.Count > 3 && sceneDash.TryGetValue(layout.Scenes[3].Id, out System.Windows.Shapes.Rectangle? dash)) dash.Visibility = Visibility.Visible;
    }

    private static float[] DemoWave(float amount) => [.. Enumerable.Range(0,
        160).Select(i => (float)Math.Clamp(amount * (0.5 + (0.5 * Math.Sin(i / 3.0)) * (0.6 + (0.4 * Math.Sin(i / 11.0)))), 0.05, 1))];

    private StageState DemoStage() => new()
    {
        Title = host.SongName.Replace(".amplet", string.Empty, StringComparison.OrdinalIgnoreCase),
        Scene = "Drop",
        DeckA = "Four floor",
        DeckADetail = "Drums · Walk bass · Warm pad",
        NextOnA = "NEXT ON A: Break A — bar 21",
        DeckB = "Hook",
        DeckBDetail = "Lead hook · Riser",
        QueuedB = "QUEUED · comes in on bar 19",
        Clock = "17.3",
        ClockNote = "BAR . BEAT . " + (host.Tempo > 0 ? host.Tempo.ToString("0", System.Globalization.CultureInfo.InvariantCulture) : "128") + " BPM",
        Dots = [false, false, true, false],
        BarsToGo = 2,
        Drop = "HOOK DROPS ON BAR 19",
        Crossfader = 0.35,
        WaveA = DemoWave(0.8f),
        WaveB = DemoWave(0.6f),
        Sections = [new("Intro", 0, 0.15, false), new("Build", 0.15, 0.32, false), new("Drop", 0.32, 0.6, true), new("Break", 0.6, 0.82, false), new("Outro", 0.82, 1, false)],
        Progress = 0.43,
        Level = (0.72, 0.8),
    };
}
