namespace Ample.Tracker.Formats;

/// <summary>Makes a sample into one that a format holds, so that it sounds the same where that can be: loops are written out, moved by a
/// frame or repeated before anything is left out.</summary>
internal sealed class SampleFit
{
    private readonly FlavourRules rules;
    private readonly string name;
    private readonly LossList losses;
    private readonly bool oneShots;
    private readonly bool own;
    private readonly CodePage page;
    private TrackerPlace place = TrackerPlace.None;

    internal SampleFit(FlavourRules rules, TrackerProfile profile, bool own, LossList losses)
    {
        this.rules = rules;
        this.own = own;
        this.losses = losses;
        page = FitText.PageOf(rules, profile);
        name = FormatRules.Of(rules.Format).Name;
        oneShots = profile.Quirks.Has(Quirk.ModOneShotLoops);
    }

    /// <summary>Whether the file gets four channels: then a MOD has no loop of 8 frames or less at the start of a longer sample.</summary>
    internal bool Four { get; init; }

    private bool IsTiny(TrackerSample s) => rules.Format == TrackerFormat.Mod && Four && s.Loop is not null && s.Loop.Value.Start == 0
        && s.Loop.Value.End <= 8 && s.Frames > s.Loop.Value.End;

    private void Lose(string what, bool sound) => losses.Add(what, place, sound);

    /// <summary>The sample as it will be read back.</summary>
    internal TrackerSample Fit(TrackerSample s, int number)
    {
        place = new TrackerPlace(Field: $"sample {number}");
        TrackerSample made = s with { Name = FitText.Field(s.Name, NameLength, page, losses, place), FileName = File(s.FileName) };
        made = Settings(made);
        if (s.Opl is not null) return Fm(made);
        if (s.ExternalPath is not null) return Away(made);
        made = made with { Opl = null };
        if (s.Frames == 0) return Silent(made);
        made = Narrow(Mono(made));
        made = Loops(made);
        if (made.Frames > rules.Frames) losses.Refuse($"Sample {number} is {made.Frames} frames long; {name} ({rules.Flavour}) holds at most {rules.Frames}.", place);
        return made with { Source = Stored(made), Missing = false };
    }

    private int NameLength => rules.Format switch
    {
        TrackerFormat.S3m => 28,
        TrackerFormat.It or TrackerFormat.Mptm => 26,
        _ => 22,
    };

    private string File(string file)
    {
        if (rules.Format is TrackerFormat.Mod or TrackerFormat.Xm)
        {
            if (file.Length > 0) Lose($"The file names of samples and instruments: {name} does not have them.", false);
            return "";
        }

        return FitText.Field(file, 12, page, losses, place);
    }

    private TrackerSample Silent(TrackerSample s)
    {
        bool keeps = rules.Format == TrackerFormat.Xm;
        bool wide = s.Encoding == SampleEncoding.Pcm16 && rules.Format is not TrackerFormat.Mod and not TrackerFormat.S3m;
        return s with
        {
            Encoding = wide ? SampleEncoding.Pcm16 : SampleEncoding.Pcm8,
            Channels = keeps && rules.Stereo ? s.Channels : 1,
            Loop = null,
            Sustain = null,
            Data = TrackerSample.Empty.Data,
            Source = new SampleSource(keeps ? SampleStorage.Delta : SampleStorage.Raw),
        };
    }

    private TrackerSample Fm(TrackerSample s)
    {
        if (rules.Format == TrackerFormat.S3m || (rules.Extended && rules.Format != TrackerFormat.Xm))
            return s with { Encoding = SampleEncoding.Opl, Frames = 0, Channels = 1, Data = TrackerSample.Empty.Data, Loop = null, Sustain = null, Source = new SampleSource(SampleStorage.Raw) };
        Lose($"FM instruments (OPL): {name} does not have them, so they are silent.", true);
        return Silent(s with { Opl = null, Frames = 0, Encoding = SampleEncoding.Pcm8 });
    }

    private TrackerSample Away(TrackerSample s)
    {
        if (rules.Extended && rules.Format != TrackerFormat.Xm)
            return Silent(s with { Frames = 0 }) with { ExternalPath = s.ExternalPath, Missing = true };
        Lose($"Samples that are another file on the disk: {name} does not have them, so they are silent.", true);
        return Silent(s with { ExternalPath = null, Frames = 0 });
    }

    // Everything but the sound and its loops.
    private TrackerSample Settings(TrackerSample s)
    {
        TrackerSample made = s with { Volume = Math.Clamp(s.Volume, 0, 64) };
        bool it = rules.Format is TrackerFormat.It or TrackerFormat.Mptm;
        if (!it && s.GlobalVolume != 64)
        {
            Lose($"The global volume of samples: {name} does not have it, so it goes into their volume.", true);
            made = made with { GlobalVolume = 64, Volume = (made.Volume * s.GlobalVolume + 32) / 64 };
        }

        made = made with { Pan = Pan(s.Pan) };
        if (rules.Format is TrackerFormat.Mod or TrackerFormat.S3m && s.Vibrato.Depth != 0) Lose($"The vibrato of samples: {name} does not have it.", true);
        if (rules.Format is TrackerFormat.Mod or TrackerFormat.S3m) made = made with { Vibrato = new AutoVibrato() };
        if (it) made = made with { Vibrato = Wave(s.Vibrato) };
        if (s.Cues.Length > 0 && !rules.Extended)
        {
            Lose($"The cue points of samples: {name} does not have them.", true);
            made = made with { Cues = [] };
        }

        if (s.Cues.Length > 9)
        {
            Lose("Cue points after the ninth.", true);
            made = made with { Cues = [.. FirstCues(s)] };
        }

        return Pitch(made);
    }

