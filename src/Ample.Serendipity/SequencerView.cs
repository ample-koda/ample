using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The sequencer workspace of a <c>.seq</c> or <c>.ampleseq</c> file (plan/native-studio-gaps.md I1, web sequencer.js): the pattern tabs, the channel rack with the row of
/// each channel in the chosen pattern (steps for a drum, the notes of the others), the playlist with its tracks, clips, sections and markers, and a loop player with a
/// playhead. The text is the source: every edit gives the whole new text (<see cref="Edited"/>), which the document puts in as one change that Undo takes back.
/// </summary>
public sealed partial class SequencerView : UserControl
{
    private static readonly string[] Palette = ["#e8505b", "#f2994a", "#f2c94c", "#6fcf97", "#56ccf2", "#7c83fd", "#bb6bd9"];
    private readonly StudioSession session;
    private readonly string path;   // empty for a sequence that is kept in a song
    private readonly Func<SequencerUser?>? keptBy;   // what plays a sequence that is kept in a song, from its text as it is now
    private readonly RackView rack;
    private readonly PlaylistView playlist;
    private readonly WrapPanel tabs = new() { Margin = new Thickness(6, 4, 6, 2) };
    private readonly TextBlock barsText = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0), MinWidth = 52 };
    private readonly TextBlock statusText = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Controls.PathTextBlock errorText = new() { Margin = new Thickness(8, 4, 8, 4), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly ProgressBar buildBar = new() { Width = 90, Height = 6, Margin = new Thickness(8, 0, 0, 0), IsIndeterminate = false, Visibility = Visibility.Collapsed };
    private readonly Button playSong, playPattern, stop;
    private readonly ScrollViewer playlistScroll;
    private readonly Playback.TakePlayer player = new("sequencer");
    private readonly DispatcherTimer playTimer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly DispatcherTimer liveTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private Stream? playStream;
    private CancellationTokenSource? buildCancel;
    private string text = string.Empty;
    private string playedText = string.Empty;
    private (int At, int Bars)? repeat;   // play pattern: the bars that repeat; null: the whole take repeats
    private bool patternMode;
    private SequenceFile? playedAlone;   // the sequence of the pattern that plays alone (Pattern), whose bar 1 is the pattern; null while the playlist plays
    private SequencerUser? user;
    private long playVersion;

    /// <summary>Creates the workspace for a sequence file of the project.</summary>
    /// <param name="session">The open project (builds and plays the block that reads the file).</param>
    /// <param name="path">The full path of the sequence file.</param>
    public SequencerView(StudioSession session, string path)
        : this(session, path, null)
    {
    }

    /// <summary>Creates the workspace for a sequence that is kept in a song: it is played by its own block, and nothing is looked for or saved.</summary>
    /// <param name="session">The open project.</param>
    /// <param name="keptBy">Gives the block with the text of the song as it is now, or null when it is gone.</param>
    internal SequencerView(StudioSession session, Func<SequencerUser?> keptBy)
        : this(session, string.Empty, keptBy ?? throw new ArgumentNullException(nameof(keptBy)))
    {
    }

    private SequencerView(StudioSession session, string path, Func<SequencerUser?>? keptBy)
    {
        this.keptBy = keptBy;
        this.session = session ?? throw new ArgumentNullException(nameof(session));
        this.path = path;
        rack = new RackView(this);
        playlist = new PlaylistView(this);
        playSong = ToolButton("▶ Song", "Play the playlist of the sequence (the block that reads this file), again and again", () => _ = PlayAsync(false));
        playPattern = ToolButton("▶ Pattern", "Play the chosen pattern alone, again and again (it need not be on the playlist)", () => _ = PlayAsync(true));
        stop = ToolButton("■ Stop", "Stop the loop player (Space plays and stops)", StopPlaying);
        Button addChannel = ToolButton("+ Channel", "Add a channel to the rack", () => { });
        addChannel.Click += (_, _) => ChannelTypeMenu(addChannel);
        Button addPattern = ToolButton("+ Pattern", "Make a new empty pattern", () => Edit(s => SequenceEdits.AddPattern(s, "pattern", 1), "Added a pattern."));
        Button fewer = ToolButton("-", "One bar fewer in the chosen pattern", () => ChangeBars(-1));
        Button more = ToolButton("+", "One bar more in the chosen pattern", () => ChangeBars(1));
        Button fit = ToolButton("Fit", "Put the whole song of the playlist in view", FitPlaylist);
        System.Windows.Automation.AutomationProperties.SetName(addChannel, "Add a channel");
        System.Windows.Automation.AutomationProperties.SetName(addPattern, "Add a pattern");
        System.Windows.Automation.AutomationProperties.SetName(fewer, "Fewer bars");
        System.Windows.Automation.AutomationProperties.SetName(more, "More bars");

        StackPanel bar = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 6, 6, 2) };
        foreach (UIElement e in new UIElement[] { playSong, playPattern, stop, buildBar, Spacer(), addChannel, addPattern, Spacer(), Label("Bars"), fewer, barsText, more, Spacer(), fit, statusText })
            bar.Children.Add(e);
        barsText.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        statusText.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        errorText.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        buildBar.SetResourceReference(ForegroundProperty, "Accent");
        System.Windows.Automation.AutomationProperties.SetName(buildBar, "Build progress");
        System.Windows.Automation.AutomationProperties.SetName(statusText, "Sequencer status");
        System.Windows.Automation.AutomationProperties.SetName(tabs, "Patterns");

        ScrollViewer rackScroll = new() { Content = rack, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        playlistScroll = new() { Content = playlist, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid grid = new();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 60 });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(5) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 60 });
        Place(grid, bar, 0);
        BuildLanesStrip();
        StackPanel notices = new();
        notices.Children.Add(errorText);
        notices.Children.Add(lanesStrip);
        Place(grid, notices, 1);
        Place(grid, tabs, 2);
        Place(grid, rackScroll, 3);
        GridSplitter split = new() { HorizontalAlignment = HorizontalAlignment.Stretch, Height = 5, ResizeDirection = GridResizeDirection.Rows };
        split.SetResourceReference(BackgroundProperty, "Line");
        Place(grid, split, 4);
        Place(grid, playlistScroll, 5);
        grid.SetResourceReference(Panel.BackgroundProperty, "Back");
        Content = grid;
        System.Windows.Automation.AutomationProperties.SetName(this, "Sequencer");

        playTimer.Tick += (_, _) => PlayTick();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) return;
            rack.PlayMoved();   // the ticks while another tab was in front moved nothing on screen
            playlist.MoveHead();
        };
        liveTimer.Tick += (_, _) =>
        {
            liveTimer.Stop();
            if (player.Playing && text != playedText) _ = PlayAsync(patternMode, live: true);   // a change is built while it plays, and the sound is swapped where it is
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None && e.OriginalSource is not TextBox)
            {
                if (player.Playing || buildCancel is not null) StopPlaying();
                else _ = PlayAsync(patternMode);
                e.Handled = true;
            }
        };
        Unloaded += (_, _) => StopPlaying();
        UpdateTransport();
    }

    /// <summary>Raised with the whole new text of the file and what changed, after an edit in the workspace.</summary>
    public event Action<string, string>? Edited;

    /// <summary>Raised with a line for the status bar.</summary>
    public event Action<string>? StatusChanged;

    /// <summary>Raised when a channel was clicked in the rack: the live keys play it.</summary>
    public event Action<string>? ChannelChosen;

    /// <summary>Gets the channel that was clicked last, or null; it can be gone from the sequence since.</summary>
    internal string? ChosenChannel { get; private set; }

    private void ChooseChannel(string name)
    {
        if (ChosenChannel == name) return;
        ChosenChannel = name;
        rack.InvalidateVisual();
        ChannelChosen?.Invoke(name);
    }

    /// <summary>Gets or sets what writes the file before it is built (the loop player plays the file as it is on disk); false when it could not be saved.</summary>
    public Func<Task<bool>>? SaveBeforePlay { get; set; }

    /// <summary>Gets or sets the output device of the loop player.</summary>
    public string OutputDeviceId { get; set; } = AudioDevices.Default;

    /// <summary>Gets the sequence as the workspace shows it, or null when the text cannot be read.</summary>
    public SequenceFile? Sequence { get; private set; }

    /// <summary>Gets the error of a text that cannot be read, or an empty text.</summary>
    public string Error { get; private set; } = string.Empty;

    /// <summary>Gets the chosen pattern (the one the rack shows), or null.</summary>
    public string? Pattern { get; private set; }

    /// <summary>Gets the playlist clip that is chosen (Delete removes it), or -1.</summary>
    public int ChosenClip { get; internal set; } = -1;

    /// <summary>Gets where the loop player is, as a song bar from 1 (with the fraction), or null while nothing plays.</summary>
    public double? PlayBar { get; private set; }

    /// <summary>Gets the quarter beats per bar of the song that plays the sequence (4 until one is found).</summary>
    public double BeatsPerBar { get; private set; } = 4;

    internal int Sixteenths => SequenceSteps.PerBar(BeatsPerBar);

    /// <summary>Shows a text of the file (after an edit, an undo, typing in the Text view); a text that cannot be read shows its error and nothing can be edited.</summary>
    /// <param name="next">The text.</param>
    public void Show(string next)
    {
        text = next ?? string.Empty;
        try
        {
            Sequence = SequenceFile.Parse(text);
            Error = string.Empty;
        }
        catch (AmpleException ex)
        {
            Sequence = null;
            Error = ex.Message;
        }

        if (Sequence is { } seq)
        {
            if (Pattern is null || seq.Patterns.All(p => p.Name != Pattern)) Pattern = seq.Patterns.FirstOrDefault()?.Name;
            if (ChosenClip >= seq.Clips.Count) ChosenClip = -1;
            IReadOnlyList<string> problems = SequenceReads.Check(seq);
            errorText.Text = problems.Count == 0 ? string.Empty : "The engine would say: " + string.Join("; ", problems.Take(3)) + ".";
        }
        else
        {
            errorText.Text = Error + " Fix it in the Text view (the tab at the bottom); the sequencer shows the file again when it reads.";
        }

        errorText.Visibility = errorText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowTabs();
        rack.Refresh();
        playlist.Refresh();
        LookForLanes();
        ShowLanes();
        UpdateTransport();
        if (player.Playing && text != playedText)
        {
            liveTimer.Stop();
            liveTimer.Start();
        }
    }

    /// <summary>Chooses the pattern the rack shows.</summary>
    /// <param name="name">The pattern.</param>
    public void ChoosePattern(string name)
    {
        if (Sequence?.Patterns.Any(p => p.Name == name) != true) return;
        string? before = Pattern;
        Pattern = name;
        ShowTabs();
        rack.Refresh();
        playlist.InvalidateVisual();
        UpdateTransport();
        // Pattern plays alone: the new tab is built alone and swapped in where the sound is, as the web does (Z24); a seamless swap at the loop return is Fuse (Z3/Z4)
        switch (PatternSwitch(patternMode, player.Playing, buildCancel is not null, before, name))
        {
            case PatternSwitchAction.SwapWhilePlaying: _ = PlayAsync(true, live: true); break;
            case PatternSwitchAction.BuildAgain: _ = PlayAsync(true); break;
        }
    }

    /// <summary>What a change of the pattern tab does to the loop player.</summary>
    public enum PatternSwitchAction
    {
        /// <summary>Nothing: the playlist plays, nothing plays, or the tab did not change.</summary>
        None,

        /// <summary>The new pattern is built alone and swapped in while the old one keeps playing.</summary>
        SwapWhilePlaying,

        /// <summary>A build of the old pattern was on its way and nothing plays yet: build the new one instead.</summary>
        BuildAgain,
    }

    /// <summary>The rule of Z24: only Pattern (a pattern alone) follows the tab; Song plays the playlist, which a tab does not change.</summary>
    /// <param name="patternMode">Whether the last Play was Pattern.</param>
    /// <param name="playing">Whether the loop player sounds.</param>
    /// <param name="building">Whether a build for the player is on its way.</param>
    /// <param name="before">The tab before.</param>
    /// <param name="after">The tab now.</param>
    /// <returns>What to do.</returns>
    public static PatternSwitchAction PatternSwitch(bool patternMode, bool playing, bool building, string? before, string after) =>
        !patternMode || before == after ? PatternSwitchAction.None
        : playing ? PatternSwitchAction.SwapWhilePlaying
        : building ? PatternSwitchAction.BuildAgain
        : PatternSwitchAction.None;

    /// <summary>Stops the loop player (the document is closed, or the person pressed Stop).</summary>
    public void StopPlaying()
    {
        playVersion++;
        buildCancel?.Cancel();
        buildCancel = null;
        liveTimer.Stop();
        playTimer.Stop();
        player.Stop();
        playStream?.Dispose();
        playStream = null;
        PlayBar = null;
        playedAlone = null;
        buildBar.Visibility = Visibility.Collapsed;
        buildBar.IsIndeterminate = false;
        rack.InvalidateVisual();
        playlist.InvalidateVisual();
        UpdateTransport();
    }

    /// <summary>
    /// Makes an edit of the sequence (<see cref="SequenceEdits"/>); the new text goes to <see cref="Edited"/>. A refused edit only says why. A pattern the edit chooses
    /// (a new one, a renamed one) is the one the rack shows.
    /// </summary>
    /// <param name="edit">The edit, on the text as it is now.</param>
    /// <param name="done">What it did, for the status bar and Undo.</param>
    internal void Edit(Func<string, SongEditResult> edit, string done)
    {
        if (Sequence is null) { Say("The file cannot be read: fix it in the Text view first."); return; }
        SongEditResult made = edit(text);
        if (!made.Ok) { Say(made.Error!); return; }
        if (made.Text != text) Edited?.Invoke(made.Text!, done);
        if (made.Selection is { Kind: "pattern", Names: [string chosen] }) ChoosePattern(chosen);
    }

    internal void Say(string line)
    {
        statusText.Text = line;
        StatusChanged?.Invoke(line);
    }

    internal static Color ColorOf(string? text, int index)
    {
        string hex = string.IsNullOrWhiteSpace(text) ? Palette[Math.Abs(index) % Palette.Length] : text.Trim();
        if (hex.Length == 7 && hex[0] == '#' && uint.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
            return StudioTheme.Rgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        return ColorOf(null, index);
    }

    internal Color PatternColor(string name)
    {
        if (Sequence is not { } seq) return ColorOf(null, 0);
        int index = seq.Patterns.ToList().FindIndex(p => p.Name == name);
        return ColorOf(index >= 0 ? seq.Patterns[index].Color : null, Math.Max(0, index));
    }

    internal void RenameChannel(string name)
    {
        if (Ask("Rename the channel", "Letters, digits, - and _; the rows of every pattern follow.", "Rename", ("name", "Name", name)) is not { } values) return;
        string to = values["name"].Trim();
        Edit(s => SequenceEdits.RenameChannel(s, name, to), $"Renamed the channel {name} to {to}.");
    }

    /// <summary>Gives the text of the row of a channel in a pattern (empty when it has none).</summary>
    internal string RowOf(string channel, string pattern) =>
        Sequence?.Patterns.FirstOrDefault(p => p.Name == pattern) is { } p && Sequence is { } seq ? p.Rows.GetValueOrDefault(channel, seq.RowsOf(p).GetValueOrDefault(channel, string.Empty)) : string.Empty;

    /// <summary>Opens the piano roll of a channel (I1); a row that holds no notes says how it is edited.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="pattern">The pattern, or null for the chosen one.</param>
    internal RowRollWindow? OpenRoll(string channel, string? pattern = null)
    {
        pattern ??= Pattern;
        if (Sequence?.Channels.FirstOrDefault(c => c.Name == channel) is not { } found || pattern is null) return null;
        if (RowRoll.WhyNot(found, RowOf(channel, pattern)) is { } why) { Say(why); return null; }
        RowRollWindow window = new(this, channel, pattern) { Owner = Window.GetWindow(this) };
        window.Show();
        return window;
    }

    internal void EditRow(string channel)
    {
        if (Sequence is not { } seq || Pattern is null || seq.Patterns.FirstOrDefault(p => p.Name == Pattern) is not { } p) return;
        string row = p.Rows.GetValueOrDefault(channel, seq.RowsOf(p).GetValueOrDefault(channel, string.Empty));
        string hint = seq.Channels.FirstOrDefault(c => c.Name == channel)?.Type == "drum"
            ? "Steps per bar, bars split by | (. off, x hit, X accent, o open; 12, 24 or 32 steps are triplets or thirty-seconds). Empty removes the row."
            : "Notes as bar:beat:length:pitch:velocity (1:0:1:60:100), or a formula that starts with =. Empty removes the row.";
        if (Ask($"Row of {channel} in {Pattern}", hint, "Apply", ("row", "Row", row)) is not { } values) return;
        string pattern = Pattern;
        Edit(s => SequenceEdits.SetRow(s, pattern, channel, values["row"]), $"Changed the row of {channel} in {pattern}.");
    }

    private Dictionary<string, string>? Ask(string title, string hint, string apply, params (string Key, string Label, string Value)[] fields) =>
        ToolForm.Ask(Window.GetWindow(this), title, hint, apply, [.. fields.Select(f => new ToolField(f.Key, f.Label, f.Value))]);

    /// <summary>Gets a value indicating whether the loop player plays, or builds what it will play.</summary>
    internal bool SoundsOrBuilds => player.Playing || buildCancel is not null;

    /// <summary>Plays a pattern alone in a loop, or stops what plays.</summary>
    /// <param name="pattern">The pattern.</param>
    internal void TogglePattern(string pattern)
    {
        if (SoundsOrBuilds)
        {
            StopPlaying();
            return;
        }

        ChoosePattern(pattern);
        // fire-and-forget-ok: PlayAsync says why a pattern cannot be played
        _ = PlayAsync(true);
    }

    /// <summary>Where a pattern is while it plays: its bar from 0 with the fraction, or null when another one plays or nothing does.</summary>
    /// <param name="pattern">The pattern.</param>
    /// <returns>The place.</returns>
    internal double? PatternPlace(string pattern) =>
        PlayBar is { } at && (playedAlone ?? Sequence) is { } heard && SequenceReads.PlayingAt(heard, at) is { } now && now.Pattern == pattern ? now.PatternBar : null;

    private void ChangeBars(int by)
    {
        if (Pattern is { } chosen) ChangeBarsOf(chosen, by);
    }

    /// <summary>Makes a pattern longer or shorter.</summary>
    /// <param name="pattern">The pattern.</param>
    /// <param name="by">The bars that come or go.</param>
    internal void ChangeBarsOf(string pattern, int by)
    {
        if (Sequence?.Patterns.FirstOrDefault(p => p.Name == pattern) is not { } p) return;
        string name = p.Name;
        int bars = Math.Clamp(p.Bars + by, 1, 999);
        Edit(s => SequenceEdits.SetPattern(s, name, bars), $"{name} is {bars} bar(s) long.");
    }

    private void ChannelTypeMenu(FrameworkElement anchor)
    {
        ContextMenu menu = new() { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        foreach (string type in SequenceFile.Types)
        {
            MenuItem item = new() { Header = type };
            item.Click += (_, _) => Edit(s => SequenceEdits.AddChannel(s, type, type), $"Added a {type} channel.");
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
    }

    private void ShowTabs()
    {
        tabs.Children.Clear();
        if (Sequence is not { } seq)
        {
            barsText.Text = string.Empty;
            return;
        }

        foreach (SeqPattern p in seq.Patterns)
        {
            string name = p.Name;
            // the tab shows a small picture of the pattern's notes, as on the web
            StackPanel face = new() { Orientation = Orientation.Horizontal };
            face.Children.Add(new TextBlock { Text = p.From.Length > 0 ? name + " ← " + p.From : name, VerticalAlignment = VerticalAlignment.Center });
            if (PatternThumb.Picture(PatternThumb.Notes(seq.RowsOf(p).Values, p.Bars, BeatsPerBar), PatternColor(name)) is { } thumb)
            {
                face.Children.Add(new Image { Source = thumb, Width = 48, Height = 12, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            }

            ToggleButton tab = new()
            {
                Content = face,
                IsChecked = name == Pattern,
                Margin = new Thickness(0, 0, 4, 2),
                Padding = new Thickness(8, 2, 8, 2),
                BorderThickness = new Thickness(0, 0, 0, 3),
                BorderBrush = new SolidColorBrush(PatternColor(name)),
                ToolTip = $"{name}: {p.Bars} bar(s). Right-click to rename, copy or delete.",
            };
            System.Windows.Automation.AutomationProperties.SetName(tab, "Pattern " + name);
            tab.Click += (_, _) => ChoosePattern(name);
            ContextMenu menu = new();
            ThingMenu.Keep(menu, "sequencer-pattern");
            menu.Items.Add(MenuItemOf("Rename…", () => RenamePattern(name)));
            menu.Items.Add(MenuItemOf("Duplicate", () => Edit(s => SequenceEdits.DuplicatePattern(s, name), $"Copied {name}.")));
            // I1: a variation keeps only what differs from its base; flattening makes the variations patterns of their own
            menu.Items.Add(MenuItemOf("Variation", () => Edit(s => SequenceEdits.AddVariation(s, name), $"A variation of {name}: change only what differs.")));
            if (SequenceReads.VariationsOf(seq, name).Count > 0)
            {
                menu.Items.Add(MenuItemOf("Flatten its variations", () => Edit(s => SequenceEdits.FlattenVariations(s, name), $"The variations of {name} are patterns of their own now.")));
            }

            menu.Items.Add(MenuItemOf("Place at the end of the playlist", () =>
                Edit(s => SequenceEdits.AddClip(s, name, SequenceReads.SongBars(seq) + (seq.Clips.Count == 0 ? 0 : 1)), $"Placed {name} on the playlist.")));
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuItemOf("Delete…", () => DeletePattern(name)));
            tab.ContextMenu = menu;
            tabs.Children.Add(tab);
        }

        barsText.Text = seq.Patterns.FirstOrDefault(p => p.Name == Pattern) is { } chosen ? chosen.Bars.ToString(CultureInfo.InvariantCulture) + (chosen.Bars == 1 ? " bar" : " bars") : "-";
    }

    private void RenamePattern(string name)
    {
        if (Ask("Rename the pattern", "Letters, digits, - and _; its clips and variations follow.", "Rename", ("name", "Name", name)) is not { } values) return;
        string to = values["name"].Trim();
        Edit(s => SequenceEdits.RenamePattern(s, name, to), $"Renamed the pattern {name} to {to}.");
    }

    private void DeletePattern(string name)
    {
        if (Sequence is not { } seq) return;
        IReadOnlySet<string> family = SequenceEdits.PatternFamily(seq, name);
        int clips = seq.Clips.Count(c => family.Contains(c.Pattern));
        string more = (family.Count > 1 ? $" with its variation(s) {string.Join(", ", family.Where(n => n != name))}" : string.Empty)
            + (clips > 0 ? $" and {clips} clip(s) of the playlist" : string.Empty);
        if (!StudioMessage.Confirm(Window.GetWindow(this), "Delete a pattern", $"Delete the pattern {name}{more}? Undo brings it back.", "OK", "Cancel")) return;
        Edit(s => SequenceEdits.DeletePattern(s, name), $"Deleted the pattern {name}.");
    }

    private void FitPlaylist()
    {
        if (Sequence is not { } seq) return;
        double room = Math.Max(200, playlistScroll.ViewportWidth - PlaylistView.LabelWidth - 12);
        playlist.BarWidth = Math.Clamp(room / (SequenceReads.SongBars(seq) + 1), 6, 120);
        playlistScroll.ScrollToHorizontalOffset(0);
    }

    // ---- the loop player ----

    private async Task PlayAsync(bool pattern, bool live = false)
    {
        if (Sequence is not { } seq) { Say("The file cannot be read: nothing to play."); return; }
        (int At, int Bars)? range = null;
        (string Name, string Value)? alone = null;   // Pattern: the pattern alone, as the web does (issue 238); it needs no place on the playlist
        SequenceFile? aloneSeq = null;
        if (pattern)
        {
            if (Pattern is null || SequenceEdits.IsolatePattern(text, Pattern) is not { Ok: true, Text: { } isolated }) { Say("Choose a pattern first."); return; }
            alone = ("sequence", isolated);
            aloneSeq = SequenceFile.Parse(isolated);
            range = (1, aloneSeq.Clips[0].Bars);
        }

        long mine = ++playVersion;
        buildCancel?.Cancel();
        CancellationTokenSource cancel = new();
        buildCancel = cancel;
        patternMode = pattern;
        buildBar.Visibility = Visibility.Visible;
        buildBar.IsIndeterminate = true;
        UpdateTransport();
        try
        {
            if (SaveBeforePlay is { } save && !await save()) { Say("The file could not be written, so it is not built."); return; }
            if (mine != playVersion) return;
            string root = session.ProjectRoot, file = path;
            Func<string, Ample.Language.AmpleDocument> parse = session.Parse;
            SequencerUser? found = keptBy is { } own
                ? own()
                : await Task.Run(() => SequencerSongs.Find(SequencerSongs.OnDisk(root), parse, root, file, new PhysicalFileSystem()), cancel.Token);
            if (mine != playVersion) return;
            if (found is null && keptBy is not null) { Say("The block of this sequence is not in the song any more."); return; }
            if (found is null) { Say("No song of the project has a sequencer block that reads this file: add one (file " + session.RelativePath(path) + ")."); return; }
            UseBlock(found);
            BeatsPerBar = found.BeatsPerBar;
            string builtText = text;
            Say($"Building {found.Block} of {Path.GetFileName(found.SongPath)}…");
            (WaveSource? sound, string message) = await Task.Run(() => session.BuildBlockAsync(found.SongPath, found.SongText, found.Block, cancel.Token, draft: alone), cancel.Token);
            if (mine != playVersion) return;
            if (sound is null) { Say(message); return; }
            Stream stream = await Task.Run(() => session.OpenBlockSound(sound, cancel.Token), cancel.Token);
            if (mine != playVersion)
            {
                stream.Dispose();
                return;
            }

            TimeSpan from = live && player.Loaded ? player.Position : (range ?? rulerRange) is { } r ? TimeSpan.FromSeconds(found.SecondsAt(r.At)) : TimeSpan.Zero;
            player.Stop();
            playStream?.Dispose();
            playStream = stream;
            player.DeviceId = OutputDeviceId;
            player.Play(stream, from);
            repeat = range ?? rulerRange;   // I1: a range dragged on the ruler repeats while the playlist plays
            playedAlone = aloneSeq;
            playedText = builtText;
            playTimer.Start();
            string what = range is { } rr ? $"{Pattern} alone ({rr.Bars} bar(s))" : found.Block;
            Say(live ? "The change plays now." : $"Playing {what} again and again. Space stops.");
        }
        catch (OperationCanceledException)
        {
            // a newer play or Stop
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or AmpleException or InvalidDataException
            or FormatException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            if (mine == playVersion) Say("Could not play the sequence: " + ex.Message);
        }
        finally
        {
            if (mine == playVersion)
            {
                if (ReferenceEquals(buildCancel, cancel)) buildCancel = null;
                buildBar.Visibility = Visibility.Collapsed;
                buildBar.IsIndeterminate = false;
                UpdateTransport();
            }

            cancel.Dispose();
        }
    }

    private void PlayTick()
    {
        if (user is not { } u || !player.Loaded) { playTimer.Stop(); return; }
        double seconds = player.Position.TotalSeconds, length = player.Length.TotalSeconds;
        if (repeat is { } r)
        {
            double start = u.SecondsAt(r.At), end = Math.Min(length, u.SecondsAt(r.At + r.Bars));
            if (seconds >= end - 0.005 || seconds < start - 0.05)
            {
                if (!player.Playing) player.Resume();   // before the seek: a finished take resumes at its start
                player.Position = TimeSpan.FromSeconds(start);
                seconds = start;
            }
        }
        else if (!player.Playing && seconds >= length - 0.05)
        {
            player.Position = TimeSpan.Zero;   // the playlist repeats
            seconds = 0;
            player.Resume();
        }

        TickTo(u.BarAt(seconds));
    }

    /// <summary>What a tick of the player does at a song bar (internal for the tests: the player itself needs a sound device).</summary>
    /// <param name="bar">The song bar that plays now, from 1.</param>
    internal void TickTo(double bar)
    {
        if (PlayBar is { } was && Math.Abs(was - bar) < 1e-6) return;
        PlayBar = bar;
        if (!IsVisible) return;   // another tab is in front: the audio goes on, the views catch up when they are shown (IsVisibleChanged)
        rack.PlayMoved();
        playlist.MoveHead();   // only the playhead layer: a full draw of every clip, label and brush 30 times a second made playing lag (perf review)
    }

    /// <summary>Shows the playhead at a song bar without playing (the picture mode): the lights and the line as they are while that bar plays.</summary>
    /// <param name="bar">The song bar, from 1.</param>
    public void ShowPlayheadForPicture(double bar)
    {
        PlayBar = Math.Max(1, bar);
        rack.PlayMoved();
        playlist.MoveHead();   // as a tick of the player does
    }

    /// <summary>The playlist view, for a test.</summary>
    internal PlaylistView PlaylistForTest => playlist;

    /// <summary>Gets the cards and rows of the channels, for the tests.</summary>
    internal RackView RackForTest => rack;

    /// <summary>Clicks a step of a drum channel in the chosen pattern, as the mouse does (bar and step from 0).</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="bar">The bar of the pattern.</param>
    /// <param name="step">The step in the bar.</param>
    public void ClickStep(string channel, int bar, int step)
    {
        if (Pattern is not { } pattern) return;
        int sixteenths = Sixteenths;
        Edit(s => SequenceEdits.ToggleStep(s, pattern, channel, bar, step, sixteenths), $"Step {step + 1} of bar {bar + 1} of {channel} in {pattern}.");
    }

    internal void SeekBar(double bar)
    {
        if (user is not { } u || !player.Loaded) return;
        player.Position = TimeSpan.FromSeconds(u.SecondsAt(Math.Max(1, bar)));
        PlayTick();
    }

    private void UpdateTransport()
    {
        bool readable = Sequence is not null;
        bool busy = buildCancel is not null;
        playSong.IsEnabled = readable && !busy;
        playPattern.IsEnabled = readable && !busy;
        stop.IsEnabled = busy || player.Loaded;
    }

    // ---- small builders ----

    private static Button ToolButton(string content, string tip, Action run)
    {
        Button b = new() { Content = content, ToolTip = tip, Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(8, 2, 8, 2) };
        System.Windows.Automation.AutomationProperties.SetName(b, content.TrimStart('▶', '■', '+', ' ').Trim() is { Length: > 0 } n ? n : tip);
        b.Click += (_, _) => run();
        return b;
    }

    internal static MenuItem MenuItemOf(string header, Action run)
    {
        MenuItem item = new() { Header = header };
        item.Click += (_, _) => run();
        return item;
    }

    private static TextBlock Label(string content)
    {
        TextBlock t = new() { Text = content, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return t;
    }

    private static Border Spacer() => new() { Width = 14 };

    private static void Place(Grid grid, UIElement element, int row)
    {
        Grid.SetRow(element, row);
        grid.Children.Add(element);
    }

    /// <summary>The channel rack: a card per channel (light, colour, name, type, mute) and its row of the chosen pattern on the same line.</summary>
    internal sealed partial class RackView : FrameworkElement
    {
        internal const double CardWidth = 190;
        internal const double RowHeight = 30;
        private static readonly Brush Back = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x1E, 0x1E, 0x1E)));
        private static readonly Brush Card = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x2D, 0x2D, 0x30)));
        private static readonly Brush Cell = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x33, 0x33, 0x37)));
        private static readonly Brush CellBeat = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x3F, 0x3F, 0x46)));
        private static readonly Brush Text = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xF1, 0xF1, 0xF1)));
        private static readonly Brush Dim = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x9D, 0x9D, 0x9D)));
        private static readonly Brush LightOff = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x3F, 0x3F, 0x46)));
        private static readonly Brush LightOn = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x6F, 0xE0, 0x7F)));
        private static readonly Brush NoSoundInk = Frozen(new SolidColorBrush(StudioMaterials.Amber));
        private static readonly Brush MuteOn = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xE8, 0x50, 0x5B)));
        private static readonly Pen Head = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0xF1, 0xF1, 0xF1)), 2));
        private static readonly Pen BarLine = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x6A, 0x6A, 0x75)), 1));
        private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        private readonly SequencerView owner;
        private long litStep = -1;   // the step under the playhead when the rack was last drawn (-1: none)

        public RackView(SequencerView owner)
        {
            this.owner = owner;
            Focusable = true;
            HorizontalAlignment = HorizontalAlignment.Left;
            VerticalAlignment = VerticalAlignment.Top;
            ClipToBounds = true;
            System.Windows.Automation.AutomationProperties.SetName(this, "Channel rack");
            AllowDrop = true;   // I1: a sound of the project dropped on a channel replaces what it plays
        }

        protected override void OnDragOver(DragEventArgs e)
        {
            base.OnDragOver(e);
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        protected override void OnDrop(DragEventArgs e)
        {
            base.OnDrop(e);
            e.Handled = true;
            if (owner.Sequence is not { } seq || e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files) return;
            int channel = (int)(e.GetPosition(this).Y / RowHeight);
            if (channel < 0 || channel >= seq.Channels.Count)
            {
                owner.Say("Drop a sound on a channel to make it play that sound.");
                return;
            }

            owner.DropOnChannel(seq.Channels[channel].Name, files[0]);
        }

        /// <summary>Gets the width of one step cell for the chosen pattern.</summary>
        internal double StepWidth => Steps <= 32 ? 22 : Steps <= 64 ? 16 : 11;

        private int Steps => Chosen is { } p ? p.Bars * owner.Sixteenths : owner.Sixteenths;

        private SeqPattern? Chosen => owner.Sequence?.Patterns.FirstOrDefault(p => p.Name == owner.Pattern);

        /// <summary>Gets the step cells of a channel in the chosen pattern as (bar, step, rectangle), for the clicks and the tests.</summary>
        internal IEnumerable<(int Bar, int Step, Rect Box)> Cells(int channel)
        {
            if (owner.Sequence is not { } seq || Chosen is not { } p || channel < 0 || channel >= seq.Channels.Count) yield break;
            IReadOnlyList<string> bars = SequenceSteps.BarsOfRow(seq.RowsOf(p).GetValueOrDefault(seq.Channels[channel].Name), p.Bars, owner.Sixteenths);
            double barWidth = owner.Sixteenths * StepWidth, y = channel * RowHeight;
            for (int b = 0; b < bars.Count; b++)
            {
                double w = barWidth / bars[b].Length;
                for (int s = 0; s < bars[b].Length; s++) yield return (b, s, new Rect(CardWidth + (b * barWidth) + (s * w), y + 3, Math.Max(2, w - 2), RowHeight - 7));
            }
        }

        public void Refresh()
        {
            int channels = owner.Sequence?.Channels.Count ?? 0;
            Width = CardWidth + (Chosen is { } p ? p.Bars * owner.Sixteenths * StepWidth : 0) + 16;
            Height = Math.Max(RowHeight * 2, (channels * RowHeight) + 8);
            litStep = -1;
            InvalidateVisual();
        }

        // the lights and the line only redraw when the step under the playhead changes
        public void PlayMoved()
        {
            long step = owner.PlayBar is { } bar ? (long)Math.Floor(bar * owner.Sixteenths) : -1;   // a number, not a text: no string per tick
            if (step == litStep) return;
            litStep = step;
            InvalidateVisual();
        }

        protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new DrawnViewPeer(this, "SequencerRack");

        protected override void OnRender(DrawingContext dc)
        {
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            dc.DrawRectangle(Back, null, new Rect(0, 0, ActualWidth, ActualHeight));
            FormattedText Label(string t, Brush b, double size = 12) => new(t, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, b, dpi);
            if (owner.Sequence is not { } seq) return;
            if (seq.Channels.Count == 0)
            {
                dc.DrawText(Label("No channels yet: + Channel adds one.", Dim), new Point(10, 8));
                return;
            }

            SeqPattern? p = Chosen;
            IReadOnlyDictionary<string, string> rows = p is null ? new Dictionary<string, string>() : seq.RowsOf(p);
            SequenceFile heard = owner.playedAlone ?? seq;   // while a pattern plays alone, its bar 1 is that pattern, not the playlist's bar 1
            (int Clip, string Pattern, double PatternBar)? now = owner.PlayBar is { } at ? SequenceReads.PlayingAt(heard, at) : null;
            bool here = now is { } n && n.Pattern == p?.Name;
            IReadOnlySet<string> lit = now is { } playing ? SequenceReads.LitChannels(heard, playing.Pattern, playing.PatternBar, owner.BeatsPerBar) : new HashSet<string>();
            double barWidth = owner.Sixteenths * StepWidth;
            for (int i = 0; i < seq.Channels.Count; i++)
            {
                SeqChannel c = seq.Channels[i];
                double y = i * RowHeight;
                Color color = ColorOf(c.Get("color"), i);
                bool metal = StudioMaterials.On;
                Brush quiet = metal ? StudioMaterials.DimInkBrush : Dim;
                if (metal) StudioMaterials.Plate(dc, new Rect(0.5, y + 1, CardWidth - 7, RowHeight - 3), StudioMaterials.StripFace(null));
                else dc.DrawRectangle(Card, null, new Rect(0, y + 1, CardWidth - 6, RowHeight - 3));
                dc.DrawRectangle(Frozen(new SolidColorBrush(color)), null, new Rect(0, y + 1, 4, RowHeight - 3));
                if (c.Name == owner.ChosenChannel) dc.DrawRectangle(null, BarLine, new Rect(0.5, y + 1.5, CardWidth - 7, RowHeight - 4));   // the live keys play it
                if (metal) StudioMaterials.Led(dc, new Point(14, y + (RowHeight / 2)), 4, lit.Contains(c.Name) ? StudioMaterials.Green : null);
                else dc.DrawEllipse(lit.Contains(c.Name) ? LightOn : LightOff, null, new Point(14, y + (RowHeight / 2)), 4, 4);
                dc.DrawText(Label(c.Name, Text), new Point(24, y + 6));
                if (SequencerChannels.NoSound(c) is { } none)
                {
                    FormattedText mark = Label(none.Mark, NoSoundInk, 10);   // in the place of the type, against the M
                    dc.DrawText(mark, new Point(CardWidth - 36 - mark.Width, y + 8));
                }
                else dc.DrawText(Label(c.Type, quiet, 10), new Point(CardWidth - 74, y + 8));
                bool muted = SequenceReads.IsMuted(c);
                Rect mute = MuteBox(i);
                if (metal) StudioMaterials.Key(dc, mute, muted ? StudioMaterials.Amber : null);
                else dc.DrawRectangle(muted ? MuteOn : Cell, null, mute);
                dc.DrawText(Label("M", metal ? StudioMaterials.KeyInk(muted) : muted ? Text : Dim, 10), new Point(mute.X + 4, mute.Y + 1));
                if (p is null) continue;
                string row = rows.GetValueOrDefault(c.Name, string.Empty);
                if (c.Type == "drum")
                {
                    Brush hit = Frozen(new SolidColorBrush(color));
                    foreach ((int bar, int step, Rect box) in Cells(i))
                    {
                        string steps = SequenceSteps.BarsOfRow(row, p.Bars, owner.Sixteenths)[bar];
                        char ch = Shown(i, bar, step, steps[step]);
                        bool beat = steps.Length % 4 == 0 && step % (steps.Length / 4) == 0;
                        if (metal)
                        {
                            StudioMaterials.Step(dc, box, SequenceSteps.IsHit(ch) ? color : null, beat);
                            if (ch == 'X') dc.DrawRoundedRectangle(null, Head, box, 2, 2);
                        }
                        else dc.DrawRectangle(SequenceSteps.IsHit(ch) ? hit : beat ? CellBeat : Cell, ch == 'X' ? Head : null, box);
                        if (ch == 'o') dc.DrawEllipse(Back, null, new Point(box.X + (box.Width / 2), box.Y + (box.Height / 2)), box.Width / 4, box.Height / 4);
                    }
                }
                else
                {
                    Rect strip = new(CardWidth, y + 3, Math.Max(10, p.Bars * barWidth - 2), RowHeight - 7);
                    if (metal) StudioMaterials.Display(dc, strip);
                    else dc.DrawRectangle(Cell, null, strip);
                    IReadOnlyList<(int Bar, double Beat, double Length, int Pitch, int Velocity)> notes = SequenceReads.NotesOf(row);
                    if (notes.Count > 0)
                    {
                        int low = notes.Min(x => x.Pitch), high = notes.Max(x => x.Pitch);
                        Brush noteBrush = Frozen(new SolidColorBrush(color));
                        double beatWidth = barWidth / owner.BeatsPerBar;
                        foreach ((int bar, double beat, double length, int pitch, _) in notes.Where(x => x.Bar >= 1 && x.Bar <= p.Bars))
                        {
                            double ny = high == low ? strip.Y + (strip.Height / 2) - 2 : strip.Y + 1 + ((strip.Height - 5) * (high - pitch) / (high - low));
                            dc.DrawRectangle(noteBrush, null, new Rect(CardWidth + ((bar - 1) * barWidth) + (beat * beatWidth), ny, Math.Max(2, length * beatWidth - 1), 4));
                        }
                    }
                    else
                    {
                        string shown = row.Length == 0 ? "no notes in this pattern: double-click to write them" : row;
                        dc.DrawText(Label(shown.Length > 90 ? shown[..90] + "…" : shown, Dim, 10), new Point(CardWidth + 6, y + 8));
                    }
                }
            }

            if (p is null) return;
            double bottom = seq.Channels.Count * RowHeight;
            for (int b = 1; b < p.Bars; b++) dc.DrawLine(BarLine, new Point(CardWidth + (b * barWidth) - 1, 0), new Point(CardWidth + (b * barWidth) - 1, bottom));
            if (here && now is { } head)
            {
                double x = CardWidth + (head.PatternBar * barWidth);
                dc.DrawLine(Head, new Point(x, 0), new Point(x, bottom));   // the playhead over every row
            }
        }

        /// <summary>What the tip of a card says: why its channel is silent, or null.</summary>
        /// <param name="at">The place of the mouse.</param>
        internal string? TipAt(Point at)
        {
            int channel = (int)(at.Y / RowHeight);
            return at.X < CardWidth && owner.Sequence is { } seq && channel >= 0 && channel < seq.Channels.Count ? SequencerChannels.NoSound(seq.Channels[channel])?.Tip : null;
        }

        private static Rect MuteBox(int channel) => new(CardWidth - 30, (channel * RowHeight) + 7, 18, 16);

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            MouseFocus.Take(this);
            if (owner.Sequence is not { } seq) return;
            Point at = e.GetPosition(this);
            int channel = (int)(at.Y / RowHeight);
            if (channel < 0 || channel >= seq.Channels.Count) return;
            SeqChannel c = seq.Channels[channel];
            e.Handled = true;
            if (MuteBox(channel).Contains(at))
            {
                bool muted = SequenceReads.IsMuted(c);
                owner.Edit(s => SequenceEdits.SetChannel(s, c.Name, [("mute", muted ? null : "on")]), muted ? $"{c.Name} plays again." : $"Muted {c.Name}.");
                return;
            }

            owner.ChooseChannel(c.Name);
            if (at.X < CardWidth)
            {
                if (e.ClickCount == 2) owner.RenameChannel(c.Name);
                return;
            }

            if (owner.Pattern is null) return;
            if (c.Type != "drum")
            {
                if (e.ClickCount == 2) owner.EditRow(c.Name);
                return;
            }

            if (RackGestures.Nectar)
            {
                BeginPaint(channel, at, right: false);
                return;
            }

            foreach ((int bar, int step, Rect box) in Cells(channel))
            {
                if (at.X < box.X - 1 || at.X > box.Right + 1) continue;
                owner.ClickStep(c.Name, bar, step);
                return;
            }
        }

        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseRightButtonUp(e);
            if (owner.Sequence is not { } seq) return;
            int channel = (int)(e.GetPosition(this).Y / RowHeight);
            if (channel < 0 || channel >= seq.Channels.Count) return;
            if (painted)
            {
                painted = false;   // the right button cleared steps: no menu after it
                e.Handled = true;
                return;
            }

            string name = seq.Channels[channel].Name;
            bool muted = SequenceReads.IsMuted(seq.Channels[channel]);
            ContextMenu menu = new() { PlacementTarget = this };
            menu.Items.Add(MenuItemOf("Edit the row as text…", () => owner.EditRow(name)));
            menu.Items.Add(MenuItemOf("Open the roll…", () => owner.OpenRoll(name)));
            menu.Items.Add(MenuItemOf("Settings…", () => owner.ChannelSettings(name)));   // I1: sample, file, set, program, level, pan
            menu.Items.Add(MenuItemOf("Hear it", () => _ = owner.HearChannelAsync(name)));   // I1: the channel on its own
            menu.Items.Add(MenuItemOf("Rename…", () => owner.RenameChannel(name)));
            menu.Items.Add(MenuItemOf("Duplicate", () => owner.Edit(s => SequenceEdits.CopyChannel(s, name), $"Copied the channel {name}.")));
            if (seq.Channels[channel].Type == "drum" && owner.Pattern is { } pattern)
            {
                MenuItem fill = new() { Header = "Fill steps" };
                foreach (int every in new[] { 2, 4, 8 })
                {
                    fill.Items.Add(MenuItemOf($"Every {every} steps", () => owner.Edit(s => SequenceEdits.FillRow(s, pattern, name, every, owner.Sixteenths), $"Filled {name} every {every} steps.")));
                }

                menu.Items.Add(fill);
            }

            string done = muted ? $"{name} plays again." : $"Muted {name}.";
            menu.Items.Add(MenuItemOf(muted ? "Unmute" : "Mute", () => owner.Edit(s => SequenceEdits.SetChannel(s, name, [("mute", muted ? null : "on")]), done)));
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuItemOf("Remove the channel", () => owner.Edit(s => SequenceEdits.RemoveChannel(s, name), $"Removed the channel {name} (Undo brings it back).")));
            ThingMenu.Open(menu, "sequencer-channel");
            e.Handled = true;
        }

        private static T Frozen<T>(T f)
            where T : Freezable
        {
            f.Freeze();
            return f;
        }
    }

    /// <summary>The playlist: a ruler with the bars, the loop and the markers, the sections as bands, and the tracks with the clips of the patterns.</summary>
    internal sealed partial class PlaylistView : FrameworkElement
    {
        internal const double LabelWidth = 40;
        internal const double RulerHeight = 20;
        internal const double SectionHeight = 18;
        internal const double TrackHeight = 30;
        internal const double EmptyTrackHeight = 20;
        private static readonly Brush Back = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x1B, 0x1B, 0x1C)));
        private static readonly Brush Ruler = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x25, 0x25, 0x26)));
        private static readonly Brush Track = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x23, 0x23, 0x25)));
        private static readonly Brush LoopBrush = Frozen(new SolidColorBrush(StudioTheme.Argb(0x60, 0x00, 0x7A, 0xCC)));
        private static readonly Brush Text = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xF1, 0xF1, 0xF1)));
        private static readonly Brush Dim = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x9D, 0x9D, 0x9D)));
        private static readonly Pen Grid = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x3F, 0x3F, 0x46)), 1));
        private static readonly Pen Chosen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0xF1, 0xF1, 0xF1)), 1.5));
        private static readonly Pen Head = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0xF1, 0xF1, 0xF1)), 2));
        private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        private readonly SequencerView owner;
        private double barWidth = 30;
        private (int Clip, bool Edge, double GrabBar, Point Start, SeqClip Origin)? drag;
        private (int At, int Track, int Bars)? dragShown;
        private (double Bar, Point Start)? rulerDrag;
        private (int At, int Bars)? rulerShown;
        private HashSet<int>? wiped;   // the clips a sweep of the right button takes away
        private Point wipedTo;
        private static readonly Brush WipeFill = Frozen(new SolidColorBrush(StudioTheme.Argb(0x90, 0xE0, 0x3A, 0x3A)));
        private static readonly Brush RangeBrush = Frozen(new SolidColorBrush(StudioTheme.Argb(0x22, 0xF2, 0xC9, 0x4C)));
        private static readonly Brush RangeEdge = Frozen(new SolidColorBrush(StudioTheme.Argb(0xC0, 0xF2, 0xC9, 0x4C)));

        public PlaylistView(SequencerView owner)
        {
            this.owner = owner;
            Focusable = true;
            HorizontalAlignment = HorizontalAlignment.Left;
            VerticalAlignment = VerticalAlignment.Top;
            ClipToBounds = true;
            System.Windows.Automation.AutomationProperties.SetName(this, "Playlist");
            AllowDrop = true;   // a sound dropped here becomes a channel, a pattern and a clip (issue 53)
            AddVisualChild(head);
        }

        /// <summary>How often the whole playlist was drawn (OnRender), for the test that playing moves only the playhead layer.</summary>
        internal int FullRenders { get; private set; }

        private readonly DrawingVisual head = new();

        /// <inheritdoc/>
        protected override int VisualChildrenCount => 1;

        /// <inheritdoc/>
        protected override Visual GetVisualChild(int index) => index == 0 ? head : throw new ArgumentOutOfRangeException(nameof(index));

        /// <summary>Moves the playhead line to the bar that plays now, without drawing the playlist again.</summary>
        public void MoveHead() => DrawHead();

        // the playhead line, in a layer over the playlist
        private void DrawHead()
        {
            using DrawingContext dc = head.RenderOpen();
            if (owner.Sequence is null || owner.PlayBar is not { } at || owner.playedAlone is not null) return;   // a pattern that plays alone is not at a place of the playlist
            double x = XOfBar(at);
            dc.DrawLine(Head, new Point(x, 0), new Point(x, ActualHeight));
        }

        /// <summary>Gets or sets the width of a bar in pixels (Fit sets it so the whole song is in view).</summary>
        public double BarWidth
        {
            get => barWidth;
            set
            {
                barWidth = Math.Clamp(value, 6, 160);
                Refresh();
            }
        }

        private int Bars => owner.Sequence is { } seq ? SequenceReads.SongBars(seq) + 8 : 16;

        public void Refresh()
        {
            Width = LabelWidth + (Bars * barWidth) + 4;
            Height = TrackTop(TrackCount + 1) + 4;
            InvalidateVisual();
        }

        private int TrackCount => owner.Sequence is { } seq ? SequenceReads.TrackCount(seq) : 4;

        private bool Used(int track) => owner.Sequence?.Clips.Any(c => c.Track == track) == true;

        // the top of a track (1-based); a track without clips is lower
        internal double TrackTop(int track)
        {
            double y = RulerHeight + SectionHeight;
            for (int t = 1; t < track; t++) y += Used(t) ? TrackHeight : EmptyTrackHeight;
            return y;
        }

        internal double TrackHeightOf(int track) => Used(track) ? TrackHeight : EmptyTrackHeight;

        private int TrackAt(double y)
        {
            for (int t = 1; t <= TrackCount + 1; t++)
            {
                if (y < TrackTop(t) + TrackHeightOf(t)) return t;
            }

            return TrackCount + 1;
        }

        internal double XOfBar(double bar) => LabelWidth + ((bar - 1) * barWidth);

        private double BarAt(double x) => ((x - LabelWidth) / barWidth) + 1;

        /// <summary>The rectangle of a clip (for the clicks and the tests).</summary>
        internal Rect ClipBox(SeqClip c) => new(XOfBar(c.At) + 1, TrackTop(c.Track) + 2, Math.Max(4, (c.Bars * barWidth) - 2), TrackHeightOf(c.Track) - 4);

        protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new DrawnViewPeer(this, "SequencerPlaylist");

        protected override void OnRender(DrawingContext dc)
        {
            FullRenders++;
            DrawHead();   // the zoom, the size or the song may have changed: the playhead layer follows
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip, w = ActualWidth, h = ActualHeight;
            FormattedText Label(string t, Brush b, double size = 11) => new(t, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, b, dpi);
            dc.DrawRectangle(Back, null, new Rect(0, 0, w, h));
            dc.DrawRectangle(Ruler, null, new Rect(0, 0, w, RulerHeight));
            if (owner.Sequence is not { } seq) return;
            int bars = Bars, every = barWidth >= 24 ? 1 : barWidth >= 12 ? 2 : barWidth >= 6 ? 4 : 8;
            if (seq.Loop is { } loop) dc.DrawRectangle(LoopBrush, null, new Rect(XOfBar(loop.At), 0, loop.Bars * barWidth, RulerHeight));
            if ((rulerShown ?? owner.RulerRange) is { } range)
            {
                // I1: the bars that repeat, over the ruler and lightly over the tracks
                dc.DrawRectangle(RangeBrush, null, new Rect(XOfBar(range.At), 0, range.Bars * barWidth, h));
                dc.DrawRectangle(RangeEdge, null, new Rect(XOfBar(range.At), RulerHeight - 3, range.Bars * barWidth, 3));
            }
            for (int b = 1; b <= bars; b++)
            {
                double x = XOfBar(b);
                dc.DrawLine(Grid, new Point(x, RulerHeight), new Point(x, h));
                if ((b - 1) % every == 0) dc.DrawText(Label(b.ToString(CultureInfo.InvariantCulture), Dim, 10), new Point(x + 3, 3));
            }

            foreach (SeqMarker m in seq.Markers)
            {
                double x = XOfBar(m.At);
                dc.DrawGeometry(Text, null, new PathGeometry([new PathFigure(new Point(x, 0), [new LineSegment(new Point(x + 8, 0), true), new LineSegment(new Point(x, 8), true)], true)]));
                dc.DrawText(Label(m.Name, Text, 10), new Point(x + 10, 3));
            }

            for (int i = 0; i < seq.Sections.Count; i++)
            {
                SeqSection s = seq.Sections[i];
                Rect band = new(XOfBar(s.At), RulerHeight + 1, s.Bars * barWidth, SectionHeight - 2);
                dc.DrawRectangle(Frozen(new SolidColorBrush(Color.FromArgb(0x70, ColorOf(s.Color, i).R, ColorOf(s.Color, i).G, ColorOf(s.Color, i).B))), null, band);
                dc.PushClip(new RectangleGeometry(band));
                dc.DrawText(Label(s.Name, Text, 10), new Point(band.X + 4, band.Y + 1));
                dc.Pop();
            }

            for (int t = 1; t <= TrackCount; t++)
            {
                double y = TrackTop(t), th = TrackHeightOf(t);
                dc.DrawRectangle(Track, null, new Rect(0, y, LabelWidth - 2, th - 1));
                dc.DrawText(Label(t.ToString(CultureInfo.InvariantCulture), Dim, 10), new Point(8, y + ((th - 14) / 2)));
                dc.DrawLine(Grid, new Point(0, y + th - 0.5), new Point(w, y + th - 0.5));
            }

            for (int i = 0; i < seq.Clips.Count; i++)
            {
                SeqClip c = seq.Clips[i];
                if (drag is { } d && d.Clip == i && dragShown is { } shown) c = c with { At = shown.At, Track = shown.Track, Bars = shown.Bars };
                Rect box = ClipBox(c);
                Color color = owner.PatternColor(c.Pattern);
                bool mine = c.Pattern == owner.Pattern;
                dc.PushOpacity(mine ? 1 : 0.4);   // the clips of the chosen pattern stand out, the others are dimmed
                if (StudioMaterials.On) dc.DrawRoundedRectangle(StudioMaterials.LitKey(color), i == owner.ChosenClip ? Chosen : StudioMaterials.Edge, box, 3, 3);
                else dc.DrawRectangle(Frozen(new SolidColorBrush(color)), i == owner.ChosenClip ? Chosen : null, box);
                dc.PushClip(new RectangleGeometry(box));
                dc.DrawText(Label(c.Pattern, Back, 11), new Point(box.X + 4, box.Y + ((box.Height - 15) / 2)));
                dc.Pop();
                dc.Pop();
            }

            DrawWiped(dc);
        }

        private int ClipAt(Point p)
        {
            if (owner.Sequence is not { } seq) return -1;
            for (int i = seq.Clips.Count - 1; i >= 0; i--)
            {
                if (ClipBox(seq.Clips[i]).Contains(p)) return i;
            }

            return -1;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            MouseFocus.Take(this);
            if (owner.Sequence is not { } seq) return;
            Point p = e.GetPosition(this);
            e.Handled = true;
            if (p.Y < RulerHeight)
            {
                if (e.ClickCount == 2 && SequenceReads.MarkerNear(seq, BarAt(p.X), 8 / barWidth) is int marker and >= 0)
                {
                    owner.MarkerDialog(marker, seq.Markers[marker].At);   // I1: a double click on a marker names, moves or removes it
                    return;
                }

                rulerDrag = (BarAt(p.X), p);   // I1: a click moves the loop player there, a drag chooses the bars that repeat
                rulerShown = null;
                CaptureMouse();
                return;
            }

            if (p.Y < RulerHeight + SectionHeight && p.X >= LabelWidth)
            {
                int section = SequenceReads.SectionAt(seq, BarAt(p.X));
                if (e.ClickCount == 2) owner.SectionDialog(section, Math.Max(1, (int)Math.Floor(BarAt(p.X))));   // I1: a band, or a new one where it is empty
                return;
            }

            if (p.X < LabelWidth || p.Y < RulerHeight + SectionHeight) return;
            int hit = ClipAt(p);
            if (hit >= 0)
            {
                owner.ChosenClip = hit;
                SeqClip c = seq.Clips[hit];
                if (c.Pattern != owner.Pattern) owner.ChoosePattern(c.Pattern);
                Rect box = ClipBox(c);
                drag = (hit, p.X > box.Right - 7, BarAt(p.X) - c.At, p, c);
                dragShown = null;
                CaptureMouse();
                InvalidateVisual();
                return;
            }

            if (owner.Pattern is not { } pattern) { owner.Say("Make a pattern first: + Pattern."); return; }
            int at = Bar(Math.Floor(BarAt(p.X))), track = TrackInside(p.Y);
            owner.ChosenClip = seq.Clips.Count;
            owner.Edit(s => SequenceEdits.AddClip(s, pattern, at, track), $"Placed {pattern} at bar {at} on track {track}.");
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (rulerDrag is { } r && IsMouseCaptured)
            {
                Point at = e.GetPosition(this);
                if (Math.Abs(at.X - r.Start.X) < 4) return;
                rulerShown = SequenceReads.RulerRange(r.Bar, BarAt(at.X));
                InvalidateVisual();
                return;
            }

            if (wiped is not null && IsMouseCaptured)
            {
                WipeTo(e.GetPosition(this));
                return;
            }

            if (drag is not { } d || !IsMouseCaptured) return;
            Point p = e.GetPosition(this);
            if (Math.Abs(p.X - d.Start.X) < 3 && Math.Abs(p.Y - d.Start.Y) < 3) return;
            dragShown = d.Edge
                ? (d.Origin.At, d.Origin.Track, Bar(BarAt(p.X) - d.Origin.At))
                : (Bar(BarAt(p.X) - d.GrabBar), TrackInside(p.Y), d.Origin.Bars);
            InvalidateVisual();
        }

        // a drag stops at the bars and the tracks a sequence has; a number that is typed is refused there
        private static int Bar(double bar) => (int)Math.Clamp(Math.Round(bar), 1, SequenceEdits.MaxBar);

        private int TrackInside(double y) => Math.Clamp(TrackAt(y), 1, SequenceEdits.MaxTrack);

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (rulerDrag is { } r)
            {
                rulerDrag = null;
                ReleaseMouseCapture();
                if (rulerShown is { } range) owner.ChooseRange(range);
                else
                {
                    owner.ChooseRange(null);   // a plain click: the range goes, the loop player moves there
                    owner.SeekBar(Math.Max(1, r.Bar));
                }

                rulerShown = null;
                InvalidateVisual();
                return;
            }

            if (drag is not { } d) return;
            drag = null;
            ReleaseMouseCapture();
            static int? New(int now, int was) => now == was ? null : now;   // only what the drag changed
            if (dragShown is { } to && (to.At != d.Origin.At || to.Track != d.Origin.Track || to.Bars != d.Origin.Bars))
            {
                owner.Edit(s => SequenceEdits.UpdateClip(s, d.Clip, New(to.At, d.Origin.At), New(to.Track, d.Origin.Track), New(to.Bars, d.Origin.Bars)), d.Edge
                    ? $"{d.Origin.Pattern} plays {to.Bars} bar(s)."
                    : $"Moved {d.Origin.Pattern} to bar {to.At} on track {to.Track}.");
            }

            dragShown = null;
            InvalidateVisual();
        }

        // the right button wipes every clip it goes over in the Nectar scheme; the name of a clip and Alt have the menu (OnMouseRightButtonUp)
        protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseRightButtonDown(e);
            Point at = e.GetPosition(this);
            if (!RackGestures.Nectar || owner.Sequence is not { } seq || at.X < LabelWidth || at.Y < RulerHeight + SectionHeight || (Keyboard.Modifiers & ModifierKeys.Alt) != 0) return;
            int hit = ClipAt(at);
            if (hit >= 0)
            {
                Rect box = ClipBox(seq.Clips[hit]);
                if (RackGestures.RightClick(true, alt: false, onName: at.X < box.X + RackGestures.NameWidth(box.Width)) != ClipRightClick.Delete) return;
            }

            wiped = hit >= 0 ? [hit] : [];
            wipedTo = at;
            CaptureMouse();
            InvalidateVisual();
            e.Handled = true;
        }

        private void WipeTo(Point at)
        {
            // every place between the last one and this one, so a quick mouse skips no clip
            int steps = Math.Max(1, (int)Math.Ceiling((at - wipedTo).Length / 6));
            for (int i = 1; i <= steps; i++) if (ClipAt(wipedTo + ((at - wipedTo) * i / steps)) is >= 0 and int hit) wiped!.Add(hit);
            wipedTo = at;
            InvalidateVisual();
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            if (wiped is null) return;
            wiped = null;   // Escape, or another window took the mouse: nothing goes
            InvalidateVisual();
        }

        private void DrawWiped(DrawingContext dc)
        {
            if (wiped is null || owner.Sequence is not { } seq) return;
            foreach (int clip in wiped.Where(i => i < seq.Clips.Count)) dc.DrawRoundedRectangle(WipeFill, null, ClipBox(seq.Clips[clip]), 3, 3);
        }

        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseRightButtonUp(e);
            if (wiped is { } gone)
            {
                wiped = null;
                ReleaseMouseCapture();
                InvalidateVisual();
                e.Handled = true;
                if (gone.Count == 0) return;
                owner.Edit(
                    s =>
                    {
                        SongEditResult last = SongEditResult.Of(s);
                        foreach (int clip in gone.OrderDescending())   // the last one first: the numbers before it stay
                        {
                            last = SequenceEdits.RemoveClip(last.Text!, clip);
                            if (!last.Ok) return last;
                        }

                        return last;
                    },
                    gone.Count == 1 ? "Removed the clip." : $"Removed {gone.Count} clips.");
                return;
            }

            Point where = e.GetPosition(this);
            if (where.Y < RulerHeight + SectionHeight && where.X >= LabelWidth && owner.Sequence is { } song)
            {
                ThingMenu.Open(owner.TimelineMenu(this, song, BarAt(where.X), where.Y >= RulerHeight), "plain");   // I1: markers, sections and the loop
                e.Handled = true;
                return;
            }

            int hit = ClipAt(where);
            if (hit < 0 || owner.Sequence is not { } seq) return;
            Rect box = ClipBox(seq.Clips[hit]);
            bool onName = where.X < box.X + RackGestures.NameWidth(box.Width);
            if (RackGestures.RightClick(RackGestures.Nectar, alt: (Keyboard.Modifiers & ModifierKeys.Alt) != 0, onName: onName) == ClipRightClick.Delete)
            {
                RemoveClip(hit);
                e.Handled = true;
                return;
            }

            string pattern = seq.Clips[hit].Pattern;
            ContextMenu menu = new() { PlacementTarget = this };
            menu.Items.Add(MenuItemOf("Show this pattern in the rack", () => owner.ChoosePattern(pattern)));
            menu.Items.Add(MenuItemOf("Remove the clip", () => RemoveClip(hit)));
            ThingMenu.Open(menu, "plain");
            e.Handled = true;
        }

        protected override void OnDragOver(DragEventArgs e)
        {
            base.OnDragOver(e);
            bool sound = e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files && Playback.SoundFiles.IsSound(files[0]);
            e.Effects = sound && owner.Sequence is not null && e.GetPosition(this).X >= LabelWidth ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        protected override void OnDrop(DragEventArgs e)
        {
            base.OnDrop(e);
            e.Handled = true;
            Point at = e.GetPosition(this);
            if (at.X < LabelWidth || e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files) return;
            // fire-and-forget-ok: copying the file, reading its length and the edit each say what went wrong
            _ = owner.DropSoundAsync(files[0], Bar(Math.Floor(BarAt(at.X))), TrackInside(at.Y));
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Key is Key.Delete or Key.Back && owner.ChosenClip >= 0)
            {
                RemoveClip(owner.ChosenClip);
                e.Handled = true;
            }
        }

        private void RemoveClip(int index)
        {
            if (owner.Sequence is not { } seq || index < 0 || index >= seq.Clips.Count) return;
            string pattern = seq.Clips[index].Pattern;
            owner.ChosenClip = -1;
            owner.Edit(s => SequenceEdits.RemoveClip(s, index), $"Removed a clip of {pattern} (Undo brings it back).");
        }

        private static T Frozen<T>(T f)
            where T : Freezable
        {
            f.Freeze();
            return f;
        }
    }
}
