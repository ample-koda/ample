using System.IO;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>Sound sets, decision C: a knob changes the sound for now, Keep writes the values, and the song of the set is never touched. Nothing opens a window.</summary>
public sealed class SoundSetEditsTests : IDisposable
{
    private const string Text =
        "ample 3\n\nmidi-clip phrase {\n  chords C Am\n  bars 2\n}\n\nsynth lead {\n  wave triangle\n  gain -9 dB\n  from phrase.notes -> notes\n}\n\n"
        + "synth bass {\n  wave saw\n  gain -6 dB\n  from phrase.notes -> notes\n}\n\nreverb room {\n  size 35%\n  mix 35%\n  from lead.audio -> audio\n}\n\n"
        + "bus out {\n  from room.audio -> audio1\n}\n";

    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    private readonly string root = Directory.CreateTempSubdirectory("ample-set-edits-").FullName;

    public SoundSetEditsTests()
    {
        Directory.CreateDirectory(Path.Combine(root, ".ample"));
        File.WriteAllText(Path.Combine(root, ".ample", "project.json"), "{}");
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions());

    private string Write(string text = Text)
    {
        string path = Path.Combine(root, "other.amplet");
        File.WriteAllText(path, text);
        return path;
    }

    private SoundSet Load(string path) => SoundSets.Load(path, root, Parse).Set!;

    private static string ValueIn(string text, string block, string name) =>
        Parse(text).Blocks.First(b => b.Name == block).Parameters.Last(p => p.Name == name).Value;