    private static int[] FirstCues(TrackerSample s)
    {
        int[] first = new int[9];
        for (int i = 0; i < first.Length; i++) first[i] = s.Cues[i];
        return first;
    }

    private AutoVibrato Wave(AutoVibrato v)
    {
        VibratoWave wave = v.Wave == VibratoWave.RampUp ? VibratoWave.RampDown : v.Wave;
        if (wave != v.Wave && v.Depth != 0) Lose($"The rising saw of a sample's vibrato is written as a falling one: {name} has no other.", true);
        int depth = Math.Min((int)v.Depth, 127);
        if (depth != v.Depth) Lose($"A vibrato of a sample is deeper than {name} can say.", true);
        return new AutoVibrato(v.Speed, (byte)depth, v.Sweep, wave);
    }

    private int? Pan(int? pan)
    {
        if (rules.Format == TrackerFormat.Xm)
        {
            if (pan is null) return 128;
            if (pan.Value > 255) Lose("The pan of samples: XM has no place for the last step to the right.", true);
            return Math.Min(pan.Value, 255);
        }

        if (pan is null) return null;
        if (rules.Format is TrackerFormat.Mod or TrackerFormat.S3m)
        {
            if (own) Lose($"The pan of samples: {name} does not have it.", true);
            return null;
        }

        int step = (pan.Value + 2) / 4 * 4;
        if (step != pan.Value) Lose($"The pan of samples is rounded to the 65 places of {name}.", true);
        return step;
    }

    private TrackerSample Pitch(TrackerSample s)
    {
        switch (rules.Format)
        {
            case TrackerFormat.Mod:
                if (s.RelativeNote != 0 || s.Finetune is < -8 or > 7) Lose("The transpose of samples and a finetune outside -8 to 7: MOD does not have them.", true);
                return s with { RelativeNote = 0, Finetune = (sbyte)Math.Clamp((int)s.Finetune, -8, 7) };
            case TrackerFormat.Xm:
                int rate = XmReader.RateOf(s.RelativeNote, s.Finetune);
                if (rate != s.C5Rate) Lose("The rate of a sample is written as the transpose and finetune that come nearest.", true);
                return s with { C5Rate = rate };
            default:
                return s with { RelativeNote = 0, Finetune = 0, C5Rate = Rate(s) };
        }
    }

    /// <summary>The lowest rate that programs read from a file of a format: they take a lower one for this.</summary>
    internal static int LowestRate(TrackerFormat format) => format == TrackerFormat.S3m ? 1024 : 256;

    private int Rate(TrackerSample s)
    {
        int rate = Math.Clamp(s.C5Rate, LowestRate(rules.Format), ModelLimits.Rate);
        if (rate != s.C5Rate && (s.Frames > 0 || s.Opl is not null)) Lose($"The rate of a sample is at least {rate} in this format.", true);
        return rate;
    }

    private TrackerSample Mono(TrackerSample s)
    {
        if (s.Channels == 1 || rules.Stereo) return s;
        Lose($"Stereo samples: {name} ({rules.Flavour}) has mono ones, so both sides are mixed.", true);
        ReadOnlySpan<short> old = s.Data.Span;
        short[] data = new short[s.Frames];
        for (int i = 0; i < data.Length; i++) data[i] = (short)((old[i * 2] + old[i * 2 + 1]) >> 1);
        return s with { Channels = 1, Data = data };
    }

    private TrackerSample Narrow(TrackerSample s)
    {
        if (s.Encoding != SampleEncoding.Pcm16 || rules.Wide) return s;
        Lose($"Samples of 16 bits: {name} ({rules.Flavour}) has 8 bits, so they get noisier.", true);
        ReadOnlySpan<short> old = s.Data.Span;
        short[] data = new short[old.Length];
        for (int i = 0; i < data.Length; i++) data[i] = (short)Math.Min((old[i] + 128) >> 8, 127);
        return s with { Encoding = SampleEncoding.Pcm8, Data = data };
    }

