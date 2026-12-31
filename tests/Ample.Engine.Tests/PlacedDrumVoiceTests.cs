using Ample.Audio.Engine;
using Ample.Audio.Live;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>A drum-voice block that starts later in the song, plays in several places and has no kit: it plays live, and the keys can play it.</summary>
public sealed class PlacedDrumVoiceTests
{
    public static TheoryData<string, string> Blocks => new()
    {
        { "at 1 for 6", "  voice rim { preset 808-rim }\n  pattern rim:x..x..x...x..x..\n" },
        { "at 3 for 4", "  voice rim { preset 808-rim }\n  pattern rim:x..x..x...x..x..\n" },
        { "at 3 for 2, 7 for 2", "  voice rim { preset 808-rim }\n  pattern rim:x..x..x...x..x..\n" },
        { "at 3 for 2, 7 for 2", "  voice rim { preset 808-rim }\n  pattern rim:x..x..x...x..x...x..x..x..x...x.\n" },
        { "at 1 for 6", "  voice zap { preset chip-snare  pitch 800Hz..500Hz  noise 20 %  decay 40ms }\n  pattern zap:..o...o.....o...\n" },
        { "at 1 for 6", "  voice low { preset 808-tom  pitch 400Hz..280Hz  decay 80ms }\n  voice dull { preset 909-snare  level -4 dB }\n  pattern low:x....... dull:....x...\n" },
        {
            "at 3 for 2, 7 for 2",
            "  voice rim { preset 808-rim }\n  voice zap { preset chip-snare  pitch 800Hz..500Hz  noise 20 %  decay 40ms }\n  voice low { preset 808-tom  pitch 400Hz..280Hz  decay 80ms }\n"
                + "  pattern rim:x..x..x...x..x...x..x..x..x...x. zap:......o.....o.........o....o..o. low:...........x...............x.x..\n"
        },
    };

    [Theory]
    [MemberData(nameof(Blocks))]
    public void It_plays_live_and_the_keys_can_play_it(string places, string body)
    {
        AmpleDocument doc = EngineRig.Parse(
            $"composition \"placed\" {{ ample 4  tempo 136  master-seed 7 }}\n"
            + $"drum-voice inst {places} {{\n{body}}}\nmaster master {{\n  from inst.audio -> audio\n}}\n");
        BlockNode block = doc.Blocks.Single(b => b.Name == "inst");
        TemplateSpec template = EngineRig.Spec.Templates["drum-voice"];
        IReadOnlyDictionary<string, BlockNode> voices = DrumKitSources.VoiceBlocks(doc.Blocks);
        (int rate, int perBar) = BuildEngine.Clock(doc);
        StreamTiming timing = new(1, perBar, rate, rate, 4, AmpleVersions.Of(doc.Project), doc.Project?.FloatTakes == true, doc.Project?.FloatAll == true);
        ulong seed = BuildEngine.RenderSeed(doc, block);
        // what makes the hits, called without the catch that turns a refusal into "no twin": the message says why
        RenderRequest request = StreamingInstruments.RequestOf(RenderClock.FromBarOne(block), template, null, timing, 6, seed, ".") with { Blocks = voices };
        Assert.NotEmpty(DrumVoiceRenderer.PatternHitsOf(request).Left);
        Assert.Null(StreamingInstruments.TakeReason(block, ".", voices, doc.Blocks));
        Assert.NotNull(StreamingInstruments.Create(block, template, null, timing, 6, seed, ".", voiceBlocks: voices));
        LiveKit? kit = LiveKitMaker.Of(block, template, timing with { FloatTakes = false, FloatAll = false }, seed, ".", voices);
        Assert.NotNull(kit);
        kit.Dispose();
    }
}
