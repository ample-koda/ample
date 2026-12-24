using Ample.Audio.Engine;
using Ample.Audio.Instruments;
using Ample.Core.Tests.Instruments;
using Ample.Language;
using static Ample.Audio.Engine.SampledInstruments;

namespace Ample.Core.Tests;

/// <summary>
/// A voice of the live keys is made once and armed for each note, on the audio thread; the same voice makes the takes of a build, on more threads. What a build needs (locks, a kept
/// release, an early end) may not reach the keys: no lock there, nothing of the note before, and a note that is still held never ends by itself.
/// </summary>
public sealed class Sf2LiveVoiceTests : IDisposable
{
    private const int Rate = 44100;
    private readonly string folder = Directory.CreateTempSubdirectory("ample-live-voice-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    // two looped zones: a short release below key 60, a long one from it on; the third (from 90) falls to silence while it is held
    private Sf2Plan Plan()
    {
        static Sf2Fixture.Zone Zone(int low, int high, params (ushort, short)[] more) =>
            new([(Sf2Fixture.KeyRange, Sf2Fixture.Range(low, high)), .. more, (Sf2Fixture.SampleModes, (short)1), (Sf2Fixture.SampleId, (short)0)]);
        File.WriteAllBytes(Path.Combine(folder, "live.sf2"), Sf2Fixture.Build(
            [("tone", 512, (32u, 480u), 60)],
            [("lead", [Zone(0, 59, (38, -4000)), Zone(60, 89, (38, -1000)), Zone(90, 127, (36, -4000), (37, 1440), (38, -1000))])],
            [("Lead", 5, 0, [new Sf2Fixture.Zone((Sf2Fixture.Instrument, 0))])]));
        BlockNode block = new() { Type = "gm", Name = "gm" };
        foreach ((string name, string value) in new[] { ("file", "live.sf2"), ("program", "5"), ("level", "raw") }) block.Parameters.Add(new Parameter(name, value, 0));
        RenderRequest request = new(block, EngineRig.Spec.Templates["gm"], Rate, Rate * 2, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]>(), 0, folder);
        Sf2Plan plan = Gm.PlanOf(request, CancellationToken.None);
        Sf2Voice.Warm(plan, 1L << 24);
        return plan;
    }

    private static Sf2Voice Pooled(Sf2Plan plan) =>
        new(plan, new Sf2NoteScratch(plan.Regions.Max(z => z.Generators?.Length ?? 1), plan.Regions.Max(z => z.Modulators?.Length ?? 0)));

    private static void Arm(Sf2Voice voice, Sf2Plan plan, int key) =>
        Assert.True(voice.Arm(plan, plan.Regions.Single(z => key >= z.KeyLo && key <= z.KeyHi), key, 100, new Sf2LiveChannel()));

    // the note held for some frames, then its whole release
    private static List<long> Play(Sf2Voice voice, int held)
    {
        List<long> sound = [];
        Sf2Frame f = default;
        for (int i = 0; i < Rate * 4 && voice.Next(ref f, lean: true); i++)
        {
            sound.Add(f.Left);
            if (i + 1 == held) voice.LetGo();
        }

        return sound;
    }

    [Fact]
    public void A_voice_that_is_armed_again_has_nothing_of_the_release_before()
    {
        Sf2Plan plan = Plan();
        Sf2Voice used = Pooled(plan), fresh = Pooled(plan);
        Arm(used, plan, 72);
        List<long> longer = Play(used, 500);
        Arm(used, plan, 48);   // let go at the same frame, with a much shorter release
        List<long> again = Play(used, 500);
        Arm(fresh, plan, 48);
        Assert.Equal(Play(fresh, 500), again);
        Assert.True(longer.Count > 2 * again.Count, $"{longer.Count} and {again.Count} frames: the zones have one release, so this test says nothing");
    }

    [Fact]
    public void A_note_that_is_held_goes_on_at_silence_and_ends_only_after_it_was_let_go()
    {
        Sf2Plan plan = Plan();
        Sf2Voice voice = Pooled(plan);
        Arm(voice, plan, 96);
        Sf2Frame f = default;
        bool silent = false;
        for (int i = 0; i < Rate; i++)
        {
            Assert.True(voice.Next(ref f, lean: true), $"the held note ended at frame {i}");   // a key or a pedal that is down
            if (i > Rate / 2) silent = f.Left == 0;
        }

        Assert.True(silent, "the note never fell to silence: this test says nothing");
        voice.LetGo();
        Assert.False(voice.Next(ref f, lean: true));
        Assert.True(voice.Done);
    }

    [Fact]
    public async Task The_audio_thread_waits_for_no_lock_and_the_cutoffs_are_made_once()
    {
        Sf2Plan plan = Plan();
        Sf2Voice voice = Pooled(plan);
        Task<int> played;
        lock (plan.Samples)
        {
            lock (plan.Smoothed)
            {
                played = Task.Run(() =>
                {
                    Arm(voice, plan, 84);   // two octaves above its root: it reads a smoothed copy
                    return Play(voice, 200).Count;
                });
#pragma warning disable xUnit1031 // the locks belong to this thread: it may not leave it while the other one plays
                Assert.True(played.Wait(TimeSpan.FromSeconds(30)), "the note waited for a lock of the build");
#pragma warning restore xUnit1031
            }
        }

        Assert.True(await played > 200);
        Assert.Same(plan.Cutoffs, (plan with { GainQ15 = 1000 }).Cutoffs);   // another gain of the block makes no new table
    }
}
