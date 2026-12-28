using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Ample.Serendipity.Tests;

/// <summary>The rest of the step editors (plan/native-studio-gaps.md F7): named patterns and sections (twin of web/lib/pattern-model.mjs), velocity, length, choke, kit.</summary>
public sealed class StepEditorModelTests
{
    [Fact]
    public void Patterns_and_the_song_are_read_and_written_as_the_engine_reads_them()
    {
        (IReadOnlyList<NamedPattern> patterns, IReadOnlyList<string> problems) = DrumPatternSet.ParsePatterns("\"verse=kick:x... snare:..x. / fill=kick:xxxx / pattern=kick:x / bad\"");
        Assert.Equal([new NamedPattern("verse", "kick:x... snare:..x."), new NamedPattern("fill", "kick:xxxx")], patterns);
        Assert.Equal(2, problems.Count);   // a name of the engine, and a part without =
        Assert.Equal("verse=kick:x... snare:..x. / fill=kick:xxxx", DrumPatternSet.FormatPatterns(patterns));
        (IReadOnlyList<PatternSection> song, IReadOnlyList<string> songProblems) = DrumPatternSet.ParseSong("verse*4 fill, pattern*2 x*0 y*99999999999999999999");
        Assert.Equal([new PatternSection("verse", 4), new PatternSection("fill", 1), new PatternSection("pattern", 2)], song);
        Assert.Equal(2, songProblems.Count);   // no zero bars, and a huge repeat is a problem, never an overflow
        Assert.Equal("verse*4 fill pattern*2", DrumPatternSet.FormatSong(song));
        Assert.Equal("verse", DrumPatternSet.NameAtBar(song, 3));
        Assert.Equal("fill", DrumPatternSet.NameAtBar(song, 4));
        Assert.Equal("verse", DrumPatternSet.NameAtBar(song, 7 + 0));   // seven bars, then it repeats
        Assert.Equal(DrumPatternSet.Main, DrumPatternSet.NameAtBar([], 9));
        Assert.Equal([1, 5, 6], DrumPatternSet.Ranges(song).Select(r => r.Start));
        Assert.Equal(["the song names 'chorus', which is not a pattern"], DrumPatternSet.Check(patterns, [new PatternSection("chorus", 1), new PatternSection("beat-A", 1)]));
    }

    [Fact]
    public void A_rename_follows_the_song_and_a_taken_or_bad_name_is_refused()
    {
        NamedPattern[] patterns = [new("verse", "kick:x"), new("fill", "kick:xx")];
        PatternSection[] song = [new("verse", 4), new("fill", 1), new("verse", 2)];
        (IReadOnlyList<NamedPattern> Patterns, IReadOnlyList<PatternSection> Sections)? renamed = DrumPatternSet.Rename(patterns, song, "verse", "intro");
        Assert.NotNull(renamed);
        Assert.Equal(["intro", "fill"], renamed.Value.Patterns.Select(p => p.Name));
        Assert.Equal(["intro", "fill", "intro"], renamed.Value.Sections.Select(s => s.Name));
        Assert.Null(DrumPatternSet.Rename(patterns, song, "verse", "fill"));
        Assert.Null(DrumPatternSet.Rename(patterns, song, "verse", "beat-A"));
        Assert.Null(DrumPatternSet.Rename(patterns, song, "verse", "pattern"));
        Assert.Null(DrumPatternSet.Rename(patterns, song, "verse", "a b"));
        (IReadOnlyList<NamedPattern> left, IReadOnlyList<PatternSection> sections) = DrumPatternSet.Delete(patterns, song, "verse");
        Assert.Equal(["fill"], left.Select(p => p.Name));
        Assert.Equal(["fill"], sections.Select(s => s.Name));
        Assert.Equal("verse-2", DrumPatternSet.UniqueName("verse", ["verse"]));
        Assert.Equal("my-beat", DrumPatternSet.UniqueName("my beat!", []));
        Assert.Equal("pattern-2", DrumPatternSet.UniqueName("", []));   // the plain pattern's word is taken
        Assert.Equal("fill-copy", DrumPatternSet.Duplicate(patterns, "fill", "kick:xx").Name);
    }

