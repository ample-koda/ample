using Ample.Audio.Streaming;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A jump to a place late in a long song, where the running counts of a block (a ring mod whose rate moves) are not worked out yet, for each
/// choice of the project (<see cref="LiveNotReady"/>): the chain waits and is the build at once, or it does not stop and the block is dry, or
/// inexact, until its counts are there; after that it is the build in every case.
/// </summary>
public sealed class LiveNotReadyAfterAJumpTests
{
    private const int Rate = 44100, Buffer = 480;
    private const long Far = 25L * 60 * Rate;   // past the ten minutes that are worked out without being asked
    private static readonly StreamTiming Timing = new(1, 2 * Rate, Rate, Rate, 4, 4, false, false);

    [Fact]
    public void A_project_that_waits_hears_the_build_at_once()
    {
        (FuseChainVoice voice, Flat input) = Chain(LiveNotReady.Wait);
        voice.SeekTo(Far);
        Assert.Equal(Exact(Far, LiveNotReady.Wait), Pull(voice, input));
    }

    [Fact]
    public void A_project_that_says_dry_hears_the_block_without_its_effect_until_its_counts_are_there_and_then_the_build()
    {
        (FuseChainVoice voice, Flat input) = Chain(LiveNotReady.Dry);
        voice.SeekTo(Far);
        int[] dry = [.. Enumerable.Repeat(Flat.Value, 2 * Buffer)];
        Assert.Equal(dry, Pull(voice, input));   // not walked on this thread: what went in comes out
        // every buffer is the dry sound or the build, but for the 10 ms in which the one goes over into the other
        int[] heard = dry;
        bool cameIn = SpinWait.SpinUntil(   // test-pattern-ok: a hang limit
            () =>
            {
                long at = input.Next;
                heard = Pull(voice, input);
                if (heard.AsSpan().SequenceEqual(dry)) return false;
                Assert.Equal(Exact(at, LiveNotReady.Dry)[(2 * Rate / 100)..], heard[(2 * Rate / 100)..]);
                return true;
            },
            TimeSpan.FromSeconds(120));
        Assert.True(cameIn, "the block stayed dry");
        for (int i = 0; i < 20; i++)
        {
            long at = input.Next;
            Assert.Equal(Exact(at, LiveNotReady.Dry), Pull(voice, input));
        }
    }

    [Fact]
    public void A_project_that_says_inexact_hears_the_block_at_once_and_the_build_when_its_counts_are_there()
    {
        (FuseChainVoice voice, Flat input) = Chain(LiveNotReady.Inexact);
        voice.SeekTo(Far);
        int[] dry = [.. Enumerable.Repeat(Flat.Value, 2 * Buffer)];
        int[] first = Pull(voice, input);
        Assert.NotEqual(dry, first);   // the effect is heard
        Assert.NotEqual(Exact(Far, LiveNotReady.Inexact), first);   // at a wrong place of its turn: not the build for this moment
        bool exact = SpinWait.SpinUntil(   // test-pattern-ok: a hang limit
            () =>
            {
                long at = input.Next;
                return Pull(voice, input).AsSpan().SequenceEqual(Exact(at, LiveNotReady.Inexact));
            },
            TimeSpan.FromSeconds(120));
        Assert.True(exact, "the block never became the build");
        for (int i = 0; i < 20; i++)
        {
            long at = input.Next;
            Assert.Equal(Exact(at, LiveNotReady.Inexact), Pull(voice, input));
        }
    }

    /// <summary>A chain that is moved while the playing thread pulls it (a branch at its place, a lap) takes no lock for its counts there: it wishes.</summary>
    [Fact]
    public void A_chain_that_is_moved_on_the_playing_thread_asks_nothing_there()
    {
        (FuseChainVoice under, _) = Chain(LiveNotReady.Dry, "auto(1:5.5, 304:12)");
        FuseChainVoice voice = new(new Flat { OnPull = () => under.SeekTo(Far) }, []);
        int before = PlacesAhead.AsksHere;
        voice.Pull(new int[2 * Buffer], Buffer);
        Assert.Equal(before, PlacesAhead.AsksHere);
        under.SeekTo(Far + Buffer);   // on any other thread it does ask
        Assert.True(PlacesAhead.AsksHere > before);
    }

