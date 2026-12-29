using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Ample.Audio.Engine;

namespace Ample.Serendipity;

/// <summary>A drum pattern to begin with.</summary>
/// <param name="Name">The name.</param>
/// <param name="Group">The group of the menu it is in.</param>
/// <param name="Grid">The voices and their steps, as a drums block writes them.</param>
/// <param name="Words">More words it is found by.</param>
internal sealed record DrumPreset(string Name, string Group, string Grid, string Words = "")
{
    /// <summary>Gets how many voices it has.</summary>
    public int Voices => Grid.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
}

/// <summary>The drum patterns of the Preset menu: the ones with a whole kit, and the loops of the beats catalogue (<see cref="BeatsCatalog"/>).</summary>
internal static partial class DrumPresets
{
    private static readonly DrumPreset[] Kits =
    [
        new("House, full kit", "House and disco", "kick:x...x...x...x... clap:....x.......x... hat:x.xxx.xxx.xxx.xx openhat:..x...x...x...x. "
            + "rim:...x......x..... lowtom:..............x. crash:X..............."),
        new("House, jackin", "House and disco", "kick:x...x...x...x..x clap:....x.......x..o hat:xoxoxoxoxoxoxoxo "
            + "openhat:..x...x...x...x. rim:x..x..x...x.x..."),
        new("Disco, full kit", "House and disco", "kick:x...x...x...x... snare:....x.......x..o hat:x.o.x.o.x.o.x.o. openhat:..x...x...x...x. "
            + "clap:....x.......x... hightom:.............x.. lowtom:...............x crash:x..............."),
        new("Garage, two-step kit", "House and disco", "kick:x.........x..... snare:....x.......x... clap:............x... "
            + "hat:x.xo.xx.x.xo.xx. openhat:......x.......x. rim:.......x..x....."),
        new("Techno, driving kit", "Techno", "kick:x...x...x...x... clap:....x.......x... hat:..x...x...x...x. "
            + "openhat:......x.......x. rim:...x..x...x..x.. lowtom:.......x.......x"),
        new("Techno, rolling toms", "Techno", "kick:x...x...x...x... hat:xoxoxoxoxoxoxoxo clap:............x... "
            + "lowtom:..x..x..x..x..x. tom:...x......x..... hightom:......x.......x."),
        new("Techno, peak time", "Techno", "kick:X...X...X...X... clap:....X.......X... hat:xxxxxxxxxxxxxxxx "
            + "openhat:..X...X...X...X. rim:x.....x.....x... crash:X..............."),
        new("Boom bap, full kit", "Hip hop and rap", "kick:x..x......xx.... snare:....X..o.o..X..o hat:x.x.x.x.x.x.x.x. "
            + "openhat:..............x. rim:.......x........ crash:x..............."),
        new("Hip hop, clap and rim", "Hip hop and rap", "kick:x......xx..x.... clap:....x.......x... snare:....x.......x..o "
            + "hat:x.xxx.x.x.xxx.x. rim:..x....x..x....."),
        new("Laid back, percussion", "Hip hop and rap", "kick:x.....x..x...... snare:....x.......x... hat:o.x.o.x.o.x.o.x. "
            + "rim:...x......x..x.. hightom:.......x........ lowtom:..............x."),
        new("Trap, full kit", "Trap and dubstep", "kick:x......x..x..... clap:........x....... snare:........x......o hat:x.x.xxx.x.xxx.xx "
            + "openhat:......x......... rim:...x.......x.... crash:x..............."),
        new("Trap, tom answer", "Trap and dubstep", "kick:x..x......x..... clap:........X....... hat:xxxxxxx.xxxxxx.x openhat:..............x. "
            + "hightom:............x... tom:.............x.. lowtom:..............x."),
        new("Half-time, heavy kit", "Trap and dubstep", "kick:X.........x..... snare:........X....... clap:........X....... hat:x.x.x.x.x.x.x.x. "
            + "openhat:......x......... lowtom:.............xx. crash:X..............."),
        new("Drum and bass, full kit", "Drum and bass, breaks", "kick:x.........x..... snare:....X..o.o..X..o hat:x.x.x.x.x.x.x.x. "
            + "openhat:......x.......x. rim:..x..x.....x.... crash:X..............."),
        new("Break, busy kit", "Drum and bass, breaks", "kick:x.x.......xx.... snare:....X..o.x..X..o hat:x.x.x.x.x.x.x.x. "
            + "openhat:..........x..... hightom:.............x.. lowtom:..............xx"),
        new("Jungle, chopped kit", "Drum and bass, breaks", "kick:x.x...x...x..... snare:....x..x.x..x.x. hat:xxxxxxxxxxxxxxxx "
            + "rim:.x...x......x... crash:x..............."),
        new("Rock, full kit", "Rock and pop", "kick:x.....x.x....... snare:....X.......X... hat:x.x.x.x.x.x.x.x. "
            + "openhat:..............x. crash:X............... lowtom:...............x"),
        new("Rock, tom groove", "Rock and pop", "kick:x...x...x...x... snare:....X.......X... lowtom:x.xxx.xxx.xxx.xx "
            + "tom:......x.......x. crash:X..............."),
        new("Pop, claps and rim", "Rock and pop", "kick:x...x...x.x.x... clap:....x.......x... snare:....x.......x... "
            + "hat:x.x.x.x.x.x.x.x. rim:...x..x....x..x. openhat:......x........."),
        new("Fill, down the toms", "Rock and pop", "kick:x.......x....... snare:xxxx............ hightom:....xxxx........ "
            + "tom:........xxxx.... lowtom:............xxxx crash:x..............."),
        new("Fill, snare build", "Rock and pop", "kick:x...x...x...x... snare:o.o.o.o.xxxxXXXX "
            + "clap:............x.x. lowtom:..............xx"),
        new("Funk, full kit", "Funk and soul", "kick:x.x.......x..x.. snare:....X..o.o..X..o hat:xoxxxoxxxoxxxoxx "
            + "openhat:.......x........ rim:..x........x.... hightom:..............x."),
        new("Soul, handclaps", "Funk and soul", "kick:x.....x.x......x snare:....x.......x... clap:....x.......x... "
            + "hat:x.x.x.x.x.x.x.x. rim:..x....x..x....."),
        new("Afro house, toms and rim", "Latin and African", "kick:x...x...x...x... rim:x..x..x...x.x... hat:..x...x...x...x. openhat:......x.......x. "
            + "hightom:...x..x....x..x. lowtom:.......x.......x clap:............x..."),
        new("Reggaeton, full kit", "Latin and African", "kick:x...x...x...x... snare:...x..x....x..x. hat:x.x.x.x.x.x.x.x. "
            + "rim:......x.......x. clap:....x.......x... lowtom:..............xx"),
        new("Samba, full kit", "Latin and African", "kick:x..xx..xx..xx..x snare:x.oxo.xox.oxo.xo hat:xxxxxxxxxxxxxxxx "
            + "rim:x.x..x.x.x..x.x. lowtom:....X.......X... hightom:......x.......x."),
        new("Son clave and toms", "Latin and African", "rim:x..x..x...x.x... kick:x.....x.x.....x. hat:x.x.x.x.x.x.x.x. "
            + "hightom:....xx......xx.. lowtom:.......x.......x"),
        new("One drop, full kit", "Reggae and dub", "kick:........X....... rim:........x....... hat:x.x.x.x.x.x.x.x. openhat:......x.......x. "
            + "snare:..............o. hightom:...........x.... lowtom:.............x.."),
        new("Steppers, full kit", "Reggae and dub", "kick:x...x...x...x... rim:....x..x....x... hat:..x...x...x...x. "
            + "openhat:..........x..... lowtom:..............xx"),
    ];