    [Fact]
    public void Sections_are_added_moved_resized_and_removed()
    {
        PatternSection[] song = [new("a", 1), new("b", 2)];
        Assert.Equal(["a", "b", "c"], DrumPatternSet.AddSection(song, "c").Select(s => s.Name));
        Assert.Equal(["c", "a", "b"], DrumPatternSet.AddSection(song, "c", 1, 0).Select(s => s.Name));
        Assert.Equal(["b", "a"], DrumPatternSet.MoveSection(song, 0, 1).Select(s => s.Name));
        Assert.Equal(999, DrumPatternSet.SetBars(song, 1, 5000)[1].Bars);
        Assert.Equal(1, DrumPatternSet.SetBars(song, 1, 0)[1].Bars);
        Assert.Equal(["b"], DrumPatternSet.RemoveSection(song, 0).Select(s => s.Name));
        Assert.Equal("z", DrumPatternSet.SetSectionName(song, 0, "z")[0].Name);
        Assert.Equal(["pattern", "v", "beat-A", "beat-B", "rest"], DrumPatternSet.SectionNames([new NamedPattern("v", "kick:x")]));
        Assert.Equal(["pattern", "v", "rest"], DrumPatternSet.SectionNames([new NamedPattern("v", "D...")], builtIns: false));
    }

    [Fact]
    public void Velocity_length_choke_and_the_voice_map_follow_the_web()
    {
        Assert.Equal([0, 4, 7, 9, 3], ".oxX3".Select(StepPatterns.VelocityOf));
        Assert.Equal("5...", StepPatterns.WithVelocity("x...", 0, 5, 4));
        Assert.Equal("....", StepPatterns.WithVelocity("x...", 0, 0, 4));
        Assert.Equal("9...", StepPatterns.WithVelocity("....", 0, 20, 4));
        DrumVoice shorter = StepPatterns.WithLength(new DrumVoice("kick", "x.x.....", 8), 2, 8);
        Assert.Equal(2, shorter.Length);
        Assert.Equal("x.x.x.x.", shorter.Steps);   // the first cells repeat, as the engine plays them
        Assert.Equal("kick:x.", StepPatterns.FormatDrums([shorter]));
        IReadOnlyDictionary<string, IReadOnlyList<string>> choke = StepPatterns.ParseChoke("openhat:hat, Pedal;crash:");
        Assert.Equal(["hat", "pedal"], choke["openhat"]);
        Assert.Equal("openhat:hat,pedal", StepPatterns.FormatChoke(choke));
        Assert.Equal("clap:kick;openhat:hat,pedal", StepPatterns.WithChoke(choke, "clap", " kick "));
        Assert.Equal(string.Empty, StepPatterns.WithChoke(StepPatterns.ParseChoke("openhat:hat"), "openhat", ""));
        IReadOnlyDictionary<string, string> map = StepPatterns.ParseVoiceMap("Kick:extra/boom;snare:pack:x/snare");
        Assert.Equal("extra/boom.wav", StepPatterns.VoiceSamplePath("kick", map, "kit/tape"));
        Assert.Equal(string.Empty, StepPatterns.VoiceSamplePath("snare", map, "kit/tape"));
        Assert.Equal("kit/tape/hat.wav", StepPatterns.VoiceSamplePath("hat", map, "\"kit/tape\""));
        Assert.Equal(string.Empty, StepPatterns.VoiceSamplePath("hat", map, "kits/a.sfz"));
        Assert.Equal(string.Empty, StepPatterns.VoiceSamplePath("hat", map, string.Empty));
        Assert.Equal(-24, StepPatterns.Typed("-100", -24, 12, 0));
        Assert.Equal(3, StepPatterns.Typed("2.6", -24, 12, 0));
        Assert.Equal(7, StepPatterns.Typed("loud", -24, 12, 7));
        Assert.Equal(7, StepPatterns.Typed("1e999", -24, 12, 7));
    }

    [Fact]
    public void A_grid_that_says_a_named_pattern_is_written_as_its_name_only_at_sixteen_steps()
    {
        IReadOnlyList<DrumVoice> beat = StepPatterns.ParseDrums("beat-A", 16).Voices;
        Assert.Equal("beat-A", StepPatterns.NameOf(beat, 16));
        Assert.Null(StepPatterns.NameOf(beat.Select(v => v with { Mute = true }).ToList(), 16));
        Assert.Null(StepPatterns.NameOf(StepPatterns.ParseDrums("beat-A", 8).Voices, 8));
        Assert.Equal(["tom"], StepPatterns.MissingVoices([new DrumVoice("kick", "x", 1), new DrumVoice("tom", "x", 1)], ["kick", "snare"]));
    }

