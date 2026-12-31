using System.Buffers.Binary;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Engine.Engine;

/// <summary>Separates local block audio from its placement on the song timeline.</summary>
internal static class BlockTiming
{
    internal static bool IsTimeline(BlockNode block) => BlockOrigin.IsTimeline(block);

    /// <summary>
    /// Whether a block is on the song's time (<see cref="EffectWindow.IsArranged"/>) and plays over it as a whole. An effect with a window of its own (ample 3,
    /// <see cref="EffectWindow.Of"/>) is a placed effect, made on its own bars, and so is what follows it until a mixer, a bus or the master.
    /// </summary>
    internal static bool IsArranged(BlockNode block, AmpleDocument document, HashSet<string> visited)
    {
        if (IsTimeline(block)) return true;
        if (!visited.Add(block.Name)) return false;
        if (EffectWindow.Of(block, document.Blocks, AmpleVersions.Of(document.Project)) is not null) return false;
        FromLine? input = block.Froms.Where(f => !f.Disabled).FirstOrDefault(f => f.Input is "in" or "render_in");
        BlockNode? parent = document.Blocks.FirstOrDefault(b => b.Name == input?.Block);
        return parent is not null && IsArranged(parent, document, visited);
    }

    internal static int Origin(BlockNode block, AmpleDocument document) => BlockOrigin.Of(block, document.Blocks, AmpleVersions.Of(document));

    /// <summary>
    /// The length in bars of a block: its placement, its <c>bars</c> parameter, what <paramref name="inferred"/> says about it (an unplaced sequencer is as long as its playlist), else the
    /// length of the block that feeds it, else 8; an echo without a placement runs on after that until it is gone (<see cref="EchoRing"/>), and an instrument that plays to the end of the song
    /// sounds on into the tail of the master (<see cref="LastNotes"/>).
    /// </summary>
    internal static int Bars(BlockNode block, AmpleDocument document, HashSet<string> visited, Func<BlockNode, int?>? inferred = null) =>
        Bars(block, document, visited, inferred, true);

    /// <summary>The bars an echo rings on after its input ends (<see cref="EchoRing"/>); 0 for every other block.</summary>
    /// <param name="block">The block.</param>
    /// <param name="document">The song.</param>
    /// <param name="inferred">What is known of the length of a block without one (<see cref="Bars(BlockNode, AmpleDocument, HashSet{string}, Func{BlockNode, int?})"/>).</param>
    /// <returns>The bars.</returns>
    internal static int RingBars(BlockNode block, AmpleDocument document, Func<BlockNode, int?>? inferred = null) =>
        EchoRing.Types.Contains(block.Type) && EchoRing.Rings(block, document.Blocks, AmpleVersions.Of(document.Project))
            ? RingAfter(block, document, FedBars(block, document, [block.Name], inferred, true)) : 0;

    // the whole bars a ring needs after the bars of its input: counted there, for a later bar can be shorter
    private static int RingAfter(BlockNode block, AmpleDocument document, int fed)
    {
        SongClock song = SongClock.Of(document.Project, BuildEngine.FullRate).From(Origin(block, document));
        return BarsAfter(song, fed, EchoRingLength.Seconds(block, song.LongestQuarter() / BuildEngine.FullRate));
    }

    // the bars for the release of an instrument that plays to the last bar of the song (LastNotes)
    private static int ReleaseAfter(BlockNode block, AmpleDocument document, int fed, Func<BlockNode, int?>? inferred)
    {
        if (!LastNotes.Rings(block, document.Blocks, AmpleVersions.Of(document.Project))) return 0;
        int origin = Origin(block, document);
        return origin - 1 + fed < BuildEngine.SongBars(document.Blocks, inferred) ? 0
            : BarsAfter(SongClock.Of(document.Project, BuildEngine.FullRate).From(origin), fed, LastNotes.Seconds);
    }

    private static int BarsAfter(SongClock song, int fed, double seconds)
    {
        if (seconds <= 0) return 0;
        long end = song.BarStart(fed + 1) + (long)Math.Ceiling(seconds * BuildEngine.FullRate);
        return song.IsConstant ? (int)((end - song.BarStart(fed + 1) + song.BarFrames(1) - 1) / song.BarFrames(1)) : song.BarAt(end - 1) - fed;
    }