    // the groups in the order of the menu, with the genres of the catalogue they take; the first one that fits has it
    private static readonly (string Group, string[] Genres)[] Groups =
    [
        ("House and disco", ["house", "disco", "nu-disco", "uk garage", "dance", "edm"]),
        ("Techno", ["techno", "acid", "minimal", "electro"]),
        ("Hip hop and rap", ["hiphop", "hip hop", "rap", "boom bap", "lofi", "chillhop", "trip hop"]),
        ("Trap and dubstep", ["trap", "drill", "dubstep", "riddim", "bass music"]),
        ("Drum and bass, breaks", ["drum and bass", "jungle", "breakbeat", "big beat"]),
        ("Rock and pop", ["rock", "punk", "pop-rock", "pop-punk", "post-punk", "krautrock", "psychedelic", "indie", "pop", "rock'n'roll", "doo-wop"]),
        ("Funk and soul", ["funk", "soul", "r&b", "boogie", "gospel"]),
        ("Latin and African", ["bossa nova", "salsa", "samba", "latin", "afro-cuban", "afrobeats", "highlife", "amapiano", "reggaeton", "dancehall", "latin urban"]),
        ("Reggae and dub", ["reggae", "dub", "roots"]),
        ("Jazz and blues", ["jazz", "swing", "bebop", "blues", "lounge"]),
        ("Country and folk", ["country", "bluegrass", "folk", "singer-songwriter", "acoustic", "americana"]),
        (Quiet, []),
    ];

