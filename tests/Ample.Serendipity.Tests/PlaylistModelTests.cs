using System.IO;
using System.Text.Json;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The lines of the Playlist (plan L1): how a song becomes lines, what the view block keeps, and what the mute and solo preview plays.</summary>
public sealed class PlaylistModelTests
{
    private static readonly string Root = FindRoot();
    private static readonly SpecData Spec = SpecRoot.At(Root).LoadSpecData();

    private const string Song = """
        composition "t" { ample 1  tempo 120  master-seed 7 }

        midi-clip kickNotes at 1 for 8 {
          notes 1:0:1:36:110
        }

        midi-clip padNotes at 5 for 12 {
          notes 1:0:4:60:80
        }

        bass kick {
          from kickNotes.notes -> notes
        }

        piano pad {
          from padNotes.notes -> notes
        }

        compressor pad-duck {
          from pad.audio -> audio
          from kick.audio -> key
        }

        reverb pad-hall {
          from pad-duck.audio -> audio
        }

        curve swell {
          points 0:0 1:1
        }

        bus mix {
          from kick.audio -> audio1
          from pad-hall.audio -> audio2
        }

        limiter final-level {
          from mix.audio -> audio
        }

        master master {
          from final-level.audio -> audio
        }

        reverb lonely {
        }
        """;