    private static int Bars(BlockNode block, AmpleDocument document, HashSet<string> visited, Func<BlockNode, int?>? inferred, bool ringing)
    {
        if (!visited.Add(block.Name)) return 8;
        if (block.Parts.Count > 0) return block.Parts.Max(p => p.At + p.Length) - block.Parts.Min(p => p.At) + (ringing ? TailBars.Of(block) : 0);
        if (block.Parameters.FirstOrDefault(p => p.Name == "bars") is { Number: double bars }) return Math.Max(1, (int)bars);
        if (inferred?.Invoke(block) is int known) return Math.Max(1, known);
        int fed = FedBars(block, document, visited, inferred, ringing);
        return ringing && EchoRing.Types.Contains(block.Type) && EchoRing.Rings(block, document.Blocks, AmpleVersions.Of(document.Project)) ? fed + RingAfter(block, document, fed)
            : ringing ? fed + ReleaseAfter(block, document, fed, inferred) : fed;
    }

    // the length of a block without one of its own, before its own ring
    private static int FedBars(BlockNode block, AmpleDocument document, HashSet<string> visited, Func<BlockNode, int?>? inferred, bool ringing)
    {
        if (block.AutoBars is int followed)
        {
            // the notes say how long it is; an echo between them and this block adds its ring
            BlockNode? before = document.Blocks.FirstOrDefault(b => b.Name == block.Froms.FirstOrDefault(f => !f.Disabled && f.Input == "in")?.Block);
            if (!ringing || before is null || IsTimeline(before)) return followed;
            return followed + Bars(before, document, [.. visited], inferred, true) - Bars(before, document, [.. visited], inferred, false);
        }

        // a curve or a follow that is not placed lasts as long as the song (a control that stops after 8 bars would leave what it steers behind); what reads it (map, fire) follows
        if (block.Type is "curve" or "follow") return Math.Max(8, document.Blocks.Where(b => b.Parts.Count > 0).Select(b => b.Parts.Max(p => p.At + p.Length) - 1).DefaultIfEmpty(8).Max());
        // a send sums up to four inputs, as a mixer does: it lasts until the last of them ends (Z79), not as the first one or 8 bars
        if (block.Type == "send")
        {
            bool follows = OpenLength.Word.IsNew(block, AmpleVersions.Of(document.Project)), places = InputPlaces.Places(block, AmpleVersions.Of(document));
            int begins = places ? Origin(block, document) : 1;
            List<int> lengths = [];   // every wire into a send is one of its inputs, however the song names the port
            foreach (FromLine from in block.Froms.Where(f => !f.Disabled))
            {
                BlockNode? source = document.Blocks.FirstOrDefault(b => b.Name == from.Block);
                if (source is null) continue;
                // from ample 4 a sound on the time of the song (a bus, a mixer, an effect behind one) lasts as long as the song (OpenLength); before, a bus did not count
                if (follows && IsArranged(source, document, [])) lengths.Add(BuildEngine.SongBars(document.Blocks, inferred));
                else if (!IsTimeline(source)) lengths.Add(Bars(source, document, [.. visited], inferred, ringing) + (places ? Origin(source, document) - begins : 0));
            }

            if (lengths.Count > 0) return lengths.Max();
        }

        // a crossfade with a sound from a later bar begins with the earlier of its two and lasts until both end, and a vocoder
        // begins and ends with its carrier; one whose sounds all begin at bar 1
        // keeps the length it always had, but with a sound on the time of the song (a bus, an effect behind a mixer) it lasts as long as the song, as a send does
        if (block.Type is "crossfade" or "vocoder" && InputPlaces.Places(block, AmpleVersions.Of(document)))
        {
            int begins = Origin(block, document);
            BlockNode[] Of(Func<FromLine, bool> wanted) => [.. block.Froms.Where(f => InputPlaces.PlacesInput(block, f, document.Blocks, AmpleVersions.Of(document)) && wanted(f))
                .Select(f => document.Blocks.FirstOrDefault(b => b.Name == f.Block)).OfType<BlockNode>()];
            BlockNode[] sounds = Of(f => InputPlaces.IsSound(block, f));
            bool later = Of(_ => true).Any(b => Origin(b, document) > 1);
            if (sounds.Length > 0 && !later && sounds.Any(b => IsArranged(b, document, []))) return Math.Max(8, BuildEngine.SongBars(document.Blocks, inferred));
            if (sounds.Length > 0 && later)
            {
                return sounds.Max(b => IsArranged(b, document, []) ? BuildEngine.SongBars(document.Blocks, inferred)
                    : Bars(b, document, [.. visited], inferred, ringing) + Origin(b, document) - begins);
            }
        }

        FromLine? input = block.Froms.Where(f => !f.Disabled).FirstOrDefault(f => f.Input is "in" or "render_in" or "notes");
        BlockNode? parent = document.Blocks.FirstOrDefault(b => b.Name == input?.Block);
        return parent is null || IsTimeline(parent) ? 8 : Bars(parent, document, visited, inferred, ringing);
    }