    [Fact]
    public void The_kit_lists_its_wav_files_and_a_path_outside_the_project_is_never_read()
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-kit-" + Path.GetRandomFileName());
        string outside = Path.Combine(Path.GetTempPath(), "ample-kit-outside-" + Path.GetRandomFileName() + ".wav");
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "kit", "tape"));
            File.WriteAllBytes(Path.Combine(root, "kit", "tape", "Kick.wav"), [1, 2, 3]);
            File.WriteAllBytes(Path.Combine(root, "kit", "tape", "snare.wav"), [4]);
            File.WriteAllText(Path.Combine(root, "kit", "tape", "notes.txt"), "not a voice");
            File.WriteAllBytes(outside, [9]);
            DrumKit kit = DrumKitVoices.Of(root, "\"kit/tape\"");
            Assert.Equal(["kick", "snare"], kit.Voices);
            Assert.True(kit.Listed);
            Assert.False(kit.BuiltIn);
            Assert.True(DrumKitVoices.Of(root, "kit/none").BuiltIn);
            Assert.True(DrumKitVoices.Of(root, string.Empty).BuiltIn);
            Assert.False(DrumKitVoices.Of(root, "kits/a.sfz").Listed);
            Assert.True(DrumKitVoices.Of(root, "../" + Path.GetFileName(root)).BuiltIn);   // a folder outside the project is not listed
            Assert.Equal([1, 2, 3], DrumKitVoices.ReadSample(root, "kit/tape/Kick.wav"));
            Assert.Null(DrumKitVoices.ReadSample(root, "../" + Path.GetFileName(outside)));
            Assert.Null(DrumKitVoices.ReadSample(root, outside));
            Assert.Null(DrumKitVoices.ReadSample(root, "kit/tape/none.wav"));
            Assert.Null(DrumKitVoices.ReadSample(root, ".ample/x.wav"));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            if (File.Exists(outside)) File.Delete(outside);
        }
    }

    [Fact]
    public void The_editor_of_a_named_pattern_writes_the_patterns_line_and_a_voice_field_writes_its_option()
    {
        List<IReadOnlyList<(string Name, string Value)>> writes = [];
        Dictionary<string, string> values = new(StringComparer.Ordinal)
        {
            ["pattern"] = "beat-A",
            ["patterns"] = "verse=kick:x... snare:..x.",
            ["song"] = "verse*2",
        };
        RunSta(() =>
        {
            StepEditorContext context = new("test\nnamed", key => values.TryGetValue(key, out string? v) ? v : string.Empty, 4, 1, writes.Add);
            FrameworkElement editor = StepEditors.Drums(context);
            ComboBox chooser = Find<ComboBox>(editor).First(c => System.Windows.Automation.AutomationProperties.GetName(c) == "Pattern");
            Border holder = new() { Child = editor };
            chooser.SelectedIndex = 1;   // verse: the grid of the named pattern is drawn, the song is not changed
            Assert.Empty(writes);
            Assert.Equal("verse", StepEditors.ChosenPattern("test\nnamed"));
            FrameworkElement shown = (FrameworkElement)holder.Child;
            Button cell = Find<Button>(shown).First(b => System.Windows.Automation.AutomationProperties.GetName(b) == "kick step 2");
            cell.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            TextBox level = Find<TextBox>(shown).First(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Level of snare");
            level.Text = "-3";
            level.RaiseEvent(new System.Windows.Input.KeyboardFocusChangedEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, 0, level, null)
            {
                RoutedEvent = UIElement.LostKeyboardFocusEvent,
            });
        });
        Assert.Equal(2, writes.Count);
        Assert.Equal(("patterns", "verse=kick:xx.. snare:..x."), Assert.Single(writes[0]));
        Assert.Equal(("patterns", "verse=kick:x... snare:..x.@l-3"), Assert.Single(writes[1]));
    }

    [Fact]
    public void A_voice_line_that_follows_another_line_shows_the_grid_the_build_plays()
    {
        // ghost follows hat, which a later line makes; the written hat (x...) is replaced, so ghost must not show the written one shifted
        Dictionary<string, string> values = new(StringComparer.Ordinal)
        {
            ["pattern"] = "hat:x... kick:x...",
            ["ghost"] = "= hat | shift(1/16)",
            ["hat"] = "= every(1/8)",
        };
        List<string> notes = [];
        RunSta(() =>
        {
            StepEditorContext context = new("test\nlines", key => values.TryGetValue(key, out string? v) ? v : string.Empty, 16, 4, _ => { })
            {
                Written = values,
            };
            notes.AddRange(Find<TextBlock>(StepEditors.Drums(context)).Select(t => t.Text).Where(t => t.EndsWith("(generated)", StringComparison.Ordinal)));
        });
        Assert.Equal(["ghost = hat | shift(1/16)  →  .x.x.x.x.x.x.x.x (generated)", "hat = every(1/8)  →  x.x.x.x.x.x.x.x. (generated)"], notes);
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
        WpfThread.Run(() =>
        {
            try { body(); }
            catch (Exception exception) { failure = exception; }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }
}
