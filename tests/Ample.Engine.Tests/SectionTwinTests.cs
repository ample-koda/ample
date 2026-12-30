using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Pulse;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The live twins of the 2.0 effects (plan instrument-depth ID15, Fuse): fed the same stereo sound in buffers of an odd size, a twin gives the build's
/// samples one for one; a value it cannot play (a curve) gives no twin and a reason, and the build is untouched.
/// </summary>
public sealed class SectionTwinTests
{
    private const int Rate = 16000;
    private const int Frames = Rate;

    private const string PeqMidSide =
        "  band 1 { type lowcut  hz 120 Hz  slope 36 }\n  band 2 { hz 900 Hz  gain 5 dB  q 2  stereo mid }\n"
        + "  band 7 { type highshelf  hz 5000 Hz  gain -6 dB  stereo side }\n  output { gain -2 dB }\n";

    private const string PeqDynamic =
        "  band 3 { hz 1500 Hz  gain -8 dB  dynamic above  threshold -30 dB  ratio 4  attack 3 ms  release 60 ms }\n"
        + "  band 4 { type tilt  hz 1000 Hz  gain 3 dB  stereo left }\n  band 5 { type bandpass  hz 2000 Hz  q 1  slope 24  stereo right }\n";

    private static string Song(string type, string body) =>
        $"composition \"x\" {{ ample 1  tempo 120  master-seed 7 }}\n\n{type} e {{\n{body}}}\n\nmaster out {{\n  from e.audio -> audio\n}}\n";