    /// <summary>
    /// A block above a mixer sees no jump of a take of its own. When the frame goes to another place (a lap to a loop that starts late), its counts are
    /// looked at again all the same: dry until they are there, not wrong.
    /// </summary>
    [Fact]
    public void A_block_above_a_mixer_is_dry_again_after_a_lap_to_a_place_that_is_not_there()
    {
        (FuseChainVoice voice, Flat input) = Chain(LiveNotReady.Dry, "auto(1:6.5, 305:12)");
        Pull(voice, input);   // at the start its counts are there
        Assert.NotEqual(Enumerable.Repeat(Flat.Value, 2 * Buffer), Pull(voice, input));
        input.SeekTo(Far);
        Assert.Equal(Enumerable.Repeat(Flat.Value, 2 * Buffer), Pull(voice, input));
    }

    /// <summary>
    /// There is no click where a block becomes the build: the largest step between two samples there is that of the sound before and after it (283 of the
    /// tone), and not one of 1240 to 5259, as it was without the 10 ms in which it goes over.
    /// </summary>
    /// <param name="type">The block.</param>
    /// <param name="choice">The choice of the project.</param>
    [Theory]
    [InlineData("ringmod", LiveNotReady.Dry)]
    [InlineData("ringmod", LiveNotReady.Inexact)]
    [InlineData("tremolo", LiveNotReady.Dry)]
    [InlineData("tremolo", LiveNotReady.Inexact)]
    public void A_block_that_becomes_the_build_does_not_click(string type, string choice)
    {
        string rate = $"auto(1:{(choice == LiveNotReady.Dry ? 2 : 7)}, 303:11.3)";
        string Moving(string name) => type switch
        {
            "ringmod" => name == "wobble_rate" ? rate : name == "frequency" ? "97 Hz" : Values(name),
            _ => name switch { "rate" => rate, "depth" => "90", _ => string.Empty },
        };
        Flat input = new() { Tone = true };
        IStreamingEffect made = StreamingEffects.Create(type, LiveNotReady.With(Moving, () => choice), Rate, 2, timing: Timing)!;
        FuseChainVoice voice = new(input, [("block", made, new BlockMeter())]);
        IStreamingEffect Other(string how) => StreamingEffects.Create(type, LiveNotReady.With(Moving, () => how), Rate, 2, timing: Timing)!;
        IStreamingEffect build = Other(LiveNotReady.Wait), probe = Other(LiveNotReady.Inexact);
        voice.SeekTo(Far);
        List<int[]> heard = [];
        int there = 0;
        Assert.True(SpinWait.SpinUntil(   // test-pattern-ok: a hang limit
            () =>
            {
                long at = input.Next;
                heard.Add(Pull(voice, input));
                // another twin with the same counts says when they are there: the build itself would walk to them on this thread
                PlacesAhead.NotReadySeen = false;
                probe.Process(new int[2 * Buffer], Buffer, at);
                if (!PlacesAhead.NotReadySeen) there++;
                return there >= 40;
            },
            TimeSpan.FromSeconds(120)), "the counts never came");
        int good = 0;
        while (good < heard.Count && Same(heard.Count - 1 - good)) good++;
        Assert.True(good >= 30, $"it is not the build after its counts came: {good} buffers");

        bool Same(int buffer)
        {
            long at = Far + ((long)buffer * Buffer);
            int[] want = [.. Enumerable.Range(0, 2 * Buffer).Select(i => Flat.At(at + (i / 2)))];
            build.Process(want, Buffer, at);
            return heard[buffer].AsSpan().SequenceEqual(want);
        }

        int[] left = [.. heard.SelectMany(b => b.Where((_, i) => i % 2 == 0))];
        int first = heard.Count - good;   // the first buffer that is the build
        Assert.True(first > 3, "it was the build at once: nothing goes over");
        long[] steps = [.. Enumerable.Range(1, left.Length - 1).Select(i => Math.Abs((long)left[i] - left[i - 1]))];   // steps[i]: from sample i to i + 1
        int from = ((first - 1) * Buffer) - 1, to = (first * Buffer) + 1;
        long over = steps[from..to].Max(), before = steps[..(from - 1)].Max(), after = steps[to..].Max();
        // what the way over adds itself: at most the whole height of the tone, spread over 10 ms
        long way = 2 * Flat.Value / (Rate / 100);
        Assert.True(over <= Math.Max(before, after) + way, $"{type} {choice}: a step of {over} where it goes over, {before} before, {after} after");
    }