    private const string Quiet = "Slow and quiet";

    private static readonly Lazy<IReadOnlyList<DrumPreset>> Every = new(Load);

    /// <summary>Gets every preset, group by group in the order of the menu.</summary>
    public static IReadOnlyList<DrumPreset> All => Every.Value;

    /// <summary>The presets whose name, group, genre or voices have every word that is typed.</summary>
    /// <param name="typed">What was typed.</param>
    /// <returns>The presets; the ones whose name has it come first.</returns>
    public static IReadOnlyList<DrumPreset> Find(string typed)
    {
        string[] words = (typed ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Has(string text, string word) => text.Contains(word, StringComparison.OrdinalIgnoreCase);
        return [.. All.Where(d => words.All(w => Has(d.Name, w) || Has(d.Group, w) || Has(d.Words, w) || Has(d.Grid, w))).OrderBy(d => words.All(w => Has(d.Name, w)) ? 0 : 1)];
    }

    /// <summary>The steps of a preset for a kit: a voice that the files of the kit have not plays the nearest one they have, or stays out.</summary>
    /// <param name="preset">The preset.</param>
    /// <param name="kit">The kit.</param>
    /// <returns>The grid, or null when the kit has none of its voices.</returns>
    public static string? GridFor(DrumPreset preset, DrumKit kit)
    {
        ArgumentNullException.ThrowIfNull(preset);
        ArgumentNullException.ThrowIfNull(kit);
        if (!kit.Listed) return preset.Grid;
        List<string> made = [];
        HashSet<string> used = new(StringComparer.Ordinal);
        foreach (string voice in preset.Grid.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = voice.IndexOf(':', StringComparison.Ordinal);
            string? name = Nearest(voice[..colon]).FirstOrDefault(v => kit.Voices.Contains(v) && !used.Contains(v));
            if (name is null) continue;
            used.Add(name);
            made.Add(name + voice[colon..]);
        }

        return made.Count == 0 ? null : string.Join(' ', made);
    }

    private static string[] Nearest(string voice) => voice switch
    {
        "openhat" => ["openhat", "hat-open", "open-hat", "ohat"],
        "hat" => ["hat", "hihat", "hat-closed", "closedhat"],
        "clap" => ["clap", "snare"],
        "lowtom" => ["lowtom", "tom-low", "tom"],
        "hightom" => ["hightom", "tom-high", "tom"],
        "tom" => ["tom", "tom-mid", "lowtom"],
        "kick" => ["kick", "bd"],
        "snare" => ["snare", "sd"],
        _ => [voice],
    };

    private static List<DrumPreset> Load()
    {
        List<DrumPreset> found = [.. Kits];
        foreach (string id in BeatsCatalog.Ids())
        {
            if (BeatsCatalog.Get(id) is not { } beat || beat["form"]?.GetValue<string>() != "loop" || beat["drums"]?["grid"]?.GetValue<string>() is not { } grid) continue;
            string[] genres = [.. (beat["genres"] as JsonArray ?? []).Select(g => g!.GetValue<string>())];
            string group = genres.Select(g => Groups.FirstOrDefault(x => x.Genres.Contains(g)).Group).FirstOrDefault(g => g is not null) ?? Quiet;
            // the catalogue writes a level apart from its voice, and a swing as a part of a beat: the swing of the block stays
            string steps = Apart().Replace(Swing().Replace(grid.Trim(), string.Empty), "@");
            found.Add(new DrumPreset(beat["name"]!.GetValue<string>(), group, steps, string.Join(' ', genres)));
        }

        return [.. Groups.SelectMany(g => found.Where(d => d.Group == g.Group))];
    }

    [GeneratedRegex(@"(\s*@s|,s)\d*\.\d+")]
    private static partial Regex Swing();

    [GeneratedRegex(@"\s+@")]
    private static partial Regex Apart();
}

/// <summary>The menu of the drum presets: a field to search in on top, under it the groups, or what was found.</summary>
internal static class DrumPresetMenu
{
    private const int Most = 24;

