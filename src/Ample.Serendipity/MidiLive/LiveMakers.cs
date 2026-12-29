using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using Ample.Audio.Engine;
using Ample.Audio.Live;
using Ample.Audio.Streaming;
using Ample.Core.Abstractions;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.MidiLive;

/// <summary>What a live sound is made from: a block of a song, its values at one place.</summary>
/// <param name="Doc">The song as it plays, or a song with only the block.</param>
/// <param name="Spec">The templates.</param>
/// <param name="ProjectRoot">The project, or an empty text.</param>
/// <param name="Rate">The rate it is made for.</param>
/// <param name="Frame">The frame of the song its values over time are read at.</param>
/// <param name="Channel">The chosen channel of a sequencer, or null for its first one.</param>
public sealed record LiveSource(AmpleDocument Doc, SpecData Spec, string ProjectRoot, int Rate, long Frame = 0, string? Channel = null);

/// <summary>Makes the live sound of an instrument block, each type as itself (plan M25, round 2). Off the window's thread: it reads samples.</summary>
public static class LiveMakers
{
    private const long TwinFrames = 1L << 27;   // the empty take a twin runs in: 46 minutes at 48 kHz, then a fresh one takes over
    private const double HeldSeconds = 30;   // how long the take of one note is held when nobody lets go
    private const double TailSeconds = 10;
    private const double ModalShare = 0.5;   // the part of a core a modal block may take live