    /// <summary>
    /// A count that is behind where the chain did not expect it is heard inexact: what went in was not kept. So the way over to the build goes from what was
    /// heard, not from the dry sound of an earlier buffer.
    /// </summary>
    [Fact]
    public void A_block_whose_counts_are_behind_without_a_jump_goes_over_from_what_was_heard()
    {
        Behind effect = new();
        Flat input = new();
        FuseChainVoice voice = new(input, [("block", effect, new BlockMeter())]);
        voice.SeekTo(Far);
        for (int i = 0; i < 8; i++) Pull(voice, input);
        effect.IsBehind = true;
        int heard = Pull(voice, input)[^1];
        Assert.Equal(Flat.Value / 4, heard);
        effect.IsBehind = false;
        int[] over = Pull(voice, input);
        Assert.True(Math.Abs(over[0] - heard) < 100, $"a step from {heard} to {over[0]}");
        Assert.Equal(Flat.Value / 2, Pull(voice, input)[^1]);
    }

    /// <summary>
    /// A source that plays its input in another order (a reverse, a chop) keeps the pages of the chain under it for every round. A page that was made
    /// while the counts were not there is made again as soon as they are.
    /// </summary>
    /// <param name="choice">The choice of the project.</param>
    [Theory]
    [InlineData(LiveNotReady.Dry)]
    [InlineData(LiveNotReady.Inexact)]
    public void A_page_that_was_kept_while_the_counts_were_not_there_is_the_build_once_they_are(string choice)
    {
        string rate = $"auto(1:{(choice == LiveNotReady.Dry ? 3 : 8)}, 302:12)";   // its own counts: another test has not worked them out
        const long page = Far / PagedChain.PageFrames, from = page * PagedChain.PageFrames;
        (FuseChainVoice voice, _) = Chain(choice, rate);
        PagedChain pages = new(voice, Far + (60L * Rate), 0, floats: false);
        Make();
        int[] first = Read();
        int[] want = [.. Enumerable.Repeat(Flat.Value, 2 * PagedChain.PageFrames)];
        StreamingEffects.Create("ringmod", LiveNotReady.With(Moving, () => LiveNotReady.Wait), Rate, 2, timing: Timing)!
            .Process(want, PagedChain.PageFrames, from);
        Assert.NotEqual(want, first);
        bool exact = SpinWait.SpinUntil(   // test-pattern-ok: a hang limit
            () =>
            {
                pages.Look();
                Make();
                return Read().AsSpan().SequenceEqual(want);
            },
            TimeSpan.FromSeconds(120));
        Assert.True(exact, $"the page of the first round is heard in every round (the counts reached it: {CountsThere()})");

        void Make()
        {
            for (int i = 0; i < 100 && !pages.Fresh(page); i++) pages.Work(page, PagedChain.PageFrames);
        }

        string Moving(string name) => name == "wobble_rate" ? rate : Values(name);

        // another block with the same counts says whether they are there
        bool CountsThere()
        {
            PlacesAhead.NotReadySeen = false;
            StreamingEffects.Create("ringmod", LiveNotReady.With(Moving, () => LiveNotReady.Inexact), Rate, 2, timing: Timing)!
                .Process(new int[2 * Buffer], Buffer, from);
            return !PlacesAhead.NotReadySeen;
        }

        int[] Read() => [.. Enumerable.Range(0, 2 * PagedChain.PageFrames).Select(i => (int)pages.At(i % 2, from + (i / 2)))];
    }

