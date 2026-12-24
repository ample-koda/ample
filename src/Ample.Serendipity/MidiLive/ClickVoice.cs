using System.Diagnostics;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// The click of the count-in and the metronome, made on the audio thread: a short tone on every beat, higher on the first of a bar. It keeps its own beat and
/// leans towards the place of the song when it is told where that is, so the steps of that report are not heard.
/// </summary>
/// <param name="rate">The rate of the output.</param>
/// <param name="channels">The channels of the output.</param>
/// <param name="tempo">The tempo.</param>
/// <param name="beatsPerBar">The beats of a bar.</param>
/// <param name="fromBeat">The beat it starts at.</param>
/// <param name="untilBeat">The beat it stops at.</param>
/// <param name="clock">Gives the moment (the ticks of the messages).</param>
/// <param name="frequency">The ticks of a second.</param>
/// <param name="zeroFrame">The frame of the audio clock <paramref name="zeroBeat"/> falls on, or null: it starts at <paramref name="fromBeat"/> with its first buffer.</param>
/// <param name="zeroBeat">The beat of that frame.</param>
internal sealed class ClickVoice(
    int rate, int channels, double tempo, double beatsPerBar, double fromBeat, double untilBeat, Func<long> clock, long frequency, long? zeroFrame = null,
    double zeroBeat = 0)
    : IAudioVoice, IClockedVoice
{
    private const double Seconds = 0.03;
    private const double Jump = 0.25;   // the song is somewhere else: go there; anything nearer is made up slowly
    private const double Alike = 0.015;   // seconds: the reports of the place are not finer than this, so the clicks stay on their own clock

    private readonly double peak = Math.Pow(10, Decibels / 20);
    private readonly double start = fromBeat;
    private double beat = fromBeat;
    private double beatsPerFrame = tempo / 60 / rate;
    private long last = (long)Math.Ceiling(fromBeat - 1e-9) - 1;
    private int left;
    private double turn;
    private double step;
    private long zeroTicks;
    private Report? told;
    private Report? used;
    private long bufferStart = -1;

    private sealed record Report(double Beat, long Ticks, double Tempo);

    /// <summary>Gets or sets how loud the clicks are, in dB: the setting "Click level".</summary>
    public static double Decibels { get; set; } = -12;

    /// <inheritdoc/>
    public string Name => "metronome";

    /// <summary>Gets the moment beat 0 (or the beat of the chosen frame) was handed to the output, or 0 before the first buffer.</summary>
    public long ZeroTicks => Interlocked.Read(ref zeroTicks);

    /// <summary>Tells where the song is (any thread but the audio thread).</summary>
    /// <param name="at">The beat.</param>
    /// <param name="ticks">The moment.</param>
    /// <param name="songTempo">The tempo.</param>
    public void Follow(double at, long ticks, double songTempo) => Volatile.Write(ref told, new Report(at, ticks, songTempo));

    /// <inheritdoc/>
    public void BufferStartsAt(long frame) => bufferStart = frame;

    /// <inheritdoc/>
    public bool Render(Span<float> interleaved, int frames)
    {
        long now = clock();
        if (zeroFrame is { } zero && bufferStart >= 0 && used is null)
        {
            // on the clock of the output until the song says where it is: the beat is on that very frame, also for a song that starts there
            beat = zeroBeat + ((bufferStart - zero) * beatsPerFrame);
            if (zeroTicks == 0) Interlocked.Exchange(ref zeroTicks, Math.Max(1, now + (long)((zero - bufferStart) / (double)rate * frequency)));
        }

        if (zeroTicks == 0) Interlocked.Exchange(ref zeroTicks, Math.Max(1, now - (long)(start * 60 / tempo * frequency)));
        Report? news = Volatile.Read(ref told);
        if (news is not null && !ReferenceEquals(news, used))
        {
            used = news;
            if (news.Tempo > 0) beatsPerFrame = news.Tempo / 60 / rate;
            double off = news.Beat + ((now - news.Ticks) / (double)frequency * news.Tempo / 60) - beat;
            if (Math.Abs(off) > Jump)
            {
                beat += off;
                last = (long)Math.Ceiling(beat - 1e-9) - 1;
            }
            else if (Math.Abs(off) * 60 / Math.Max(1, news.Tempo) > Alike)
            {
                beat += off * 0.1;
            }
        }

        for (int f = 0; f < frames; f++)
        {
            long at = (long)Math.Floor(beat + 1e-9);
            if (at > last)
            {
                if (beat >= untilBeat - 1e-9) return false;
                last = at;
                double inBar = at - (Math.Floor((at / beatsPerBar) + 1e-9) * beatsPerBar);
                left = (int)(Seconds * rate);
                turn = 0;
                step = 2 * Math.PI * (inBar < 1e-6 ? 1760 : 1175) / rate;
            }

            if (left > 0)
            {
                float v = (float)(peak * Math.Sin(turn) * left / (Seconds * rate));
                for (int c = 0; c < channels; c++) interleaved[(f * channels) + c] += v;
                turn += step;
                left--;
            }

            beat += beatsPerFrame;
        }

        return true;
    }
}

/// <summary>The clicks on the shared output of the Studio.</summary>
internal sealed class ClickPlayer : ITakeClicks
{
    private ClickVoice? voice;
    private bool holds;

    /// <inheritdoc/>
    public long ZeroTicks => voice?.ZeroTicks ?? 0;

    /// <inheritdoc/>
    public bool SongWaits => holds && SongSpeed.Shared.HeldReady;

    /// <inheritdoc/>
    public void Start(double tempo, double beatsPerBar, double fromBeat, double untilBeat)
    {
        Stop();
        if (untilBeat > fromBeat) Make(tempo, beatsPerBar, fromBeat, untilBeat, null, 0);
    }

    /// <inheritdoc/>
    public bool HoldSong()
    {
        if (FuseChainHost.Shared?.StartOnGrid?.Invoke() == true) return false;   // a Perform set plays: the song comes in on its grid
        holds = true;
        SongSpeed.Shared.Hold();
        return true;
    }

    /// <inheritdoc/>
    public void CountIn(double tempo, double beatsPerBar, double beats, double firstBeat, bool goesOn)
    {
        if (!holds) return;
        Stop();
        (int rate, _) = StudioAudioOutput.Shared.ProbeFormat();
        // the count begins a moment from now, after the buffers that are on their way
        long zero = StudioAudioOutput.Shared.FramesPlayed + (rate / 10) + (long)Math.Round(beats * 60 / tempo * rate);
        Make(tempo, beatsPerBar, firstBeat - beats, goesOn ? double.PositiveInfinity : firstBeat, zero, firstBeat);
        SongSpeed.Shared.StartAt(zero);
        holds = false;
    }

    /// <inheritdoc/>
    public void LetSongGo()
    {
        holds = false;
        SongSpeed.Shared.LetGo();
    }

    private void Make(double tempo, double beatsPerBar, double fromBeat, double untilBeat, long? zero, double zeroBeat)
    {
        (int rate, int channels) = StudioAudioOutput.Shared.ProbeFormat();
        ClickVoice made = new(rate, channels, tempo, beatsPerBar, fromBeat, untilBeat, Stopwatch.GetTimestamp, Stopwatch.Frequency, zero, zeroBeat);
        voice = StudioAudioOutput.Shared.Add(made) ? made : null;
    }

    /// <inheritdoc/>
    public void Follow(double beat, long ticks, double tempo) => voice?.Follow(beat, ticks, tempo);

    /// <inheritdoc/>
    public void Stop()
    {
        if (voice is { } old) StudioAudioOutput.Shared.Remove(old);
        voice = null;
    }
}