    [Fact]
    public async Task A_changed_value_is_the_sound_that_plays_and_the_text_that_Keep_brings()
    {
        string path = Write();
        byte[] before = File.ReadAllBytes(path);
        SoundSetState state = new(new SoundSetSettings());
        Assert.True(state.Choose(Load(path), "lead", null, null));
        Assert.Null(state.Edit("lead", "gain", "-12 dB"));
        Assert.True(state.IsChanged);
        Assert.True(state.Differs("lead", "gain"));
        Assert.Equal("-12 dB", ValueIn(state.Set!.AsOrigin().Text, "lead", "gain"));   // Keep has it at once
        await state.PrepareAsync();   // the sound that plays follows when it is made, as the Studio does after every turn
        Assert.Equal("-12 dB", ValueIn(state.Set!.Text, "lead", "gain"));
        Assert.Equal("-12 dB", state.Set.Document.Blocks.First(b => b.Name == "lead").Parameters.Last(p => p.Name == "gain").Value);   // what is heard
        Assert.Equal("-12 dB", ValueIn(state.Set.AsOrigin().Text, "lead", "gain"));   // what Keep writes: the same text
        Assert.Equal("-9 dB", ValueIn(state.Set.Source!.Text, "lead", "gain"));
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public void A_value_of_an_effect_after_the_instrument_changes_too()
    {
        SoundSetState state = new(new SoundSetSettings());
        state.Choose(Load(Write()), "lead", null, null);
        Assert.Null(state.Edit("room", "mix", "50%"));
        Assert.Equal("50%", ValueIn(state.Set!.AsOrigin().Text, "room", "mix"));
        Assert.Equal("-9 dB", ValueIn(state.Set.AsOrigin().Text, "lead", "gain"));
    }

    [Fact]
    public async Task Keep_has_the_values_of_the_moment_it_is_kept_not_of_the_first_note()
    {
        SoundSetState state = new(new SoundSetSettings());
        state.Choose(Load(Write()), "lead", null, null);
        state.Edit("lead", "gain", "-12 dB");
        await state.PrepareAsync();
        SoundSet heard = state.Set!;
        state.Edit("lead", "gain", "-3 dB");
        Assert.Equal("-12 dB", ValueIn(heard.Text, "lead", "gain"));
        Assert.Equal("-3 dB", ValueIn(heard.AsOrigin().Text, "lead", "gain"));
    }

    [Fact]
    public void Reset_puts_the_values_of_the_other_song_back()
    {
        SoundSetState state = new(new SoundSetSettings());
        state.Choose(Load(Write()), "lead", null, null);
        state.Edit("lead", "gain", "-12 dB");
        Assert.True(state.Reset());
        Assert.False(state.IsChanged);
        Assert.False(state.Differs("lead", "gain"));
        Assert.Equal("-9 dB", ValueIn(state.Set!.AsOrigin().Text, "lead", "gain"));
        Assert.False(state.Reset());
    }

    [Fact]
    public void Two_sounds_keep_their_own_changes_also_when_another_is_chosen_and_back()
    {
        SoundSetState state = new(new SoundSetSettings());
        state.Choose(Load(Write()), "lead", null, null);
        state.Edit("lead", "gain", "-12 dB");
        Assert.Equal("bass", state.Step(1));
        Assert.False(state.IsChanged);
        Assert.Equal("-6 dB", ValueIn(state.Set!.Text, "bass", "gain"));
        state.Edit("bass", "gain", "-2 dB");
        Assert.Equal("lead", state.Step(1));
        Assert.Equal("-12 dB", ValueIn(state.Set!.Text, "lead", "gain"));
        Assert.Equal("-6 dB", ValueIn(state.Set.Text, "bass", "gain"));   // the change of the other sound is not in this one
        state.Close();
        state.Choose(Load(Write()), "bass", null, null);   // chosen again from the file
        Assert.Equal("-2 dB", ValueIn(state.Set!.Text, "bass", "gain"));
        Assert.True(state.Reset());
        Assert.Equal("-6 dB", ValueIn(state.Set!.Text, "bass", "gain"));
        state.Step(1);
        Assert.Equal("-12 dB", ValueIn(state.Set!.Text, "lead", "gain"));   // the reset is of one sound
    }

    [Fact]
    public void A_value_that_cannot_change_is_refused_with_a_reason_and_kept_out()
    {
        SoundSetState state = new(new SoundSetSettings());
        state.Choose(Load(Write()), "lead", null, null);
        Assert.Equal("Not on the way of the sound", state.Edit("phrase", "bars", "4"));
        Assert.Equal("Not on the way of the sound", state.Edit("bass", "gain", "-1 dB"));
        Assert.Equal("Not in the song", state.Edit("nothing", "gain", "-1 dB"));
        Assert.False(state.IsChanged);
        Assert.Equal(Text, state.Set!.Text);
    }

    [Fact]
    public void A_song_that_changed_on_disk_keeps_the_values_that_still_fit_and_never_stops()
    {
        string path = Write();
        SoundSetState state = new(new SoundSetSettings());
        state.Choose(Load(path), "lead", null, null);
        state.Edit("lead", "gain", "-12 dB");
        state.Edit("room", "mix", "50%");
        state.Close();
        // the other song lost its reverb and got another gain on its own: the file wins for what was not changed here
        Write(Text.Replace("reverb room {\n  size 35%\n  mix 35%\n  from lead.audio -> audio\n}\n", string.Empty, StringComparison.Ordinal)
            .Replace("from room.audio", "from lead.audio", StringComparison.Ordinal).Replace("wave triangle", "wave square", StringComparison.Ordinal));
        state.Choose(Load(path), "lead", null, null);
        string made = state.Set!.Text;
        Assert.Equal("-12 dB", ValueIn(made, "lead", "gain"));
        Assert.Equal("square", ValueIn(made, "lead", "wave"));
        Assert.NotNull(state.Said);
        Assert.Equal(1, state.ChangedCount);
    }

    [Fact]
    public async Task The_same_text_is_what_the_value_is_written_with_and_the_rule_is_switched_off_by_no_edit()
    {
        SoundSetState state = new(new SoundSetSettings());
        state.Choose(Load(Write()), "lead", null, null);
        // without an edit the sound is the song of the set as it is, so a test that sees a changed text proves the edit
        Assert.Equal(Text, state.Set!.Text);
        state.Edit("lead", "gain", "-12 dB");
        await state.PrepareAsync();
        Assert.NotEqual(Text, state.Set!.Text);
    }

    [Fact]
    public void Dropping_a_value_is_a_new_version_so_a_cache_of_the_old_list_is_not_used()
    {
        SetEdits edits = new();
        SetValue gain = new("lead", "gain", "-12 dB"), mix = new("room", "mix", "50%");
        edits.Put("k", gain);
        edits.Put("k", mix);
        int before = edits.VersionOf("k");
        edits.Drop("k", [mix]);
        Assert.NotEqual(before, edits.VersionOf("k"));
        Assert.Equal(gain, Assert.Single(edits.Of("k")));
    }

    [Fact]
    public async Task Fifty_edits_in_a_row_parse_nothing_where_they_are_made_and_the_last_value_plays_at_the_end()
    {
        List<int> parsed = [];
        bool counting = false;
        AmpleDocument Counted(string text)
        {
            if (counting) lock (parsed) parsed.Add(Environment.CurrentManagedThreadId);
            return Parse(text);
        }

        SoundSetState state = new(new SoundSetSettings());
        state.Choose(SoundSets.Load(Write(), root, Counted).Set!, "lead", null, null);
        counting = true;
        for (int i = 1; i <= 50; i++)
        {
            Assert.Null(state.Edit("lead", "gain", $"-{i} dB", i / 100.0, $"-{i} dB"));
            Assert.NotNull(state.Set);   // asked after every turn, as the panel and the knobs do
            Assert.Equal(i / 100.0, state.HeldOf("lead", "gain")!.Value.Norm);
        }

        lock (parsed) Assert.Empty(parsed);
        await state.PrepareAsync();
        Assert.Equal("-50 dB", ValueIn(state.Set!.Text, "lead", "gain"));
        Assert.Equal("-50 dB", ValueIn(state.Set.AsOrigin().Text, "lead", "gain"));
    }

    [Fact]
    public void A_knob_that_goes_on_from_where_it_was_turned_not_from_the_text_of_the_set()
    {
        SoundSetState state = new(new SoundSetSettings());
        state.Choose(Load(Write()), "lead", null, null);
        for (int click = 1; click <= 10; click++) state.Edit("lead", "gain", $"-{20 - click} dB", click / 10.0, $"-{20 - click} dB");
        Assert.Equal(1.0, state.HeldOf("lead", "gain")!.Value.Norm);
        Assert.Equal("-10 dB", state.HeldOf("lead", "gain")!.Value.Text);
        Assert.Equal("-10 dB", state.ChangedValue("lead", "gain"));
        Assert.Null(state.HeldOf("room", "mix"));
        state.Reset();
        Assert.Null(state.HeldOf("lead", "gain"));
    }

    [Fact]
    public async Task A_reset_while_the_sound_is_being_made_wins()
    {
        using ManualResetEventSlim gate = new();
        bool slow = false;
        AmpleDocument Slow(string text)
        {
            if (slow) gate.Wait();
            return Parse(text);
        }

        SoundSetState state = new(new SoundSetSettings());
        state.Choose(SoundSets.Load(Write(), root, Slow).Set!, "lead", null, null);
        state.Edit("lead", "gain", "-12 dB");
        slow = true;
        Task running = state.PrepareAsync();
        Assert.True(state.Reset());
        slow = false;
        gate.Set();
        await running;
        Assert.False(state.IsChanged);
        Assert.Equal(Text, state.Set!.Text);
    }

    [Fact]
    public async Task A_result_that_a_newer_turn_has_passed_is_heard_while_the_next_one_is_made()
    {
        using ManualResetEventSlim gate = new();
        bool slow = false;
        AmpleDocument Slow(string text)
        {
            if (slow) gate.Wait();
            return Parse(text);
        }

        SoundSetState state = new(new SoundSetSettings());
        state.Choose(SoundSets.Load(Write(), root, Slow).Set!, "lead", null, null);
        state.Edit("lead", "gain", "-12 dB");
        slow = true;
        List<string?> heard = [];
        Task running = state.PrepareAsync(() => heard.Add(ValueIn(state.Set!.Text, "lead", "gain")));
        state.Edit("lead", "gain", "-9 dB");   // the hand goes on while the first sound is made
        gate.Set();
        await running;
        Assert.Equal(["-12 dB"], heard);
        Assert.Equal("-9 dB", ValueIn(state.Set!.Text, "lead", "gain"));
    }

    [Fact]
    public void A_step_leaves_what_was_said_of_the_sound_before_behind()
    {
        string path = Write();
        SoundSetState state = new(new SoundSetSettings());
        state.Choose(Load(path), "lead", null, null);
        state.Edit("room", "mix", "50%");
        state.Close();
        Write(Text.Replace("reverb room {\n  size 35%\n  mix 35%\n  from lead.audio -> audio\n}\n", string.Empty, StringComparison.Ordinal)
            .Replace("from room.audio", "from lead.audio", StringComparison.Ordinal));
        state.Choose(Load(path), "lead", null, null);
        Assert.NotNull(state.Said);
        state.Step(1);
        Assert.Null(state.Said);
    }

    [Fact]
    public void Keep_brings_the_changed_values_with_the_instrument()
    {
        SoundSetState state = new(new SoundSetSettings());
        state.Choose(Load(Write()), "lead", null, null);
        state.Edit("lead", "gain", "-12 dB");
        SoundSet heard = state.Set!;
        KeptPart part = new(LiveTarget.Melody, null, [new KeptNote(0, 1, 60, 100)], [], 0, 4, false) { Sound = new TakenSound("lead", "lead", null) { Set = heard, SetPath = heard.Path } };
        TakeSounds sounds = new(0);
        Assert.Equal("-12 dB", ValueIn(sounds.OriginOf(part)!.Text, "lead", "gain"));
    }
}
