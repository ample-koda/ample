using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Ample.Storage.History;

namespace Ample.Serendipity;

/// <summary>
/// The listening of the merge window: a Play button for each side of a choice, one for the result and one for the branch as it is now. A side is heard in the whole
/// song, with the other choices as they are made; one that is open sounds as on the open branch. A choice that is made while something sounds is heard at once.
/// </summary>
internal sealed class MergeListening
{
    private readonly ProjectMerge merge;
    private readonly MergePlayer player;
    private readonly string song;
    private readonly Func<IReadOnlySet<MergeChoice>> taken;
    private readonly List<Key> keys = [];
    private readonly Slider place = new() { Minimum = 1, Maximum = 2, IsEnabled = false, IsMoveToPointEnabled = true, SmallChange = 1, LargeChange = 4 };
    private readonly TextBlock where = NeonParts.Label(string.Empty, "Muted", 11.5);
    private readonly TextBlock said = NeonParts.Label(string.Empty, "Muted", 11.5);
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private Key? pressed;      // what is heard, or made to be heard
    private Key? sounding;     // what is loaded: it is shown again when the making of another one is stopped
    private int turn;
    private bool showing;      // the slider follows the sound: not a move of the person
    private bool closed;       // the window closed: no step that was waiting writes to it any more

    /// <summary>Initializes a new instance of the <see cref="MergeListening"/> class.</summary>
    /// <param name="merge">The merge.</param>
    /// <param name="player">Plays the versions.</param>
    /// <param name="song">The song that is heard for what is no song itself.</param>
    /// <param name="taken">The choices for which the other branch is taken now.</param>
    public MergeListening(ProjectMerge merge, MergePlayer player, string song, Func<IReadOnlySet<MergeChoice>> taken)
    {
        (this.merge, this.player, this.song, this.taken) = (merge, player, song, taken);
        player.Changed += Show;
        timer.Tick += (_, _) => ShowPlace();
        place.ValueChanged += (_, e) => { if (!showing) player.GoTo(e.NewValue); };
    }

    /// <summary>The song to hear: the open one when it is there after the merge, else the first song that the merge changes; null without any.</summary>
    /// <param name="merge">The merge.</param>
    /// <param name="open">The open song, or null.</param>
    /// <returns>The project path.</returns>
    public static string? SongOf(ProjectMerge merge, string? open)
    {
        IReadOnlyDictionary<string, string> files = merge.Files(new HashSet<MergeChoice>());
        if (open is not null && files.ContainsKey(open)) return open;
        string[] songs = [.. files.Keys.Where(IsSong).Order(StringComparer.Ordinal)];
        return songs.FirstOrDefault(s => merge.Choices.Any(c => c.Path == s) || merge.Arrivals.Any(a => a.Path == s)) ?? songs.FirstOrDefault();
    }

    /// <summary>The Play button of a side, and the word that says that it sounds.</summary>
    /// <param name="choice">The choice.</param>
    /// <param name="theirs">Whether it is the side of the other branch.</param>
    /// <param name="branch">The branch.</param>
    /// <param name="name">What is chosen.</param>
    /// <param name="removed">Whether it is not there on that branch.</param>
    /// <returns>The two parts.</returns>
    public IReadOnlyList<UIElement> Side(MergeChoice choice, bool theirs, string branch, string name, bool removed)
    {
        string heard = IsSong(choice.Path) ? choice.Path : song;
        TextBlock playing = NeonParts.Label("playing", "StatusGood", 11.5);
        playing.Visibility = Visibility.Collapsed;
        Key key = AddKey(string.Empty, $"Play {name}: {branch}", $"the song with {choice.What} of {branch}", $"Hear the song with {choice.What} of {branch}, at the same bar", () =>
        {
            HashSet<MergeChoice> with = [.. taken()];
            if (theirs) with.Add(choice);
            else with.Remove(choice);
            return (heard, with);
        });
        key.Playing = playing;
        key.Button.Width = 28;
        if (removed && heard == choice.Path && choice.Key is null)
        {
            key.Button.IsEnabled = false;
            key.Button.ToolTip = $"{choice.Path} is not there on {branch}";
            ToolTipService.SetShowOnDisabled(key.Button, true);
        }

        return [key.Button, playing];
    }

    /// <summary>The bar under the choices: the result, the branch as it is now, and the place in the song.</summary>
    /// <returns>The bar.</returns>
    public FrameworkElement Bar()
    {
        string to = merge.Sides.To;
        Key result = AddKey(" Play the result", "Play the result", "the result", "Hear the song as the merge makes it; nothing is written", () => (song, taken()));
        Key now = AddKey($" {to} as it is now", $"Play {to} as it is now", $"{to} as it is now", $"Hear {song} without the merge, at the same bar", () => (song, null));
        AutomationProperties.SetName(place, "Place in the song");
        place.VerticalAlignment = where.VerticalAlignment = VerticalAlignment.Center;
        (place.Margin, where.Margin) = (new Thickness(8, 0, 8, 0), new Thickness(0, 0, 4, 0));
        DockPanel row = new();
        DockPanel.SetDock(where, Dock.Right);
        foreach (UIElement part in new UIElement[] { result.Button, now.Button, where, place }) row.Children.Add(part);
        said.TextWrapping = TextWrapping.Wrap;
        said.Margin = new Thickness(0, 5, 0, 0);
        AutomationProperties.SetName(said, "What you hear");
        AutomationProperties.SetLiveSetting(said, AutomationLiveSetting.Polite);
        StackPanel all = new();
        all.Children.Add(row);
        all.Children.Add(said);
        Border face = new() { Child = all, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Padding = new Thickness(8), Margin = new Thickness(0, 12, 0, 0) };
        face.SetResourceReference(Border.BorderBrushProperty, "Line");
        face.SetResourceReference(Border.BackgroundProperty, "Panel");
        Say(string.Empty);
        return face;
    }