    /// <summary>Makes the menu.</summary>
    /// <param name="under">The control it opens under.</param>
    /// <param name="kit">The kit of the block.</param>
    /// <param name="choose">Gets the steps of the chosen preset.</param>
    /// <returns>The menu.</returns>
    public static ContextMenu Make(UIElement under, DrumKit kit, Action<string> choose)
    {
        FindField search = new() { MinWidth = 220, Padding = new Thickness(4, 2, 4, 2) };
        AutomationProperties.SetName(search, "Search presets");
        ContextMenu menu = new() { PlacementTarget = under, Placement = PlacementMode.Bottom };
        MenuItem Item(DrumPreset preset, bool group)
        {
            string? grid = DrumPresets.GridFor(preset, kit);
            MenuItem item = new()
            {
                Header = preset.Name.Replace("_", "__", StringComparison.Ordinal),
                InputGestureText = group ? preset.Group : preset.Voices + " voices",
                ToolTip = preset.Grid.Replace(" ", "\n", StringComparison.Ordinal),
                IsEnabled = grid is not null,
            };
            item.Click += (_, _) => choose(grid!);
            return item;
        }

        void Fill()
        {
            while (menu.Items.Count > 1) menu.Items.RemoveAt(1);
            menu.Items.Add(new Separator());
            if (search.Text.Trim().Length == 0)
            {
                foreach (IGrouping<string, DrumPreset> group in DrumPresets.All.GroupBy(d => d.Group))
                {
                    MenuItem sub = new() { Header = group.Key };
                    foreach (DrumPreset preset in group) sub.Items.Add(Item(preset, group: false));
                    menu.Items.Add(sub);
                }

                return;
            }

            IReadOnlyList<DrumPreset> found = DrumPresets.Find(search.Text);
            foreach (DrumPreset preset in found.Take(Most)) menu.Items.Add(Item(preset, group: true));
            if (found.Count == 0) menu.Items.Add(new MenuItem { Header = "No presets found", IsEnabled = false });
            if (found.Count > Most) menu.Items.Add(new MenuItem { Header = $"{found.Count - Most} more", IsEnabled = false });
        }

        TextBlock hint = new() { Text = "Find", IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 2, 0) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        menu.Items.Add(new Grid { Children = { search, hint } });
        Fill();
        search.TextChanged += (_, _) =>
        {
            hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
            Fill();
        };
        search.Escaped = () => menu.IsOpen = false;
        menu.Opened += (_, _) => search.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => search.Focus()));
        // the mouse over a group takes the keys from the field: what is typed goes to it again
        menu.PreviewTextInput += (_, e) =>
        {
            if (search.IsKeyboardFocused || e.Text.Length == 0 || char.IsControl(e.Text[0])) return;
            search.Focus();
            search.Text += e.Text;
            search.CaretIndex = search.Text.Length;
            e.Handled = true;
        };
        search.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || search.Text.Trim().Length == 0) return;
            if (menu.Items.OfType<MenuItem>().FirstOrDefault(i => i.IsEnabled) is not { } first) return;
            menu.IsOpen = false;
            first.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            e.Handled = true;
        };
        return menu;
    }
}