    private static BlockNode Block(string type, string body)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        // in the declared units, as the build and the readers of the program hand a block on
        return UnitValues.Normalize(Parser.Parse(Song(type, body), EngineRig.Spec).Blocks.Single(b => b.Name == "e"), EngineRig.Spec.Templates[type].Sections);
    }

    // a stereo sound with different sides and low parts (for the mono-below filter)
    private static StereoBuffer Input() => new(
        [.. Enumerable.Range(0, Frames).Select(i => (short)((i * 7919 % 20000) - 10000))],
        [.. Enumerable.Range(0, Frames).Select(i => (short)(((i * 104729 % 16000) - 8000) + ((i / 40 % 2) * 6000) - 3000))]);

    // a key that is quiet, then loud, and shorter than the sound
    private static StereoBuffer Key() => new(
        [.. Enumerable.Range(0, Frames * 3 / 4).Select(i => (short)(((i * 7 % 200) - 100) * (i > Frames / 3 ? 150 : 4)))],
        [.. Enumerable.Range(0, Frames * 3 / 4).Select(i => (short)(((i * 13 % 300) - 150) * (i > Frames / 2 ? 90 : 2)))]);

    private static async Task<StereoBuffer> Build(BlockNode block, StereoBuffer input, int firstBar = 1, StereoBuffer? key = null, bool mono = false)
    {
        Dictionary<string, byte[]> inputs = new() { ["in"] = mono ? Wav.Encode(input.Left, Rate) : StereoWav.Encode(input, Rate) };
        if (key is not null) inputs["key"] = StereoWav.Encode(key, Rate);
        RenderRequest request = new(block, EngineRig.Spec.Templates[block.Type], Rate, Frames, firstBar, 1, new HashSet<int> { firstBar }, inputs, 1, Path.GetTempPath());
        byte[] audio = (await BuiltInRenderers.All.First(r => r.BlockType == block.Type).RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data;
        return ChannelAudio.Decode(audio).Buffer;
    }

    private static Func<string, string> Reader(BlockNode block) =>
        name => block.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? EngineRig.Spec.Templates[block.Type].Parameters.GetValueOrDefault(name) ?? string.Empty;

    private static EffectSections Sections(BlockNode block) => new(block.Sections, EngineRig.Spec.Templates[block.Type].Sections);

    private static IStreamingEffect? Twin(BlockNode block, int firstBar = 1) =>
        StreamingEffects.Create(block.Type, Reader(block), Rate, 2, timing: Ample.Testing.TwinTimings.Sixteen(firstBar, Frames, Rate, Rate), sections: Sections(block));

    // runs the twin in buffers of 333 frames and names the first frame that differs from the build
    // (a twin with a look-ahead gets that many frames of silence more, as the chain runs the take ahead, and its first frames are dropped)
    private static void SameAsBuild(IStreamingEffect twin, StereoBuffer input, StereoBuffer built, StereoBuffer? key = null, bool mono = false)
    {
        int late = twin.LatencyFrames, total = Frames + late;
        int[] live = new int[total * 2], keyed = new int[total * 2];
        for (int i = 0; i < Frames; i++)
        {
            live[i * 2] = input.Left[i];
            live[(i * 2) + 1] = mono ? input.Left[i] : input.Right[i];
        }

        for (int i = 0; key is not null && i < key.Left.Length && i < total; i++)
        {
            keyed[i * 2] = key.Left[i];
            keyed[(i * 2) + 1] = key.Right[i];
        }

        // past its end the key feeds something loud: the twin must hear 0 there, as the build does
        for (int i = key?.Left.Length ?? total; i < total; i++) keyed[i * 2] = keyed[(i * 2) + 1] = 20000;
        if (twin is IKeyedStreamingEffect withKey && key is not null) withKey.KeyFrames = key.Left.Length;
        for (int at = 0; at < total; at += 333)
        {
            int n = Math.Min(333, total - at);
            if (key is not null) ((IKeyedStreamingEffect)twin).Process(live.AsSpan(at * 2, n * 2), keyed.AsSpan(at * 2, n * 2), n, at);
            else twin.Process(live.AsSpan(at * 2, n * 2), n, at);
        }

        for (int i = 0; i < Frames; i++)
        {
            int l = live[(i + late) * 2], r = live[((i + late) * 2) + 1];
            if (l != built.Left[i] || r != built.Right[i]) Assert.Fail($"frame {i}: build {built.Left[i]} {built.Right[i]}, twin {l} {r}");
        }
    }

    [Theory]
    [InlineData("compressor", "  threshold -24 dB\n  ratio 6\n  curve { type vintage  knee 4 dB }\n  detector { mode rms  window 7 ms  lookahead 3.3 ms }\n", false)]
    [InlineData("compressor", "  threshold -30 dB\n  key { low-cut 200 Hz  high-cut 3000 Hz }\n  time { hold 12 ms  auto-release on }\n", true)]
    [InlineData("compressor", "  mode nectar\n  threshold -20 dB\n  ratio 4\n  curve { knee 3 dB }\n  key { low-cut 150 Hz }\n  output { mix 85  auto-gain on }\n", true)]
    [InlineData("compressor", "  mode nectar\n  threshold -28 dB\n  ratio 8\n  output { mix 100 }\n", false)]
    [InlineData("gate", "  threshold -20 dB\n  attack 2 ms\n  hold 30 ms\n  release 60 ms\n  curve { ratio 6  knee 4 dB  range 40 dB  hysteresis 3 dB }\n", false)]
    [InlineData("gate", "  threshold -26 dB\n  detector { mode rms  window 5 ms  link 50 %  lookahead 2.4 ms }\n  output { mix 70 }\n", false)]
    [InlineData("gate", "  threshold -30 dB\n  key { low-cut 120 Hz  high-cut 4000 Hz }\n  detector { lookahead 1.1 ms }\n", true)]
    [InlineData("reverb", "  room { model nectar }\n  nectar { size 0.4  decay 0.05  wet 0.5  modulation-rate 0.7 Hz  modulation-depth 1 ms }\n", false)]
    [InlineData("reverb", "  room { model nectar }\n  nectar { shape tank  wet 0.5 }\n", false)]
    [InlineData("limiter", "  ceiling -3 dB\n  release 80 ms\n  lookahead 3 ms\n  input { gain 6 dB }\n  time { attack 1.5 ms  hold 4 ms  curve linear }\n", false)]
    [InlineData("limiter", "  ceiling -6 dB\n  lookahead 2 ms\n  input { gain 9 dB }\n  detector { true-peak on  oversample 4  link 70 % }\n  clip { amount 40 %  shape sine }\n", false)]
    [InlineData("limiter", "  ceiling -2 dB\n  release 150 ms\n  input { gain 10 dB }\n  time { auto-release on  curve slow }\n  curve { knee 3 dB }\n  output { mix 80  auto-gain on }\n", false)]
    [InlineData("limiter", "  ceiling -12 dB\n  lookahead 1 ms\n  key { low-cut 100 Hz  high-cut 5000 Hz }\n  time { curve fast }\n", true)]
    [InlineData("limiter", "  ceiling -4 dB\n  lookahead 0 ms\n  input { gain 7 dB }\n  detector { true-peak on  oversample 8 }\n  clip { amount 100 % }\n", true)]
    [InlineData("peq", "  band 1 { hz 600 Hz  gain 5 dB }\n  band 2 { hz 3000 Hz  gain -4 dB  stereo side }\n  band 3 { hz 200 Hz  gain 3 dB  stereo mid  dynamic below  threshold -20 dB }\n", false)]
    [InlineData("eq", "  low { gain -4 dB }\n  high { gain 3 dB  hz 4000 Hz }\n", false)]
    public async Task A_2_0_effect_with_a_key_or_a_mono_input_gives_the_samples_of_the_build(string type, string body, bool withKey)
    {
        BlockNode block = Block(type, body);
        StereoBuffer input = Input(), key = Key();
        foreach (bool mono in new[] { false, true })
        {
            StereoBuffer? heard = withKey ? key : null;
            StreamTiming timing = Ample.Testing.TwinTimings.Sixteen(1, Frames, Rate, Rate);
            IStreamingEffect twin = StreamingEffects.Create(
                type, Reader(block), Rate, 2, mono, timing, keyed: withKey, sections: Sections(block))
                ?? throw new InvalidOperationException(
                    "no twin: " + StreamingEffects.SectionedReason(type, Reader(block), Rate, 2, Sections(block), timing, withKey));
            StereoBuffer built = await Build(block, input, key: heard, mono: mono);
            SameAsBuild(twin, input, mono && type != "reverb" ? new StereoBuffer(built.Left, built.Left) : built, heard, mono);   // a reverb widens a mono input
        }
    }

    [Theory]
    [InlineData("width", "  image { width 250 }\n")]
    [InlineData("width", "  image { width 60  mid 80 %  side 150 % }\n")]
    [InlineData("width", "  image { width 180  mono-below 150 Hz }\n")]
    [InlineData("width", "  image { width 0 }\n")]
    [InlineData("chorus", "  voices { count 3  delay 12 ms  dry 70 % }\n  stereo { spread 60 %  phase 45 deg }\n")]
    [InlineData("chorus", "  depth 7.5 ms\n  period 900 ms\n  mix 40 %\n  lfo { shape random }\n  feedback { amount 35 % }\n  tone { low-cut 120 Hz  high-cut 5000 Hz }\n")]
    [InlineData("chorus", "  voices { count 2 }\n  lfo { rate 1/8  shape sine }\n", 3)]
    [InlineData("chorus", "  voices { count 4  delay 7.3 ms }\n  lfo { rate 2.3 Hz  shape square }\n", 2)]
    [InlineData("chorus", "  voices { model stereo-ensemble }\n")]
    [InlineData("chorus", "  voices { model stereo-ensemble }\n  stereo-ensemble { depth 15 %  level 45 % }\n", 2)]
    [InlineData("delay", "  time 37.3 ms\n  feedback 60 %\n  echo { mode pingpong  pan 30 % }\n  loop { low-cut 150 Hz  high-cut 4000 Hz  saturation 40 % }\n")]
    [InlineData("delay", "  time 25 ms\n  echo { mode cross  left 20 ms  right 31 ms  count 3  dry 80 % }\n  wobble { rate 1.7 Hz  depth 2 ms }\n", 2)]
    [InlineData("delay", "  sync 1/16\n  mix 50 %\n  echo { mode mono }\n  duck { amount 70 %  release 120 ms }\n  loop { freeze 40 % }\n")]
    [InlineData("delay", "  time 40 ms\n  echo { mode inverted }\n  loop { freeze on }\n")]
    [InlineData("delay", "  mix 60 %\n  taps { count 4  time 23 ms  gain-step -4 dB  pan -50 %  pan-step 30 % }\n")]
    [InlineData("delay", "  taps { count 3  time 30 ms  pitch-step 120 cents }\n", 3)]
    [InlineData("reverb", "  room { time 1.2 s  predelay 13 ms  type hall }\n  image { width 140 % }\n  tone { low-cut 90 Hz  high-cut 6000 Hz  colour 30 % }\n")]
    [InlineData("reverb", "  size 80 %\n  mix 40 %\n  room { type spring  dry 60 % }\n  reflections { early 50 %  late 70 % }\n  modulation { rate 0.7 Hz  depth 1.3 ms }\n")]
    [InlineData("reverb", "  room { type plate  freeze 60 % }\n  image { width 40 % }\n", 2)]
    [InlineData("reverb", "  room { type chamber  freeze on }\n  modulation { rate 1.1 Hz  depth 0.8 ms }\n")]
    [InlineData("reverb", "  room { model nectar }\n")]
    [InlineData("reverb", "  room { model nectar }\n  nectar { size 0.33  decay 0.05  damping 0.2  colour 0.3  low-cut 0.05  high-cut 0.4  wet 0.6  dry 0.8  predelay 0.1 }\n")]
    [InlineData("reverb", "  room { model nectar }\n  nectar { size 0.8  decay 0.04  damping 0.5  diffusion 0.6  wet 0.5  modulation-rate 0.7 Hz  modulation-depth 1.2 ms }\n", 3)]
    [InlineData("reverb", "  room { model nectar }\n  nectar { shape tank  size 0.5  decay 0.06  colour 0.2  wet 0.5  predelay 0.05  modulation-rate 1.1 Hz  modulation-depth 0.9 ms }\n", 2)]
    [InlineData("reverb", "  room { model freeverb }\n")]
    [InlineData("reverb", "  room { model freeverb }\n  freeverb { room-size 0.9  damping 0.2  width 0.3  wet 0.6  dry 0.3 }\n")]
    [InlineData("reverb", "  room { model freeverb }\n  freeverb { room-size 1  freeze 60 % }\n", 2)]
    [InlineData("reverb", "  room { model freeverb }\n  freeverb { wet 0.5  freeze auto(1:0, 2:100) }\n")]
    [InlineData("reverb", "  room { model freeverb }\n  freeverb { freeze auto(2:0, 3:100) }\n", 2)]
    [InlineData("reverb", "  room { model freeverb }\n  freeverb { flavour stk }\n")]
    [InlineData("reverb", "  room { model freeverb }\n  freeverb { flavour stk  room-size 0.9  damping 0.1  width 0.4  mix 0.5 }\n")]
    [InlineData("reverb", "  room { model kcybercity }\n  kcybercity { regen 0.8  position 0.3  dry-wet 0.7 }\n")]
    [InlineData("reverb", "  room { model freeverb }\n  freeverb { flavour stk  mix 0.6  freeze auto(2:0, 3:100) }\n", 2)]
    [InlineData("reverb", "  room { model alien-spaceship }\n")]
    [InlineData("reverb", "  room { model alien-spaceship }\n  alien-spaceship { regen 0.9  derez 0.3  filter 0.8  early 0.2  position 1  wet 0.8 }\n", 2)]
    [InlineData("compressor", "  threshold -26 dB\n  ratio 3\n  detector { stereo mid-side  link 40 %  lookahead 2 ms }\n  output { mix 60  auto-gain on }\n")]
    [InlineData("compressor", "  threshold -12 dB\n  ratio 0.6\n  curve { type soft  range 9 dB }\n  makeup 3 dB\n")]
    [InlineData("compressor", "  key { high-cut 900 Hz  listen on }\n")]
    [InlineData("gate", "  key { low-cut 300 Hz  listen on }\n")]
    [InlineData("limiter", "  input { gain 4 dB }\n  key { high-cut 2000 Hz  listen on }\n")]
    [InlineData("peq", PeqMidSide)]
    [InlineData("peq", PeqDynamic, 2)]
    [InlineData("peq", "  band1_type peak\n  band1_hz 400 Hz\n  band1_gain 4 dB\n  band 8 { type notch  hz 3000 Hz  q 4 }\n")]
    [InlineData("eq", "  low { gain 4 dB  hz 180 Hz  q 0.9 }\n  mid { gain -3 dB  q 1.5 }\n  high { gain 5 dB }\n  output { gain -1 dB }\n")]
    [InlineData("eq", "  low 3 dB\n  high_hz 5000 Hz\n  mid { hz 700 Hz  gain 2 dB }\n", 3)]
    [InlineData("peq", "  band 2 { hz 800 Hz  gain auto(1:0 dB, 2:6 dB) }\n")]
    [InlineData("eq", "  low { gain auto(1:0 dB, 2:6 dB) }\n")]
    [InlineData("width", "  image { width auto(1:0, 2:300) }\n")]
    [InlineData("chorus", "  depth auto(1:2 ms, 2:9 ms)\n  voices { count 2 }\n")]
    [InlineData("chorus", "  mix auto(1:0 %, 2:100 %)\n  voices { count 2 }\n")]
    [InlineData("delay", "  time auto(1:20 ms, 2:80 ms)\n  echo { mode pingpong }\n")]
    [InlineData("delay", "  feedback auto(1:10 %, 2:70 %)\n  echo { mode pingpong }\n")]
    [InlineData("delay", "  echo { mode pingpong }\n  loop { freeze auto(1:0, 2:100) }\n")]
    [InlineData("reverb", "  mix auto(1:10 %, 2:60 %)\n  room { type hall }\n")]
    [InlineData("reverb", "  room { type hall  freeze auto(1:0, 2:100) }\n")]
    public async Task A_2_0_effect_with_a_twin_gives_the_samples_of_the_build(string type, string body, int firstBar = 1)
    {
        BlockNode block = Block(type, body);
        StereoBuffer input = Input();
        IStreamingEffect twin = Twin(block, firstBar) ?? throw new InvalidOperationException($"{type} 2.0 has no twin");
        Assert.True(twin.Exact);
        SameAsBuild(twin, input, await Build(block, input, firstBar));
        Assert.True(new StreamingBlockFacts(Rate).TwinOf(block, EngineRig.Spec.Templates[type])!.Exists);
    }

    [Theory]
    [InlineData("width", "  image { width fadein(1) }\n")]
    [InlineData("chorus", "  depth fadein(1)\n  voices { count 2 }\n")]
    [InlineData("delay", "  time fadein(1)\n  echo { mode pingpong }\n")]
    [InlineData("compressor", "  threshold fadein(1)\n  output { mix 50 }\n")]
    [InlineData("peq", "  phase { mode linear  follow-curves on }\n  band 1 { hz 500 Hz  gain fadein(1) }\n")]
    [InlineData("eq", "  mid 2 dB\n  low_hz auto(1:100 Hz, 2:300 Hz)\n  output { gain 1 dB }\n")]
    public void A_2_0_effect_with_values_its_twin_cannot_play_has_no_twin_and_a_reason(string type, string body)
    {
        BlockNode block = Block(type, body);
        Assert.Null(Twin(block));
        string? why = StreamingEffects.SectionedReason(type, Reader(block), Rate, 2, Sections(block), Ample.Testing.TwinTimings.Sixteen(1, Frames, Rate, Rate));
        Assert.Contains("plays from its take", why, StringComparison.Ordinal);
        Assert.False(new StreamingBlockFacts(Rate).TwinOf(block, EngineRig.Spec.Templates[type])!.Exists);
    }

    // Pulse keeps a twin's state at a bar line and goes on from it: a twin that gets the saved state goes on as the twin it was saved from
    [Theory]
    [InlineData("width", "  image { width 180  mono-below 150 Hz }\n")]
    [InlineData("chorus", "  depth 7.5 ms\n  lfo { shape random }\n  feedback { amount 35 % }\n  tone { low-cut 120 Hz  high-cut 5000 Hz }\n")]
    [InlineData("chorus", "  voices { model stereo-ensemble }\n  stereo-ensemble { depth 70 % }\n")]
    [InlineData("delay", "  time 37.3 ms\n  feedback 60 %\n  echo { mode pingpong }\n  loop { saturation 40 % }\n  wobble { rate 1.7 Hz  depth 2 ms }\n")]
    [InlineData("delay", "  mix 60 %\n  taps { count 4  time 23 ms  gain-step -4 dB  pitch-step 120 cents }\n")]
    [InlineData("reverb", "  size 80 %\n  room { type spring  dry 60 % }\n  modulation { rate 0.7 Hz  depth 1.3 ms }\n")]
    [InlineData("reverb", "  room { model freeverb }\n  freeverb { room-size 0.9  damping 0.2  width 0.3  wet 0.6  dry 0.3 }\n")]
    [InlineData("reverb", "  room { model freeverb }\n  freeverb { flavour stk  room-size 0.9  damping 0.1  width 0.4  mix 0.5 }\n")]
    [InlineData("reverb", "  room { model kcybercity }\n  kcybercity { regen 0.8  position 0.3  dry-wet 0.7 }\n")]
    [InlineData("reverb", "  room { model alien-spaceship }\n  alien-spaceship { regen 0.8  derez 0.6  filter 0.4  wet 0.7 }\n")]
    [InlineData("compressor", "  threshold -26 dB\n  ratio 3\n  detector { stereo mid-side  link 40 %  lookahead 2 ms }\n  output { mix 60  auto-gain on }\n")]
    [InlineData("compressor", "  mode nectar\n  threshold -28 dB\n  ratio 8\n  output { mix 100 }\n")]
    [InlineData("gate", "  threshold -26 dB\n  detector { mode rms  window 5 ms  lookahead 2.4 ms }\n  hold 30 ms\n")]
    [InlineData("limiter", "  ceiling -6 dB\n  lookahead 2 ms\n  input { gain 9 dB }\n  detector { true-peak on  oversample 4 }\n  time { auto-release on }\n")]
    [InlineData("peq", PeqDynamic)]
    [InlineData("eq", "  low { gain 4 dB  hz 180 Hz }\n  high { gain 5 dB }\n")]
    public void A_twin_that_gets_a_saved_state_goes_on_as_the_twin_it_was_saved_from(string type, string body)
    {
        BlockNode block = Block(type, body);
        StereoBuffer input = Input();
        int[] all = new int[Frames * 2];
        for (int i = 0; i < Frames; i++)
        {
            all[i * 2] = input.Left[i];
            all[(i * 2) + 1] = input.Right[i];
        }

        static void Run(IStreamingEffect twin, int[] frames, int from, int to)
        {
            for (int at = from; at < to; at += 333) twin.Process(frames.AsSpan(at * 2, Math.Min(333, to - at) * 2), Math.Min(333, to - at), at);
        }

        int middle = (Frames / 2) + 137;
        IStatefulEffect first = Assert.IsAssignableFrom<IStatefulEffect>(Twin(block));
        int[] played = (int[])all.Clone();
        Run(first, played, 0, middle);
        long[] state = first.SaveState();
        Run(first, played, middle, Frames);

        IStatefulEffect second = (IStatefulEffect)Twin(block)!;
        second.RestoreState(state);
        int[] again = (int[])all.Clone();
        Run(second, again, middle, Frames);
        Assert.Equal(played[(middle * 2)..], again[(middle * 2)..]);

        // a twin that starts cold there plays something else (so the state is what carries it)
        int[] cold = (int[])all.Clone();
        Run(Twin(block)!, cold, middle, Frames);
        Assert.NotEqual(played[(middle * 2)..], cold[(middle * 2)..]);
    }

    // P1b of plan/pulse-live: a 2.0 twin takes the values its lanes read (a mix, a threshold, a feedback) and keeps its core with what rings
    public static TheoryData<string, string, string> Turns => new()
    {
        { "compressor", "  threshold -24 dB\n  ratio 6\n  detector { lookahead 2 ms }\n", "  threshold -16 dB\n  ratio 3\n  makeup 2 dB\n  detector { lookahead 2 ms }\n" },
        // the input peaks near -10 dB: the gate is open, then closes
        { "gate", "  threshold -20 dB\n  hold 30 ms\n  curve { ratio 6 }\n", "  threshold -3 dB\n  hold 30 ms\n  curve { ratio 6 }\n  output { mix 70 }\n" },
        { "limiter", "  ceiling -3 dB\n  input { gain 6 dB }\n", "  ceiling -3 dB\n  input { gain 11 dB }\n  output { mix 80 }\n" },
        { "reverb", "  size 80 %\n  mix 40 %\n  room { type plate }\n", "  size 80 %\n  mix 65 %\n  room { type plate  freeze 30 % }\n" },
        { "reverb", "  room { model freeverb }\n  freeverb { room-size 0.6  wet 0.3 }\n", "  room { model freeverb }\n  freeverb { room-size 0.95  wet 0.5  freeze 70 % }\n" },
        {
            "reverb", "  room { model freeverb }\n  freeverb { flavour stk  room-size 0.6  mix 0.3 }\n",
            "  room { model freeverb }\n  freeverb { flavour stk  room-size 0.95  mix 0.5  freeze 70 % }\n"
        },
        { "reverb", "  room { model kcybercity }\n  kcybercity { regen 0.3  dry-wet 0.4 }\n", "  room { model kcybercity }\n  kcybercity { regen 0.9  position 0.5  dry-wet 1 }\n" },
        {
            "reverb", "  room { model alien-spaceship }\n  alien-spaceship { regen 0.4  wet 0.3 }\n",
            "  room { model alien-spaceship }\n  alien-spaceship { regen 0.9  derez 0.7  position 0.8  wet 0.6 }\n"
        },
        { "chorus", "  depth 5 ms\n  mix 40 %\n  voices { count 2 }\n", "  depth 9 ms\n  period 700 ms\n  mix 70 %\n  voices { count 2 }\n" },
        { "chorus", "  voices { model stereo-ensemble }\n  stereo-ensemble { depth 50 % }\n", "  voices { model stereo-ensemble }\n  stereo-ensemble { depth 30 %  level 70 % }\n" },
        { "delay", "  time 40 ms\n  feedback 30 %\n  echo { mode pingpong }\n", "  time 40 ms\n  feedback 70 %\n  mix 60 %\n  echo { mode pingpong }\n" },
        { "width", "  image { width 150  mono-below 150 Hz }\n", "  image { width 60  mono-below 150 Hz }\n" },   // its low filter is what rings
    };

    // the twin's samples of the whole input in buffers of 333 frames, with a turn to after at frame cut (null: no turn)
    private static int[] Played(IStreamingEffect twin, StereoBuffer input, int cut, Func<IStreamingEffect>? turn, Func<IStreamingEffect, IStreamingEffect, bool>? apply = null)
    {
        int[] live = new int[Frames * 2];
        for (int i = 0; i < Frames; i++)
        {
            live[i * 2] = input.Left[i];
            live[(i * 2) + 1] = input.Right[i];
        }

        for (int at = 0; at < Frames;)
        {
            int n = Math.Min(333, (at < cut ? cut : Frames) - at);
            twin.Process(live.AsSpan(at * 2, n * 2), n, at);
            at += n;
            if (at == cut && turn is not null) Assert.True((apply ?? ((a, b) => ((IRetunableEffect)a).TryRetune(b)))(twin, turn()), "the twin refused new values of its lanes");
        }

        return live;
    }

    [Theory]
    [MemberData(nameof(Turns))]
    public void A_2_0_twin_turned_to_the_same_values_plays_the_same(string type, string before, string after)
    {
        _ = after;
        BlockNode block = Block(type, before);
        StereoBuffer input = Input();
        int cut = (Frames / 2) + 17;
        int[] plain = Played(Twin(block)!, input, cut, null);
        int[] turned = Played(Twin(block)!, input, cut, () => Twin(block)!);
        for (int i = 0; i < plain.Length; i++)
        {
            if (plain[i] != turned[i]) Assert.Fail($"sample {i}: {plain[i]} without a turn, {turned[i]} turned to the same values");
        }
    }

    [Theory]
    [MemberData(nameof(Turns))]
    public void A_2_0_twin_turned_to_new_values_keeps_what_rings_and_plays_the_new_values(string type, string before, string after)
    {
        StereoBuffer input = Input();
        int cut = Frames / 2;
        BlockNode was = Block(type, before), now = Block(type, after);
        int[] turned = Played(Twin(was)!, input, cut, () => Twin(now)!);
        int[] old = Played(Twin(was)!, input, cut, null);

        // a twin made again at the turn: the new values from an empty core
        IStreamingEffect remade = Twin(now)!;
        int[] fresh = new int[Frames * 2];
        for (int i = 0; i < Frames; i++)
        {
            fresh[i * 2] = input.Left[i];
            fresh[(i * 2) + 1] = input.Right[i];
        }

        for (int at = cut; at < Frames; at += 333) remade.Process(fresh.AsSpan(at * 2, Math.Min(333, Frames - at) * 2), Math.Min(333, Frames - at), at);

        int span = Rate / 20 * 2, from = cut * 2;
        Assert.True(Enumerable.Range(from, span).Any(i => turned[i] != old[i]), "the turn is not heard");
        Assert.True(Enumerable.Range(from, span).Any(i => turned[i] != fresh[i]), "the turned twin sounds like one made again: what rang was dropped");
    }

    [Theory]
    [InlineData("limiter", "  ceiling -3 dB\n  input { gain 6 dB }\n", "  ceiling -6 dB\n  input { gain 6 dB }\n")]
    [InlineData("compressor", "  threshold -24 dB\n", "  threshold -24 dB\n  curve { type vintage }\n")]
    [InlineData("delay", "  time 40 ms\n  feedback 30 %\n", "  time 55 ms\n  feedback 30 %\n")]
    [InlineData("reverb", "  size 80 %\n  room { type plate }\n", "  size 50 %\n  room { type plate }\n")]
    [InlineData("width", "  image { width 150 }\n", "  image { width 150  mid 80 % }\n")]
    public void A_2_0_twin_refuses_a_change_of_its_core_and_is_untouched(string type, string before, string after)
    {
        StereoBuffer input = Input();
        int cut = Frames / 2;
        BlockNode was = Block(type, before), now = Block(type, after);
        int[] plain = Played(Twin(was)!, input, cut, null);
        int[] refused = Played(Twin(was)!, input, cut, () => Twin(now)!, (a, b) => !((IRetunableEffect)a).TryRetune(b));
        Assert.Equal(plain, refused);
    }

    [Fact]
    public void Every_2_0_effect_has_a_twin()
    {
        foreach (string type in StreamingEffects.SectionEffects) Assert.Null(StreamingEffects.SectionReason(type));
    }
}
