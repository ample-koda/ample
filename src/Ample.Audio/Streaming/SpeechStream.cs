using Ample.Audio.Engine;
using Ample.Language;
using Ample.Speech;

namespace Ample.Audio.Streaming;

/// <summary>
/// The speech block in words mode as a live twin (A4 of plan/live-all). Build renders every word on its own (its note, pitch, rate, seed and voice) and sums them, so the words
/// are the units: a worker makes the take through <see cref="SpeechRenderer.RenderWithMemo"/>, where a word that was made before comes from <see cref="SpeechUnitMemo"/> and only the
/// words an edit changed are made again; the take is the build's bit for bit, the gain, the level and the mix are applied to it in the build's own order. The audio thread only copies
/// from the finished take (silence, counted, until it is ready), so a seek is exact and costs nothing. Text mode makes one utterance whose sentences join inside the engine: it plays its
/// take. A live keyboard cannot speak (the length of a note is unknown at its note-on).
/// </summary>
internal sealed class SpeechStream : ISeekableInstrument, IFloatInstrument, IDisposable
{
    private readonly RenderRequest request;
    private readonly int length;
    private readonly CancellationTokenSource stop = new();
    private readonly bool floats;
    private short[]? samples;
    private float[]? floated;
    private int made;   // 1 once the take is there (set after the take itself, so a reader that sees it sees the take)
    private long position;
    private int underruns;
    private volatile bool failed;

    private SpeechStream(RenderRequest request, int length, SpeechUnitMemo memo)
    {
        this.request = request;
        this.length = length;
        floats = FloatTake.Makes("speech", false, request.FloatMode);
        // the worker owns the render; the thread is a long one so the pool never delays it
        Task.Factory.StartNew(() => Make(memo), stop.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default).ContinueWith(
            t => failed = true, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    }

    /// <summary>Why a speech block plays its take, or null: only words mode with notes has a live twin.</summary>
    /// <param name="block">The block.</param>
    /// <returns>A short reason, or null.</returns>
    public static string? TakeReason(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        string mode = block.Parameters.FirstOrDefault(p => p.Name == "mode")?.Value.Trim().Trim('"') ?? string.Empty;
        if (!string.Equals(mode, "words", StringComparison.OrdinalIgnoreCase)) return "text mode is one utterance (its sentences join inside the engine): it plays its take";
        string level = block.Parameters.FirstOrDefault(p => p.Name == "level")?.Value.Trim().Trim('"') ?? string.Empty;
        return string.Equals(level, SpeechLevels.Peak, StringComparison.OrdinalIgnoreCase)
            ? "level peak measures the whole take: it plays its take"
            : null;
    }

    /// <summary>Makes the twin of a speech block in words mode, or null.</summary>
    /// <param name="request">The block with its notes input.</param>
    /// <param name="memo">The words made before; null: the shared memo.</param>
    /// <returns>The stream, or null.</returns>
    public static SpeechStream? Of(RenderRequest request, SpeechUnitMemo? memo = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (TakeReason(request.Block) is not null || !request.Inputs.ContainsKey("notes")) return null;
        long frames = (long)request.BarCount * request.SamplesPerBar;
        return frames is > 0 and <= int.MaxValue ? new SpeechStream(request, (int)frames, memo ?? SpeechUnitMemo.Shared) : null;
    }

    /// <summary>Gets a value indicating whether the take is made and plays.</summary>
    public bool Ready => Volatile.Read(ref made) != 0;

    /// <summary>Gets a value indicating whether the render failed (Build refuses the block too): the take of the block says why.</summary>
    public bool Failed => failed;

    /// <summary>Gets how many buffers the audio thread found the take not ready for.</summary>
    public int Underruns => Volatile.Read(ref underruns);

    /// <inheritdoc/>
    public string BlockType => "speech";

    /// <inheritdoc/>
    public int Channels => 1;

    /// <inheritdoc/>
    public long LengthFrames => length;

    /// <inheritdoc/>
    public long Position => Volatile.Read(ref position);

    /// <inheritdoc/>
    public bool GivesFloat => floats;

    /// <inheritdoc/>
    public bool HasNoState => true;

    /// <inheritdoc/>
    public bool NoteOn(int pitch, int velocity) => false;

    /// <inheritdoc/>
    public void NoteOff(int pitch)
    {
    }

    /// <inheritdoc/>
    public void Restart() => Volatile.Write(ref position, 0);

    /// <inheritdoc/>
    public bool SkipTo(long frame)
    {
        Volatile.Write(ref position, Math.Clamp(frame, 0, length));
        return true;
    }

    /// <inheritdoc/>
    public long[] SaveState() => [];

    /// <inheritdoc/>
    public void RestoreState(long[] values)
    {
    }

    /// <inheritdoc/>
    public void Render(Span<int> interleaved, int frames, int channels)
    {
        long from = Volatile.Read(ref position);
        bool ready = Volatile.Read(ref made) != 0;
        short[]? take = Volatile.Read(ref samples);
        float[]? taken = Volatile.Read(ref floated);
        if (!ready && from < length) Interlocked.Increment(ref underruns);
        for (int i = 0; i < frames; i++)
        {
            long frame = from + i;
            int v = !ready ? 0 : floats && taken is not null ? (frame < taken.Length ? FloatTake.Round(taken[frame]) : 0) : take is not null && frame < take.Length ? take[frame] : 0;
            for (int c = 0; c < channels; c++) interleaved[(i * channels) + c] = v;
        }

        Volatile.Write(ref position, Math.Min(length, from + frames));
    }

    /// <inheritdoc/>
    public void RenderFloat(Span<float> interleaved, int frames, int channels)
    {
        long from = Volatile.Read(ref position);
        float[]? take = Volatile.Read(ref floated);
        if (Volatile.Read(ref made) == 0 && from < length) Interlocked.Increment(ref underruns);
        for (int i = 0; i < frames; i++)
        {
            long frame = from + i;
            float v = take is not null && frame < take.Length ? take[frame] : samples is { } s && frame < s.Length ? s[frame] / 32768f : 0f;
            for (int c = 0; c < channels; c++) interleaved[(i * channels) + c] = v;
        }

        Volatile.Write(ref position, Math.Min(length, from + frames));
    }

    /// <summary>Ends the worker.</summary>
    public void Dispose()
    {
        stop.Cancel();
        stop.Dispose();
    }

    private void Make(SpeechUnitMemo memo)
    {
        try
        {
            SpeechRenderer renderer = new();
            RenderOutput output = renderer.RenderWithMemo(request, memo, stop.Token).AsTask().GetAwaiter().GetResult().First(o => o.Role is "out" or "audio");
            if (FloatTake.Is(output.Data))
            {
                (float[] left, _, _, _) = FloatTake.Decode(output.Data);
                Volatile.Write(ref floated, left);
                Volatile.Write(ref made, 1);
                return;
            }

            short[] take = new short[(output.Data.Length - 44) / 2];
            for (int i = 0; i < take.Length; i++) take[i] = BitConverter.ToInt16(output.Data, 44 + (2 * i));
            Volatile.Write(ref samples, take);
            Volatile.Write(ref made, 1);
        }
        catch (Exception ex) when (ex is Ample.Core.Abstractions.AmpleException or OperationCanceledException or InvalidOperationException or ArgumentException)
        {
            failed = true;
        }
    }
}