    private TrackerSample Loops(TrackerSample s)
    {
        TrackerSample made = s;
        bool it = rules.Format is TrackerFormat.It or TrackerFormat.Mptm;
        if (!it && made.Sustain is not null)
        {
            Lose($"Sustain loops: {name} does not have them; without another loop they become the loop.", true);
            made = made with { Loop = made.Loop ?? made.Sustain, Sustain = null };
        }

        if (made.Loop is null) return rules.Format == TrackerFormat.Mod ? Even(made) : made;
        if (made.Loop.Value.OneShotFirst && (rules.Format != TrackerFormat.Mod || !oneShots || IsTiny(made))) made = WholeFirst(made);
        if (made.Loop!.Value.Kind == LoopKind.PingPong && rules.Format is TrackerFormat.Mod or TrackerFormat.S3m) made = BackAndForth(made);
        return rules.Format == TrackerFormat.Mod ? Words(made) : made;
    }

    private static TrackerSample With(TrackerSample s, short[] data, int start, int end) =>
        s with { Data = data, Frames = data.Length / s.Channels, Loop = new TrackerLoop(start, end, s.Loop!.Value.Kind) };

    // The frames up to the end of the loop, and behind them the loop another number of times.
    private static short[] Longer(TrackerSample s, int start, int end, int kept, int more)
    {
        int channels = s.Channels;
        ReadOnlySpan<short> old = s.Data.Span;
        short[] data = new short[(kept + more) * channels];
        for (int i = 0; i < kept + more; i++)
        {
            int from = i < kept ? i : start + (i - kept) % (end - start);
            for (int c = 0; c < channels; c++) data[i * channels + c] = old[from * channels + c];
        }

        return data;
    }

    // ProTracker plays such a sample to its end and only then its loop: with the loop written behind the sound every program does.
    private TrackerSample WholeFirst(TrackerSample s)
    {
        TrackerLoop loop = s.Loop!.Value;
        if (loop.End >= s.Frames) return s with { Loop = loop with { OneShotFirst = false } };
        Lose("Samples that play whole before their loop, as ProTracker does: the loop is written once more behind the sound.", false);
        return With(s, Longer(s, loop.Start, loop.End, s.Frames, loop.End - loop.Start), s.Frames, s.Frames + loop.End - loop.Start);
    }

    private TrackerSample BackAndForth(TrackerSample s)
    {
        TrackerLoop loop = s.Loop!.Value;
        Lose($"Loops that go back and forth: {name} does not have them, so the way back is written out.", true);
        int size = loop.End - loop.Start, channels = s.Channels;
        short[] data = Longer(s, loop.Start, loop.End, loop.End, size);
        ReadOnlySpan<short> old = s.Data.Span;
        for (int i = 0; i < size; i++)
        {
            for (int c = 0; c < channels; c++) data[(loop.End + i) * channels + c] = old[(loop.End - 1 - i) * channels + c];
        }

        return s with { Data = data, Frames = loop.End + size, Loop = new TrackerLoop(loop.Start, loop.End + size) };
    }

    // A MOD counts in words: an odd sample gets a silent frame.
    private static TrackerSample Even(TrackerSample s)
    {
        int frames = Math.Max(4, s.Frames + s.Frames % 2);
        if (frames == s.Frames) return s;
        short[] data = new short[frames];
        s.Data.Span.CopyTo(data);
        return s with { Data = data, Frames = frames };
    }

    // A loop of whole words, of two at least, with nothing behind it that the first round would play.
    private TrackerSample Words(TrackerSample s)
    {
        TrackerLoop loop = s.Loop!.Value;
        int start = loop.Start, end = loop.End, size = end - start;
        bool fits = !IsTiny(s) && start % 2 == 0 && size % 2 == 0 && size >= 4 && s.Frames % 2 == 0;
        if (fits && (loop.OneShotFirst || start > 0 || end == s.Frames || !oneShots)) return loop.OneShotFirst && (start > 0 || end == s.Frames) ? s with { Loop = new TrackerLoop(start, end) } : s;
        if (loop.OneShotFirst)
        {
            Lose("A loop whose length is no whole number of words is moved to the nearest one.", true);
            int even = Math.Min(Math.Max(4, size + size % 2), s.Frames + s.Frames % 2);
            return Even(s) with { Loop = new TrackerLoop(0, even, LoopKind.Forward, even < s.Frames + s.Frames % 2) };
        }

        int first = start + start % 2, times = 1;
        while (size * times % 2 != 0 || size * times < 4) times++;
        int last = first + size * times;
        return With(s, Longer(s, start, end, end, last - end), first, last);
    }

    private SampleSource Stored(TrackerSample s)
    {
        SampleStorage storage = s.Source.Storage;
        switch (rules.Format)
        {
            case TrackerFormat.Mod:
                return new SampleSource(SampleStorage.Raw);
            case TrackerFormat.S3m:
                return new SampleSource(SampleStorage.Raw, true);
            case TrackerFormat.Xm:
                return new SampleSource(SampleStorage.Delta);
        }

        if (rules.Flavour == "it214") return new SampleSource(SampleStorage.It214);
        if (rules.Flavour == "it215") return new SampleSource(SampleStorage.It215);
        if (own && storage is SampleStorage.It214 or SampleStorage.It215) return new SampleSource(storage);
        return own && storage is SampleStorage.Raw or SampleStorage.Delta ? s.Source : new SampleSource(SampleStorage.Raw);
    }
}