    private static readonly byte[] NoNotes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { notes = Array.Empty<object>() });

    // the pitches of a sung line that are made before a key asks for them: from middle C outward, two octaves
    private static readonly int[] SungFirst = [.. Enumerable.Range(0, 25).Select(i => 60 + (i % 2 == 0 ? i / 2 : -(i + 1) / 2))];

    /// <summary>Makes the live sound of a block.</summary>
    /// <param name="block">The block.</param>
    /// <param name="from">The song it is in.</param>
    /// <returns>The sound, or null when the block cannot sound (a file is missing, a value does not read).</returns>
    public static LiveEngine? Of(BlockNode block, LiveSource from)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(from);
        BlockNode still = LiveSong.Still(block, from.Spec, from.Doc, from.Frame, FusePlan.TimingOf(from.Doc, from.Rate).SongRate);
        return still.Type switch
        {
            "drums" or "drum-voice" => KitOf(still, from),
            "delay-llama" => LlamaOf(still, from),
            "speech" => SpeechOf(still, from),
            "sequencer" => ChannelOf(still, from),
            "modal" => ModalOf(still, from),
            "plugin-instrument" => PluginOf(still, from),
            "tracker" => TrackerKeys.Of(still, from.ProjectRoot, from.Rate) is { } make ? new LiveTwin(make, from.Rate) : null,
            _ => TwinOf(still, from) ?? (LiveEngine?)TakesOf(still, from),
        };
    }

    /// <summary>The notes of one key as the blocks read them: held over the bar lines it crosses.</summary>
    /// <param name="pitch">The pitch.</param>
    /// <param name="velocity">The velocity.</param>
    /// <param name="frames">How long it is held.</param>
    /// <param name="samplesPerBar">The samples of a bar.</param>
    /// <param name="beatsPerBar">The quarter notes of a bar.</param>
    /// <returns>The notes input.</returns>
    public static byte[] OneNote(int pitch, int velocity, long frames, int samplesPerBar, double beatsPerBar)
    {
        List<object> pieces = [];
        long left = Math.Max(1, frames);
        for (int bar = 1; left > 0; bar++)
        {
            long part = Math.Min(left, samplesPerBar);
            pieces.Add(new { bar, beat = 0, beats = Math.Round((decimal)part * (decimal)beatsPerBar / samplesPerBar, 6), pitch, velocity, tie = bar > 1 });
            left -= part;
        }

        return System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { notes = pieces });
    }

    private static StreamTiming TimingOf(LiveSource from) =>
        // the float twins play the notes of their take only. A key has no place in the song, so a later tempo or meter says nothing about it: bars of one length
        FusePlan.TimingOf(from.Doc, from.Rate) with { FloatTakes = false, FloatAll = false, Song = null };

    private static LiveKit? KitOf(BlockNode block, LiveSource from) => from.Spec.Templates.TryGetValue(block.Type, out TemplateSpec? template)
        ? LiveKitMaker.Of(block, template, TimingOf(from), BuildEngine.RenderSeed(from.Doc, block), from.ProjectRoot, DrumKitSources.VoiceBlocks(from.Doc.Blocks))
        : null;

    private static IStreamingInstrument? Twin(BlockNode block, LiveSource from, byte[] notes, long frames, BlockNode? seeded = null)
    {
        if (!from.Spec.Templates.TryGetValue(block.Type, out TemplateSpec? template)) return null;
        StreamTiming timing = TimingOf(from);
        int bar = Math.Max(1, (int)((long)timing.SamplesPerBar * timing.DeviceRate / Math.Max(1, timing.SongRate)));
        int bars = (int)Math.Max(1, (frames + bar - 1) / bar);
        return StreamingInstruments.Create(block, template, notes, timing, bars, BuildEngine.RenderSeed(from.Doc, seeded ?? block), from.ProjectRoot);
    }

    private static LiveTwin? TwinOf(BlockNode block, LiveSource from)
    {
        IStreamingInstrument? Make() => Twin(block, from, NoNotes, TwinFrames) is { } twin ? StreamingInstruments.ByHand(twin) : null;
        // a twin that takes no live notes says so at the first one: asked of a twin that is thrown away
        if (Make() is not { } probe) return null;
        bool plays = new[] { 60, 48, 72, 36, 84 }.Any(p => probe.NoteOn(p, 100));
        (probe as IDisposable)?.Dispose();
        return plays ? new LiveTwin(Make, from.Rate) : null;
    }

    /// <summary>The text of a plugin block changed: the copy the keys play takes what it follows (<see cref="Ample.Plugins.Standard.PluginFollow"/>).</summary>
    /// <param name="block">The block now.</param>
    /// <param name="from">The song.</param>
    public static void Follow(BlockNode block, LiveSource from)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(from);
        BlockNode still = LiveSong.Still(block, from.Spec, from.Doc, from.Frame, FusePlan.TimingOf(from.Doc, from.Rate).SongRate);
        Ample.Plugins.Standard.PluginFollow.Written(from.ProjectRoot, still, AmpleVersions.Of(from.Doc));
        Ample.Plugins.Standard.PluginSharedKeys.Written(from.ProjectRoot, still, AmpleVersions.Of(from.Doc));
    }

    // the one plugin of the song and the keys, or a copy: the choice of the project
    private static LiveEngine? PluginOf(BlockNode block, LiveSource from)
    {
        if (PluginKeysChoice.Of(from.ProjectRoot) == Ample.Storage.Projects.ProjectPluginKeys.Own) return CopyOf(block, from);
        StreamTiming timing = TimingOf(from);
        double tempo = 60.0 * timing.SongRate * timing.BeatsPerBar / Math.Max(1, timing.SamplesPerBar);
        return Ample.Plugins.Standard.PluginSharedKeys.Create(
            block, from.ProjectRoot, from.Rate, tempo, BuildEngine.RenderSeed(from.Doc, block), AmpleVersions.Of(from.Doc)) is { } keys
            ? new LiveShared(keys, from.Rate)
            : null;
    }

    // the keys run their own copy of the plugin (PluginLiveInstrument.OwnCopy): the one of the song goes on. It always takes live notes, so it is not asked with a twin
    // that is thrown away: that would start its program twice
    private static LiveTwin? CopyOf(BlockNode block, LiveSource from)
    {
        IStreamingInstrument? Make()
        {
            BlockNode own = block.CopyHeader();
            own.Name = Ample.Plugins.Standard.PluginLiveInstrument.OwnNameOf(block.Name);
            own.Parameters.AddRange(block.Parameters);
            return Twin(own, from, NoNotes, TwinFrames, seeded: block);
        }

        // another copy of this block may still run, made from the text of before: what they follow begins at the text of now, or an undo is no change to it
        Follow(block, from);
        if (Make() is not { } made) return null;
        IStreamingInstrument? first = made;
        return new LiveTwin(() => Interlocked.Exchange(ref first, null) ?? Make(), from.Rate);
    }

    // a block without live notes of its own (a sampler with sections): the take of each key's own note
    private static LiveTakes? TakesOf(BlockNode block, LiveSource from)
    {
        StreamTiming timing = TimingOf(from);
        int bar = Math.Max(1, (int)((long)timing.SamplesPerBar * timing.DeviceRate / Math.Max(1, timing.SongRate)));
        IStreamingInstrument? Make(int pitch, int velocity, long held)
        {
            long frames = held >= 0 ? Math.Max(1, held) : (long)(HeldSeconds * from.Rate);
            return Twin(block, from, OneNote(pitch, velocity, frames, bar, timing.BeatsPerBar), frames + (long)(TailSeconds * from.Rate));
        }

        return Make(60, 100, -1) is { } first ? new LiveTakes(Make, from.Rate, first.Channels == 1) : null;
    }

    // the resonator of 64 modes costs about half a core per voice: as many voices as this machine plays in half of the time, and at least one
    private static LiveTwin? ModalOf(BlockNode block, LiveSource from)
    {
        BlockNode With(int voices)
        {
            BlockNode copy = block.CopyHeader();
            copy.Parameters.AddRange(block.Parameters.Where(p => p.Name != "voices"));
            copy.Parameters.Add(new Parameter("voices", voices.ToString(CultureInfo.InvariantCulture), 0));
            return copy;
        }

        if (StreamingInstruments.LiveLoadReason(block) is null) return TwinOf(block, from);
        string written = block.Parameters.LastOrDefault(p => p.Name == "voices")?.Value.Trim().Trim('"') ?? string.Empty;
        int most = int.TryParse(written, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? Math.Clamp(n, 1, 16) : 1;
        for (int voices = most; voices > 1; voices--)
        {
            if (Twin(With(voices), from, NoNotes, from.Rate) is { } trial && ShareOf(trial, voices, from.Rate) <= ModalShare) return TwinOf(With(voices), from);
        }

        return TwinOf(With(1), from);
    }

    // the part of real time a twin takes with all its voices struck
    private static double ShareOf(IStreamingInstrument twin, int voices, int rate)
    {
        for (int v = 0; v < voices; v++) twin.NoteOn(48 + (v * 5), 110);
        int[] buffer = new int[512 * twin.Channels];
        for (int warm = 0; warm < rate / 10; warm += 512) twin.Render(buffer, 512, twin.Channels);
        Stopwatch clock = Stopwatch.StartNew();
        int measured = 0;
        for (; measured < rate / 5; measured += 512) twin.Render(buffer, 512, twin.Channels);
        return clock.Elapsed.TotalSeconds * rate / measured;
    }

    private static LiveLlama LlamaOf(BlockNode block, LiveSource from)
    {
        string? Value(string name) => block.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"');
        return new LiveLlama(LlamaSettings.From(Value, AmpleVersions.OfBlock(block, AmpleVersions.Of(from.Doc.Project))), from.Rate);
    }

    // a key sings the text of the block at its pitch: made whole for each pitch, kept, the first two octaves ahead of time
    private static LiveTakes? SpeechOf(BlockNode block, LiveSource from)
    {
        Dictionary<int, short[]?> sung = [];
        IStreamingInstrument? Make(int pitch, int velocity, long held)
        {
            short[]? line;
            lock (sung)
            {
                if (!sung.TryGetValue(pitch, out line)) sung[pitch] = line = Sing(block, from, pitch);
            }

            return line is null ? null : StreamingInstruments.FromTake("speech", [line]);
        }

        return Make(60, 100, -1) is null ? null : new LiveTakes(Make, from.Rate, mono: true, releases: false, followsVelocity: false, ahead: SungFirst);
    }

    private static short[]? Sing(BlockNode block, LiveSource from, int pitch)
    {
        if (!from.Spec.Templates.TryGetValue("speech", out TemplateSpec? template)) return null;
        string text = block.Parameters.LastOrDefault(p => p.Name == "text")?.Value ?? template.Parameters.GetValueOrDefault("text") ?? string.Empty;
        bool phonemes = block.Parameters.Any(p => p.Name == "phonemes");
        int words = Math.Max(1, text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length);
        // words mode gives every word its own note; a voice that does not sing speaks around the pitch of the key
        return (phonemes ? null : Render(block, from, template, pitch, words, asWords: true)) ?? Render(block, from, template, pitch, words, asWords: false);
    }

    private static short[]? Render(BlockNode block, LiveSource from, TemplateSpec template, int pitch, int words, bool asWords)
    {
        string[] textOnly = ["mode", "lead_trim", "pause_scale", "duration_policy"];
        BlockNode copy = block.CopyHeader();
        copy.Parameters.AddRange(block.Parameters.Where(p => !(asWords && textOnly.Contains(p.Name)) && !(!asWords && p.Name is "pitch_hz" or "mode" or "duration_policy")));
        copy.Parameters.Add(new Parameter("mode", asWords ? "words" : "text", 0));
        double hz = Math.Clamp(440 * Math.Pow(2, (pitch - 69) / 12.0), 50, 480);
        if (!asWords) copy.Parameters.Add(new Parameter("pitch_hz", hz.ToString("0.##", CultureInfo.InvariantCulture), 0));
        // one word in a bar of half a second
        int bar = from.Rate / 2, bars = words + 6;
        Dictionary<string, byte[]> inputs = [];
        if (asWords)
        {
            var notes = Enumerable.Range(1, words).Select(b => new { bar = b, beat = 0, beats = 4, pitch, velocity = 100 }).ToArray();
            inputs["notes"] = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { notes });
        }

        RenderRequest request = new(
            copy, template, from.Rate, bar, 1, bars, new HashSet<int>(Enumerable.Range(1, bars)), inputs, BuildEngine.RenderSeed(from.Doc, block), from.ProjectRoot)
        {
            AmpleVersion = AmpleVersions.Of(from.Doc.Project),
        };
        try
        {
            IBlockRenderer speech = BuiltInRenderers.All.Single(r => r.BlockType == "speech");
            IReadOnlyList<RenderOutput> made = speech.RenderAsync(request, CancellationToken.None).AsTask().GetAwaiter().GetResult();
            return made.FirstOrDefault(o => o.Role is "audio" or "out") is { } sound ? SamplesOf(sound.Data) : null;
        }
        catch (AmpleException)
        {
            return null;   // this voice or this text does not go in this mode
        }
    }

    // the first channel of a 16-bit WAV, without the silence after it
    private static short[]? SamplesOf(byte[] wav)
    {
        int at = 12, channels = 1;
        while (at + 8 <= wav.Length)
        {
            int size = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(at + 4));
            if (size < 0 || at + 8 + (long)size > wav.Length) size = wav.Length - at - 8;
            ReadOnlySpan<byte> id = wav.AsSpan(at, 4);
            if (id.SequenceEqual("fmt "u8))
            {
                channels = Math.Max(1, (int)BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(at + 10)));
                if (BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(at + 22)) != 16) return null;
            }
            else if (id.SequenceEqual("data"u8))
            {
                ReadOnlySpan<byte> data = wav.AsSpan(at + 8, size);
                short[] samples = new short[size / (2 * channels)];
                int last = 0;
                for (int i = 0; i < samples.Length; i++)
                {
                    samples[i] = BinaryPrimitives.ReadInt16LittleEndian(data[(i * 2 * channels)..]);
                    if (samples[i] != 0) last = i + 1;
                }

                return last == 0 ? null : samples[..last];
            }

            at += 8 + size + (size & 1);
        }

        return null;
    }

    // a sequencer: the key plays the instrument of the chosen channel, made as the block that has the same sound
    private static LiveEngine? ChannelOf(BlockNode block, LiveSource from)
    {
        // the sequence kept in the song goes before the file, as in a build
        string text = block.Parameters.FirstOrDefault(p => p.Name == "sequence")?.Value ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            string file = block.Parameters.LastOrDefault(p => p.Name == "file")?.Value.Trim().Trim('"') ?? string.Empty;
            if (file.Length == 0) return null;
            string path = EngineFiles.Resolve(from.ProjectRoot, file);
            if (!System.IO.File.Exists(path)) return null;
            text = System.IO.File.ReadAllText(path);
        }

        SequenceFile sequence = SequenceFile.Parse(text);
        SeqChannel? channel = sequence.Channels.FirstOrDefault(c => c.Name == from.Channel) ?? sequence.Channels.FirstOrDefault();
        return channel is null ? null : ChannelOf(channel, from, ToneLevel.StepOf(block));
    }

    /// <summary>The live sound of a channel of a sequencer.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="from">The song.</param>
    /// <param name="step">What one step of velocity adds to a built-in tone (<see cref="ToneLevel.StepOf"/>).</param>
    /// <returns>The sound, or null when its file is missing.</returns>
    public static LiveEngine? ChannelOf(SeqChannel channel, LiveSource from, long step)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(from);
        if (SequencerChannels.VoiceOf(channel) is { } gm)
        {
            LiveSoundFontChoice font = new(gm.File, gm.Bank, gm.Program, gm.Drum, channel.Get("vol"));
            return from.Spec.Templates.TryGetValue("gm", out TemplateSpec? template) ? LiveSoundFont.Load(font, template, from.ProjectRoot, from.Rate) : null;
        }

        BlockNode Like(string type, params (string Name, string Value)[] values)
        {
            BlockNode b = new() { Type = type, Name = channel.Name, RawName = channel.Name };
            foreach ((string name, string value) in values.Where(v => v.Value.Length > 0)) b.Parameters.Add(new Parameter(name, value, 0));
            if (channel.Get("vol") is { Length: > 0 } level) b.Parameters.Add(new Parameter("gain", level, 0));
            return b;
        }

        string wave = channel.Get("wave", channel.Type == "bass" ? "saw" : channel.Type == "piano" ? "triangle" : "square");
        string set = channel.Get("set");
        int shift = int.TryParse(channel.Get("shift", channel.Type == "bass" ? "-12" : "0"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int s) ? s : 0;
        return channel.Type switch
        {
            "drum" => TwinOf(Like("sampler", ("file", channel.Get("sample"))), from),
            "loop" => TwinOf(Like("sampler", ("file", channel.Get("file"))), from),
            "llama" => LlamaOf(Like("delay-llama", [.. channel.Settings.Select(k => (k.Key, k.Value))]), from),
            "guitar" => TwinOf(Like("guitar", ("set", set), ("tuning", channel.Get("tuning"))), from),
            _ when set.Contains('/', StringComparison.Ordinal) => TwinOf(Like("piano", ("set", set), ("tuning", channel.Get("tuning"))), from),
            _ => new LiveTwin(() => StreamingInstruments.ChannelTone(wave, shift, TwinFrames, from.Rate, step), from.Rate),
        };
    }
}
