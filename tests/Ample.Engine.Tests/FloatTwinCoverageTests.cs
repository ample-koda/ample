using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// Every block type of an ample 3 song that keeps a float take and has a live twin in 16 bit has a float path in that twin (it reads and gives floats), in every
/// form the twin is made in (the plain one, the keyed one, the one that is off, the Pulse approximation). A type without a twin at all is listed, so a new type
/// is either float live or named here.
/// </summary>
public sealed class FloatTwinCoverageTests
{
    private const string Notes = "{\"notes\":[{\"bar\":1,\"beat\":0,\"beats\":1,\"pitch\":60,\"velocity\":100}]}";

    private static readonly string[] Carriers = ["volume", "mixer", "bus", "master"];

    /// <summary>The types that have no live twin, in 16 bit either: the live chain plays their take (reported, not covered here).</summary>
    private static readonly string[] NoTwin =
    [
        "chop", "join", "plugin-effect", "send",   // effects and mixes that need the whole take or a plugin host
        "guitar", "speech", "midi", "plugin-instrument",   // sources and instruments without a twin
        "import-audio", "import-amplet",   // played from their files, not from a twin
    ];

    /// <summary>
    /// The effects that read their whole input (A5): they play from their take, and have a twin only where Build gives the input back as it is (a block that is off,
    /// a rewind with no event); <see cref="InputAwareTwinTests"/> compares those with the build.
    /// </summary>
    private static readonly string[] HandOnOnly = ["reverse", "rewind", "trim"];

    /// <summary>
    /// The types whose twin the host makes from what it measured on a take (a gain, scales, an impulse response, a noise floor): <c>Create</c> does not make
    /// them, so their float path is compared with the build's float take in <see cref="FloatTwinGapTests"/>; normalize and denoise get their float flag from the same
    /// rule (<c>FloatsOf</c>) and are compared there too.
    /// </summary>
    private static readonly string[] Measured = ["convolution", "vocoder", "talkbox", "normalize", "denoise"];

    /// <summary>The instruments that need a source or sample set to make their twin (the empty probe block cannot): checked by the instrument twin tests.</summary>
    private static readonly string[] NeedsSource = ["sampler", "drum-voice", "ambience", "macro", "delay-llama", "sequencer", "tracker"];

    private static bool FloatPath(IStreamingEffect twin) =>
        twin is IFloatStreamingEffect { GivesFloat: true } f && f.TakesFloat(true) && (twin is not IKeyedStreamingEffect || twin is IFloatKeyedStreamingEffect);

    private static IEnumerable<(string Form, IStreamingEffect? Twin)> EffectForms(string type, TemplateSpec template, StreamTiming timing)
    {
        string Value(string n) => template.Parameters.GetValueOrDefault(n) ?? string.Empty;
        string Off(string n) => n == "enabled" ? "off" : Value(n);
        string Mono(string n) => n == "channels" ? "mono" : Value(n);
        foreach (bool keyed in new[] { false, true })
        {
            foreach (bool approximate in new[] { false, true })
            {
                string form = $"keyed={keyed} approximate={approximate}";
                yield return (form, Make(() => StreamingEffects.Create(type, Value, 44100, 2, false, timing, keyed, approximate)));
                yield return (form + " off", Make(() => StreamingEffects.Create(type, Off, 44100, 2, false, timing, keyed, approximate)));
                yield return (form + " mono input", Make(() => StreamingEffects.Create(type, Value, 44100, 2, true, timing, keyed, approximate)));
            }
        }

        foreach (string output in new[] { "left", "right" }) yield return ("output " + output, Make(() => StreamingEffects.Create(type, Value, 44100, 2, false, timing, false, false, output)));
        yield return ("channels mono", Make(() => StreamingEffects.Create(type, Mono, 44100, 2, false, timing)));
        yield return ("pulse approximation", Make(() => StreamingEffects.PulseApproximation(type, Value, 44100, 2, timing)));
        yield return ("pulse approximation off", Make(() => StreamingEffects.PulseApproximation(type, Off, 44100, 2, timing)));
    }

    private static IStreamingEffect? Make(Func<IStreamingEffect?> make)
    {
        try
        {
            return make();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return null;   // a form this block cannot take with its template values has no twin in that form
        }
    }

    private static IStreamingInstrument? InstrumentOf(string type, TemplateSpec template, StreamTiming timing, string root)
    {
        try
        {
            BlockNode node = EngineRig.Parse(P.Header() + $"{type} inst at 1 for 2 {{\n}}\n").Blocks.Single(b => b.Name == "inst");
            return StreamingInstruments.Create(node, template, System.Text.Encoding.UTF8.GetBytes(Notes), timing, 2, 1, root);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return null;
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Every_live_twin_of_a_float_block_has_a_float_path_and_every_other_type_is_named()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        rig.UseMiniGmPack();   // gm, midi and midi-render play the General MIDI pack by default
        StreamTiming timing = new(1, 88200, 44100, 44100, 4, AmpleVersions.Current, false, true);
        List<string> withoutFloat = [], withoutTwin = [], listedWithTwin = [];
        foreach (string type in TakePrecision.Types.Order(StringComparer.Ordinal))
        {
            if (!TakePrecision.Makes(type, false, FloatMode.All) || Carriers.Contains(type) || !EngineRig.Spec.Templates.TryGetValue(type, out TemplateSpec? template)) continue;
            bool any = false;
            foreach ((string form, IStreamingEffect? twin) in EffectForms(type, template, timing).Where(f => f.Twin is not null))
            {
                any = true;
                if (!FloatPath(twin!)) withoutFloat.Add($"{type} ({form}): {twin!.GetType().Name}");
            }

            IStreamingInstrument? instrument = InstrumentOf(type, template, timing, rig.ProjectRoot);
            if (instrument is not null)
            {
                any = true;
                if (instrument is not IFloatInstrument { GivesFloat: true }) withoutFloat.Add($"{type} (instrument): {instrument.GetType().Name}");
            }

            if (!any && !Measured.Contains(type) && !NeedsSource.Contains(type) && !NoTwin.Contains(type) && !HandOnOnly.Contains(type)) withoutTwin.Add(type);
            if (any && NoTwin.Contains(type)) listedWithTwin.Add(type);
        }

        Assert.True(withoutFloat.Count == 0, "twins without a float path: " + string.Join("; ", withoutFloat));
        Assert.True(withoutTwin.Count == 0, "types with no twin that are not named in this test: " + string.Join(", ", withoutTwin));
        Assert.True(listedWithTwin.Count == 0, "types named as without a twin that have one: " + string.Join(", ", listedWithTwin));
    }

    [Fact]
    public void The_lists_name_real_float_block_types()
    {
        foreach (string type in NoTwin.Concat(Measured).Concat(NeedsSource).Concat(HandOnOnly)) Assert.True(TakePrecision.Makes(type, false, FloatMode.All), type + " keeps no float take in ample 3");
    }
}