    internal static BlockNode Local(BlockNode block)
    {
        int offset = IsTimeline(block) || block.Parts.Count == 0 ? 0 : block.Parts.Min(p => p.At) - 1;
        BlockNode copy = block.CopyHeader();
        copy.Parts.AddRange(block.Parts.Select(p => p with { At = p.At - offset }));
        copy.Flags.AddRange(block.Flags);
        copy.Froms.AddRange(block.Froms.Where(f => !f.Disabled));
        copy.ControlRefs.AddRange(block.ControlRefs);   // the controls its parameters read go along (they are dependencies too)
        copy.Parameters.AddRange(block.Parameters);
        return copy;
    }

    internal static byte[] Place(byte[] audio, int origin, BarRange range, int samplesPerBar) =>
        PlaceAt(audio, (long)(origin - range.FirstBar) * samplesPerBar, checked(range.Bars * samplesPerBar));

    /// <summary>The same on the clock of the song, whose bars may differ in length.</summary>
    /// <param name="audio">The WAV.</param>
    /// <param name="origin">The bar the WAV starts at.</param>
    /// <param name="range">The bars wanted.</param>
    /// <param name="clock">The clock of the song.</param>
    /// <returns>A WAV of exactly the range, silent where the source has no frames.</returns>
    internal static byte[] Place(byte[] audio, int origin, BarRange range, SongClock clock) =>
        PlaceAt(audio, Offset(origin, range, clock), checked((int)clock.Frames(range.FirstBar, range.Bars)));

    /// <summary>The frames from the first bar of a range to another bar, on the clock of the song.</summary>
    /// <param name="origin">The other bar.</param>
    /// <param name="range">The range.</param>
    /// <param name="clock">The clock of the song.</param>
    /// <returns>The frames; below 0 when the bar lies before the range.</returns>
    internal static long Offset(int origin, BarRange range, SongClock clock) => clock.BarStart(origin) - clock.BarStart(range.FirstBar);

    /// <summary>
    /// The samples are moved as bytes, 16-bit and float, so nothing is rounded and no channel is unpacked (MEM-3). A take that has the frames wanted already,
    /// as every input of a song with a tail, is given back itself: the readers of an input never write into it.
    /// </summary>
    private static byte[] PlaceAt(byte[] audio, long offset, int wanted)
    {
        bool floats = FloatTake.Is(audio);
        int rate, frames, start = 44;
        bool stereo;
        if (floats)
        {
            FloatTake.FloatView view = new(audio);
            (stereo, rate, frames, start) = (view.Stereo, view.SampleRate, view.Frames, FloatTake.Data(audio).Start);
        }
        else if (ChannelAudio.IsStereo(audio))
        {
            (stereo, rate) = (true, StereoWav.SampleRate(audio));
            (start, frames) = StereoWav.Data(audio);
        }
        else
        {
            (stereo, rate, frames) = (false, Wav.SampleRate(audio), Wav.Frames(audio));
        }

        byte[] Header(int length) => floats ? FloatTake.Header(length, stereo, rate) : stereo ? StereoWav.Header(length, rate) : Wav.Header(length, rate);
        int align = (floats ? 4 : 2) * (stereo ? 2 : 1);
        if (offset == 0 && frames == wanted && start == 44 && audio.Length == 44 + ((long)wanted * align) && HasHeader(audio, Header(0))) return audio;
        byte[] placed = Header(wanted);
        int source = (int)Math.Min(frames, Math.Max(0, -offset)), target = (int)Math.Min(wanted, Math.Max(0, offset));
        int count = Math.Min(frames - source, wanted - target);
        if (count > 0) audio.AsSpan(start + (source * align), count * align).CopyTo(placed.AsSpan(44 + (target * align)));
        return placed;
    }

    // whether a take has the header our own writer gives its length: the one of an empty take, with the two sizes of this one
    private static bool HasHeader(byte[] audio, byte[] empty) =>
        audio.AsSpan(0, 4).SequenceEqual(empty.AsSpan(0, 4)) && audio.AsSpan(8, 32).SequenceEqual(empty.AsSpan(8, 32))
        && BinaryPrimitives.ReadInt32LittleEndian(audio.AsSpan(4)) == audio.Length - 8 && BinaryPrimitives.ReadInt32LittleEndian(audio.AsSpan(40)) == audio.Length - 44;