    private static string FindRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });

    [Fact]
    public void A_song_becomes_lines_into_its_bus_with_the_tail_after_it()
    {
        PlaylistLayout layout = PlaylistModel.Derive(Parse(Song), Spec);
        Assert.Equal(["mix"], layout.Terminals);
        Assert.Equal(["final-level", "master"], layout.Tail);
        Assert.Equal("master", layout.MixBlock);
        Assert.Equal(2, layout.Lines.Count);
        PlaylistLine kick = layout.Lines[0], pad = layout.Lines[1];
        Assert.Equal("kick", kick.Name);
        Assert.Equal(["pad-duck", "pad-hall"], pad.Chain);
        Assert.Equal("pad", pad.Sources.Single().Block);
        Assert.Equal(["padNotes"], pad.NoteSides.Single().Steps);
        Assert.Equal("pad-hall", pad.TakeBlock);
    }

    [Fact]
    public void The_clip_of_an_instrument_without_parts_is_the_part_of_its_note_source()
    {
        PlaylistLine pad = PlaylistModel.Derive(Parse(Song), Spec).Lines[1];
        PlaylistClip clip = Assert.Single(pad.Clips);
        Assert.Equal(("padNotes", 5, 12, false), (clip.Block, clip.At, clip.Length, clip.Implicit));
    }

    [Fact]
    public void Every_block_appears_once_and_what_fits_nowhere_is_loose_with_a_reason()
    {
        AmpleDocument doc = Parse(Song);
        PlaylistLayout layout = PlaylistModel.Derive(doc, Spec);
        List<string> placed = [.. layout.Lines.SelectMany(l => l.Blocks), .. layout.Tail, .. layout.Terminals, .. layout.Loose.Select(l => l.Block)];
        Assert.Equal(doc.Blocks.Select(b => b.Name).Order(), placed.Order());
        Assert.Contains(layout.Loose, l => l.Block == "lonely" && l.Reason.Length > 0);
        Assert.Contains(layout.Links, l => l is { Kind: "key", From: "kick", To: "pad-duck" });
    }

    [Fact]
    public void The_category_table_matches_the_spec_templates()
    {
        // the C# template has no category; the model's table must follow spec/templates/*.json
        Dictionary<string, string> category = [];
        foreach (string file in Directory.GetFiles(Path.Combine(Root, "spec", "templates"), "*.json"))
        {
            using JsonDocument json = JsonDocument.Parse(File.ReadAllText(file));
            if (json.RootElement.TryGetProperty("id", out JsonElement id) && json.RootElement.TryGetProperty("category", out JsonElement c)) category[id.GetString()!] = c.GetString()!;
        }

        Assert.Equal(category.Where(p => p.Value == "MIDI effects").Select(p => p.Key).Order(), PlaylistModel.MidiEffects.Order());
        // the model also treats these structural blocks as controls although the palette lists them under Advanced (kept as it was; if one moves, this list says so)
        string[] controlsInAdvanced = ["group", "scorer", "variants"];
        Assert.All(controlsInAdvanced, t => Assert.Equal("Advanced", category[t]));
        Assert.Equal(category.Where(p => p.Value == "Control").Select(p => p.Key).Concat(controlsInAdvanced).Order(), PlaylistModel.Controls.Order());
        Assert.Equal(category.Where(p => p.Value is "Lyrics" or "Direction").Select(p => p.Key).Order(), PlaylistModel.DataTypes.Order());
    }

    [Fact]
    public void A_line_name_in_the_view_block_names_the_line_and_is_written_back_without_touching_the_rest()
    {
        string text = Song + "\nview {\n  section \"Intro\" at 1 for 4\n}\n";
        (string? named, _, string? error) = ViewEdits.LineName(text, "pad-hall", "Big pad");
        Assert.Null(error);
        Assert.Contains("  line pad-hall \"Big pad\"", named);
        Assert.Contains("  section \"Intro\" at 1 for 4", named);
        PlaylistLayout layout = PlaylistModel.Derive(Parse(named!), Spec, null, PlaylistViewLines.Read(Parse(named!).Lines));
        Assert.Contains(layout.Lines, l => l.Name == "Big pad" && l.CustomName);
        (string? back, _, _) = ViewEdits.LineName(named!, "pad-hall", null);
        Assert.Equal(text, back);
        Assert.DoesNotContain(Parse(named!).Blocks, b => b.Name == "view");
    }

    [Fact]
    public void A_line_shows_the_worst_build_state_of_its_blocks_and_its_lanes_do_not_count()
    {
        PlaylistLine pad = PlaylistModel.Derive(Parse(Song), Spec).Lines[1];
        Dictionary<string, CardBuildState> states = new()
        {
            ["pad"] = new(CardBuildKind.Done, 1, "built"),
            ["pad-duck"] = new(CardBuildKind.Stale, 1, "out of date"),
            ["pad-hall"] = new(CardBuildKind.Cached, 1, "cache"),
            ["padNotes"] = new(CardBuildKind.Done, 1, "built"),
            ["kick"] = new(CardBuildKind.Failed, 0, "failed"),   // another line: not counted
        };
        Assert.Equal(CardBuildKind.Stale, PlaylistModel.LineState(pad, states)?.Kind);
        states["pad-hall"] = new(CardBuildKind.Failed, 0, "failed");
        Assert.Equal(CardBuildKind.Failed, PlaylistModel.LineState(pad, states)?.Kind);
        Assert.Null(PlaylistModel.LineState(pad, new Dictionary<string, CardBuildState>()));
    }

    [Fact]
    public void The_playlist_tab_is_a_setting_that_is_on_by_default()
    {
        Assert.True(new AppearanceSettings().PlaylistTab);
        SettingItem item = SettingsCatalog.Items.Single(i => i.Title == "Playlist tab");
        StudioSettings settings = new();
        item.Set(settings, false);
        Assert.Equal(false, item.Get(settings));
        Assert.False(settings.Appearance.PlaylistTab);
    }

    [Fact]
    public void Mute_previews_the_mix_of_a_copy_with_the_silent_route_switched_off_and_the_song_stays()
    {
        AmpleDocument doc = Parse(Song);
        PlaylistLayout layout = PlaylistModel.Derive(doc, Spec);
        string padId = layout.Lines[1].Id, kickId = layout.Lines[0].Id;
        (PlaylistPlay? play, string? error) = PlaylistPreview.Plan(doc, Spec, Song, layout, new HashSet<string> { padId }, new HashSet<string>());
        Assert.Null(error);
        Assert.Equal("master", play!.Block);
        Assert.Contains("from pad-hall.audio -> audio2 disabled", play.Text);
        Assert.DoesNotContain("from kick.audio -> audio1 disabled", play.Text);
        Assert.Single(PlaylistPreview.Heard(layout.Lines, new HashSet<string> { padId }, new HashSet<string>()));

        (PlaylistPlay? solo, _) = PlaylistPreview.Plan(doc, Spec, Song, layout, new HashSet<string>(), new HashSet<string> { kickId });
        Assert.Equal(("kick", Song), (solo!.Block, solo.Text));   // one soloed line plays its own block from the song's own text

        (PlaylistPlay? none, string? why) = PlaylistPreview.Plan(doc, Spec, Song, layout, new HashSet<string> { padId, kickId }, new HashSet<string>());
        Assert.Null(none);
        Assert.NotNull(why);
    }

    // a preview writes blocks on one line over several lines and builds that text. A line the parser does not guess at (AMP1100: one text, or a text and a rate) is
    // refused in the song, so the preview may not play a guess of it: its text says the same as the song
    [Fact]
    public void A_preview_does_not_play_a_guess_of_a_line_that_the_song_refuses()
    {
        const string Doubt = "speech example { text hello rate 2 }";
        string song = "composition \"d\" { ample 4  tempo 92  master-seed 1 }\n\nmidi-clip tune at 1 for 4 { notes 1:0:1:60:96 }\n\n" + Doubt
            + "\n\nbass low {\n  from tune.notes -> notes\n}\n\npiano high {\n  from tune.notes -> notes\n}\n\nmixer mix {\n  inputs 2\n  from low.audio -> audio1\n"
            + "  from high.audio -> audio2\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n";
        AmpleDocument doc = Parse(song);
        Assert.Contains(doc.Diagnostics, d => d.Code == "AMP1100");
        PlaylistLayout layout = PlaylistModel.Derive(doc, Spec);
        string high = layout.Lines.Single(l => l.Terminal is not null && l.Name.Contains("high", StringComparison.Ordinal)).Id;
        (PlaylistPlay? play, string? error) = PlaylistPreview.Plan(doc, Spec, song, layout, new HashSet<string> { high }, new HashSet<string>());
        Assert.Null(error);
        Assert.Contains("from high.audio -> audio2 disabled", play!.Text);
        Assert.Contains(Parse(play.Text).Diagnostics, d => d.Code == "AMP1100");
        Assert.Contains(Doubt, play.Text);
    }
}