    /// <summary>A choice was made: what sounds, or is being made, goes on as it is with that choice.</summary>
    public void Follow()
    {
        if (pressed is null || Version(pressed) == (player.Making ?? player.Heard)) return;
        if (player.Playing || player.Making is not null) Start(pressed);
        else pressed = null;   // paused: the next press starts there with the new choice
        Show();
    }

    /// <summary>The window closed.</summary>
    public void Close()
    {
        closed = true;
        turn++;   // what is being made has no window to tell
        timer.Stop();
        player.Changed -= Show;
        player.Dispose();
    }

    private static bool IsSong(string path) => path.EndsWith(".amplet", StringComparison.OrdinalIgnoreCase);

    private Key AddKey(string words, string name, string what, string tip, Func<(string Song, IReadOnlySet<MergeChoice>? Theirs)> version)
    {
        Key key = new(NeonParts.Small("▶" + words, name, tip), words, what, version);
        key.Button.Click += (_, _) => Press(key);
        keys.Add(key);
        return key;
    }

    private string Version(Key key)
    {
        (string of, IReadOnlySet<MergeChoice>? theirs) = key.Version();
        return of + "|" + (theirs is null ? "now" : string.Join(',', merge.Choices.Select((c, i) => (c, i)).Where(x => theirs.Contains(x.c)).Select(x => x.i)));
    }

    private void Press(Key key)
    {
        string version = Version(key);
        bool same = ReferenceEquals(pressed, key);
        pressed = key;
        if (same && player.Making == version) player.StopMaking();
        else if (player.Making is null && player.Heard == version)
        {
            sounding = key;
            if (same || !player.Playing) player.PauseOrResume();
            Say(Playing(key));
        }
        else Start(key);
        Show();
    }

    // async void: nothing awaits this, so no failure may leave it (it would end the program through the dispatcher)
    private async void Start(Key key)
    {
        int mine = ++turn;
        string version = string.Empty;
        string? why;
        try
        {
            (string of, IReadOnlySet<MergeChoice>? theirs) = key.Version();
            version = Version(key);
            Say($"Making {key.What}…");
            why = await player.PlayAsync(version, of, theirs is null ? merge.Sides.Mine : merge.Files(theirs));
        }
#pragma warning disable CA1031 // see above: PlayAsync names the kinds it knows; any other is told in the window as well
        catch (Exception ex)
#pragma warning restore CA1031
        {
            why = $"It could not be played: {ex.Message}";
        }

        if (closed || mine != turn) return;   // the window closed, or something else was pressed since
        if (player.Heard == version && why is null)
        {
            sounding = key;
            Say(Playing(key));
        }
        else
        {
            pressed = player.Playing && sounding is { } before && Version(before) == player.Heard ? before : null;
            Say(why ?? (pressed is null ? string.Empty : Playing(pressed)), problem: why is not null);
        }

        Show();
    }

    private static string Playing(Key key) => $"You hear {key.What}.";

    private void Say(string text, bool problem = false)
    {
        said.Text = text.Length > 0 ? text : "Nothing is written before you press Merge.";
        said.SetResourceReference(TextBlock.ForegroundProperty, problem ? "Error" : "Muted");
    }

    private void Show()
    {
        if (closed) return;
        foreach (Key key in keys)
        {
            bool mine = ReferenceEquals(key, pressed), making = mine && player.Making is not null, sounds = mine && !making && player.Playing;
            key.Button.Content = (making ? "…" : sounds ? "❚❚" : "▶") + key.Words;
            AutomationProperties.SetItemStatus(key.Button, making ? "making" : sounds ? "playing" : string.Empty);
            if (key.Playing is { } word) word.Visibility = sounds ? Visibility.Visible : Visibility.Collapsed;
        }

        if (player.Playing) timer.Start();
        ShowPlace();
    }

    private void ShowPlace()
    {
        if (closed || player.Bars <= 0) return;
        showing = true;
        try
        {
            place.IsEnabled = true;
            place.Maximum = 1 + player.Bars;
            place.Value = player.Bar;
        }
        finally
        {
            showing = false;
        }

        int bars = Math.Max(1, (int)Math.Ceiling(player.Bars - 0.01));
        where.Text = FormattableString.Invariant($"bar {Math.Clamp((int)Math.Floor(player.Bar), 1, bars)} of {bars}");
        if (player.Playing || !timer.IsEnabled) return;
        timer.Stop();   // paused or at the end
        Show();
    }

    private sealed class Key(Button button, string words, string what, Func<(string Song, IReadOnlySet<MergeChoice>? Theirs)> version)
    {
        public Button Button { get; } = button;

        public string Words { get; } = words;

        public string What { get; } = what;

        public Func<(string Song, IReadOnlySet<MergeChoice>? Theirs)> Version { get; } = version;

        public TextBlock? Playing { get; set; }
    }
}