    /// <summary>
    /// The same as <see cref="Place(byte[], int, BarRange, int)"/> for a WAV that is read from a stream: only the frames of the range are read and kept,
    /// so a range cut of a long take does not hold the whole take in memory. The header (format and other chunks) is kept as it is.
    /// </summary>
    /// <param name="wav">The WAV, read from its start.</param>
    /// <param name="origin">The bar the WAV starts at.</param>
    /// <param name="range">The bars wanted.</param>
    /// <param name="samplesPerBar">Frames per bar.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>A WAV of exactly the range, silent where the source has no frames.</returns>
    internal static Task<byte[]> PlaceAsync(Stream wav, int origin, BarRange range, int samplesPerBar, CancellationToken cancellationToken) =>
        PlaceAtAsync(wav, (long)(origin - range.FirstBar) * samplesPerBar, checked((long)range.Bars * samplesPerBar), cancellationToken);

    /// <summary>The same on the clock of the song, whose bars may differ in length.</summary>
    /// <param name="wav">The WAV, read from its start.</param>
    /// <param name="origin">The bar the WAV starts at.</param>
    /// <param name="range">The bars wanted.</param>
    /// <param name="clock">The clock of the song.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>A WAV of exactly the range.</returns>
    internal static Task<byte[]> PlaceAsync(Stream wav, int origin, BarRange range, SongClock clock, CancellationToken cancellationToken) =>
        PlaceAtAsync(wav, Offset(origin, range, clock), clock.Frames(range.FirstBar, range.Bars), cancellationToken);

    // offset is where the source's first frame lands in the frames wanted
    private static async Task<byte[]> PlaceAtAsync(Stream wav, long offset, long wanted, CancellationToken cancellationToken)
    {
        MemoryStream header = new();
        byte[] riff = await ReadExactlyAsync(wav, 12, cancellationToken).ConfigureAwait(false);
        if (riff[0] != 'R' || riff[1] != 'I' || riff[2] != 'F' || riff[3] != 'F' || riff[8] != 'W' || riff[9] != 'A' || riff[10] != 'V' || riff[11] != 'E')
        {
            throw new InvalidDataException("The take is not a WAV.");
        }

        header.Write(riff);
        int align = 0;
        long dataSize;
        while (true)
        {
            byte[] chunk = await ReadExactlyAsync(wav, 8, cancellationToken).ConfigureAwait(false);
            uint size = BitConverter.ToUInt32(chunk, 4);
            if (chunk[0] == 'd' && chunk[1] == 'a' && chunk[2] == 't' && chunk[3] == 'a')
            {
                dataSize = size;
                break;
            }

            if (size > 1 << 20) throw new InvalidDataException("A WAV chunk before the samples is too large.");
            byte[] body = await ReadExactlyAsync(wav, (int)size + (int)(size % 2), cancellationToken).ConfigureAwait(false);
            if (chunk[0] == 'f' && chunk[1] == 'm' && chunk[2] == 't' && chunk[3] == ' ' && size >= 16) align = BitConverter.ToUInt16(body, 12);
            header.Write(chunk);
            header.Write(body);
        }

        if (align <= 0) throw new InvalidDataException("The take has no format before its samples.");
        long frames = dataSize / align;
        long source = Math.Min(frames, Math.Max(0, -offset)), target = Math.Min(wanted, Math.Max(0, offset));
        long count = Math.Max(0, Math.Min(frames - source, wanted - target));
        long outBytes = checked(wanted * align);
        if (outBytes > int.MaxValue - header.Length - 8) throw new InvalidDataException("The range is too long for one take.");
        byte[] result = new byte[header.Length + 8 + outBytes];
        header.ToArray().CopyTo(result, 0);
        int dataAt = (int)header.Length + 8;
        "data"u8.CopyTo(result.AsSpan(dataAt - 8));
        BitConverter.TryWriteBytes(result.AsSpan(dataAt - 4), (uint)outBytes);
        BitConverter.TryWriteBytes(result.AsSpan(4), (uint)(result.Length - 8));
        await SkipAsync(wav, source * align, cancellationToken).ConfigureAwait(false);
        if (count > 0) await wav.ReadExactlyAsync(result.AsMemory(dataAt + (int)(target * align), (int)(count * align)), cancellationToken).ConfigureAwait(false);
        return result;
    }

    private static async Task<byte[]> ReadExactlyAsync(Stream stream, int length, CancellationToken cancellationToken)
    {
        byte[] bytes = new byte[length];
        await stream.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
        return bytes;
    }

    private static async Task SkipAsync(Stream stream, long bytes, CancellationToken cancellationToken)
    {
        if (bytes <= 0) return;
        if (stream.CanSeek)
        {
            stream.Seek(bytes, SeekOrigin.Current);
            return;
        }

        byte[] buffer = new byte[81920];
        while (bytes > 0)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, bytes)), cancellationToken).ConfigureAwait(false);
            if (read == 0) throw new EndOfStreamException();
            bytes -= read;
        }
    }
}
