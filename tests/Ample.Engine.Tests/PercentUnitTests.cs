using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The parameters that count in percent carry the unit % (owner, 2026-12-08): in an ample 2 song <c>mix 50 %</c> builds (no AMP2113) and plays the
/// same bytes as <c>mix 50</c>; another value plays other bytes, so the comparison can fail. Each build has its own takebank, so no take is reused.
/// </summary>
public sealed class PercentUnitTests
{
    private const string Head = "composition \"p\" { ample 2  tempo 120  master-seed 7 }\n";
    private const string Beat = "drums d at 1 for 2 {\n  pattern \"kick:x...x... hat:xxxxxxxxxxxxxxxx\"\n  kit 808\n}\n";
    private const string Clip = "midi-clip m at 1 for 2 {\n  notes \"1:0.1:1:60:96 1:1.3:2:64:90 2:0.2:3:67:80\"\n}\n";

    private static string Effect(string type, string line) =>
        Head + Beat + $"{type} e {{\n  from d.audio -> audio\n  {line}\n}}\nmaster master {{\n  from e.audio -> audio\n}}\n";

    private static string Drums(string type, string line) => type == "drums"
        ? Head + "drums d at 1 for 2 {\n  pattern \"kick:x...x... hat:xxxxxxxxxxxxxxxx\"\n  kit 808\n  " + line + "\n}\nmaster master {\n  from d.audio -> audio\n}\n"
        : Head + "drum-voice d at 1 for 2 {\n  pattern \"hat:xxxxxxxxxxxxxxxx\"\n  voice hat { preset 808-hat }\n  " + line + "\n}\n"
            + "master master {\n  from d.audio -> audio\n}\n";

    private static string Notes(string type, string line) => type switch
    {
        "synth" => Head + Clip + "synth s at 1 for 2 {\n  from m.notes -> notes\n  " + line + "\n}\nmaster master {\n  from s.audio -> audio\n}\n",
        _ => Head + Clip + $"{type} x {{\n  from m.notes -> notes\n  {line}\n}}\n"
            + "synth s at 1 for 2 {\n  from x.notes -> notes\n}\nmaster master {\n  from s.audio -> audio\n}\n",
    };

    public static TheoryData<string, string, string, string> Songs() => new()
    {
        { "chorus", "mix", "50", "0" },
        { "flanger", "mix", "50", "0" },
        { "flanger", "feedback", "70", "0" },
        { "phaser", "mix", "65", "0" },
        { "bitcrusher", "mix", "75", "0" },
        { "drums", "swing", "40", "0" },
        { "drums", "humanize", "60", "0" },
        { "drum-voice", "swing", "40", "0" },
        { "drum-voice", "humanize", "60", "0" },
        { "synth", "sustain", "40", "100" },
        { "arpeggiator", "gate", "30", "100" },
        { "quantize", "strength", "50", "100" },
        { "volume", "fader", "50", "100" },
    };

    private static string Song(string type, string line) => type switch
    {
        "drums" or "drum-voice" => Drums(type, line),
        "synth" or "arpeggiator" or "quantize" => Notes(type, line),
        _ => Effect(type, line),
    };

    private static async Task<string> MasterAsync(string text)
    {
        AmpleDocument doc;
        using (SyntaxGate.Use(SyntaxGate.Implemented)) doc = Parser.Parse(text, EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Assert.All(report.Blocks, b => Assert.True(b.Status is "rendered" or "cached", b.Block + ": " + b.Status + " " + b.Message));
        return rig.MasterSha(report);
    }

    [Theory]
    [MemberData(nameof(Songs))]
    [Trait("Speed", "Slow")]
    public async Task A_percent_with_and_without_its_unit_plays_the_same_bytes(string type, string name, string value, string other)
    {
        string bare = await MasterAsync(Song(type, $"{name} {value}"));
        Assert.Equal(bare, await MasterAsync(Song(type, $"{name} {value} %")));
        Assert.NotEqual(bare, await MasterAsync(Song(type, $"{name} {other}")));
    }
}