    // the chain of one ring mod whose rate moves, made as a project with that choice makes it
    private static (FuseChainVoice Voice, Flat Input) Chain(string choice, string? rate = null)
    {
        Flat input = new();
        // as FuseChainHost.MakeEffect does: the choice of the project goes in with the values of the block
        Func<string, string> values = rate is null ? ValuesFor(choice) : n => n == "wobble_rate" ? rate : Values(n);
        IStreamingEffect ring = StreamingEffects.Create("ringmod", LiveNotReady.With(values, () => choice), Rate, 2, timing: Timing)!;
        return (new FuseChainVoice(input, [("ring", ring, new BlockMeter())]), input);
    }

    private static int[] Pull(FuseChainVoice voice, Flat input)
    {
        int[] sound = new int[2 * Buffer];
        long before = input.Next;
        Assert.Equal(Buffer, voice.Pull(sound, Buffer));
        Assert.Equal(before + Buffer, input.Next);
        return sound;
    }

    // what the build gives there: a twin that waits walks to the place itself
    private static int[] Exact(long at, string choice)
    {
        IStreamingEffect reference = StreamingEffects.Create("ringmod", LiveNotReady.With(ValuesFor(choice), () => LiveNotReady.Wait), Rate, 2, timing: Timing)!;
        int[] sound = [.. Enumerable.Repeat(Flat.Value, 2 * Buffer)];
        reference.Process(sound, Buffer, at);
        return sound;
    }

    private static string Values(string name) => name switch
    {
        "wobble_depth" => "40",
        _ => string.Empty,
    };

    // each choice has a rate of its own, that no other test uses (TurnWithRunningCountsTests ends at bar 200): blocks with the same values share
    // their counts in the whole process, and a first buffer would be the build where the test asks for the dry one
    private static Func<string, string> ValuesFor(string choice) => name => name != "wobble_rate" ? Values(name) : choice switch
    {
        LiveNotReady.Dry => "auto(1:5, 301:12)",
        LiveNotReady.Inexact => "auto(1:4, 301:12)",
        _ => "auto(1:6, 301:12)",
    };

    // half the sound, and a quarter while its counts are behind
    private sealed class Behind : IStreamingEffect
    {
        public bool IsBehind { get; set; }

        public string BlockType => "behind";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames) => Process(interleaved, frames, 0);

        public void Process(Span<int> interleaved, int frames, long songFrame)
        {
            if (IsBehind) (PlacesAhead.NotReadySeen, PlacesAhead.NotReadyDry) = (true, true);
            for (int i = 0; i < interleaved.Length; i++) interleaved[i] /= IsBehind ? 4 : 2;
        }

        public void Reset()
        {
        }
    }

    // a steady level at every frame, moved by a seek
    private sealed class Flat : IFuseInput
    {
        public const int Value = 9000;

        public long Next { get; private set; }

        public Action? OnPull { get; init; }

        /// <summary>Gets or sets a value indicating whether it is a tone of 220 Hz, not a level.</summary>
        public bool Tone { get; set; }

        public static int At(long frame) => (int)Math.Round(Value * Math.Sin(2 * Math.PI * 220 * (frame % Rate) / Rate));

        public int Channels => 2;

        public TakeStream? FirstTake => null;

        public int SampleRate => Rate;

        public int Contiguous() => Buffer;

        public long NextFrame() => Next;

        public bool GiveFloat() => false;

        public int Pull(Span<int> into, int frames)
        {
            OnPull?.Invoke();
            for (int i = 0; i < frames; i++) into.Slice(2 * i, 2).Fill(Tone ? At(Next + i) : Value);
            Next += frames;
            return frames;
        }

        public void ReadyNow()
        {
        }

        public void RetireAll()
        {
        }

        public void SeekTo(long frame) => Next = frame;
    }
}
