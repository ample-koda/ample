// After OpenMPT soundlib/OPL.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
using Ample.Tracker.Foundations;

namespace Ample.Tracker.Playing;

/// <summary>The FM chip of a module: 18 channels that the voices of the engine borrow.</summary>
internal sealed class OplBank
{
    /// <summary>The channels of the chip.</summary>
    internal const int Channels = Opl3Chip.Channels;

    private const int Count = Channels;
    private const int PatchBytes = 11;

    /// <summary>What the bank remembers per channel: its voice (or -1), its key and block, its last voice, its patch.</summary>
    private const int Fields = 3 + PatchBytes;

    /// <summary>The number of words of a state, without those of the voices.</summary>
    internal static int BankWords => Opl3Chip.Words + Count * Fields;

    /// <summary>True when the chip was used since the start.</summary>
    internal bool Active;

    private readonly Opl3Chip chip;
    private readonly bool beating;
    private readonly int rate;
    private readonly int[] voiceOf = new int[Count];
    private readonly int[] keys = new int[Count];
    private readonly int[] lastVoice = new int[Count];
    private readonly byte[] patches = new byte[Count * PatchBytes];

    // the channel of each voice; from 64 on it was cut and is only a hint
    private readonly int[] channelOf;

    internal OplBank(int rate, bool beating, int voices)
    {
        this.rate = rate;
        this.beating = beating;
        chip = new Opl3Chip(rate);
        channelOf = new int[voices];
        Reset();
    }

    internal void Reset()
    {
        chip.Reset();
        chip.Write(0x105, 1);
        chip.Write(0x08, 0);
        chip.Write(0xBD, 0);
        Array.Fill(voiceOf, -1);
        Array.Fill(channelOf, -1);
        Array.Clear(lastVoice);
        Array.Clear(keys);
        Array.Clear(patches);
        Active = false;
    }

    private static int OperatorAt(int channel) => (channel >= 9 ? 256 : 0) + channel % 9 / 3 * 8 + channel % 3;

    private static int ChannelAt(int channel) => (channel >= 9 ? 256 : 0) + channel % 9;

    private int Find(int voice) => channelOf[voice] >= 0 && channelOf[voice] < 64 ? channelOf[voice] : -1;

    private int Give(int voice, int channel)
    {
        voiceOf[channel] = voice;
        lastVoice[channel] = voice;
        channelOf[voice] = channel;
        return channel;
    }

    /// <summary>A channel for a voice: its own, a free one, one whose key is up; -1 when all are busy.</summary>
    private int Borrow(int voice)
    {
        int own = channelOf[voice];
        if (own >= 64 && voiceOf[own - 64] == -1) return Give(voice, own - 64);
        if (own >= 0 && own < 64) return own;
        int released = -1;
        for (int c = 0; c < Count; c++)
        {
            if (voiceOf[c] == -1) return Give(voice, c);
            if ((keys[c] & 0x20) == 0) released = c;
        }

        if (released < 0) return -1;
        channelOf[voiceOf[released]] = -1;
        return Give(voice, released);
    }

    /// <summary>Sets the sound of a voice.</summary>
    internal void Patch(int voice, OplPatch patch)
    {
        int c = Borrow(voice);
        if (c < 0) return;
        for (int i = 0; i < PatchBytes; i++) patches[c * PatchBytes + i] = patch.Bytes[i];
        for (int op = 0; op < 2; op++)
        {
            int at = OperatorAt(c) + op * 3;
            chip.Write(0x20 + at, patch.Bytes[op]);
            chip.Write(0x40 + at, patch.Bytes[2 + op]);
            chip.Write(0x60 + at, patch.Bytes[4 + op]);
            chip.Write(0x80 + at, patch.Bytes[6 + op]);
            chip.Write(0xE0 + at, patch.Bytes[8 + op]);
        }

        chip.Write(0xC0 + ChannelAt(c), patch.Bytes[10]);
    }

    internal void Frequency(int voice, double hertz, bool off)
    {
        int c = Find(voice);
        if (c < 0) return;
        int number = OplVoice.NumberFor(hertz);
        if (beating) number = Math.Min((number & 1023) + (voice & 3), 1023) | (number & 0x1C00);
        keys[c] = (off ? 0 : 0x20) | (number >> 8);
        chip.Write(0xA0 + ChannelAt(c), (byte)(number & 255));
        chip.Write(0xB0 + ChannelAt(c), (byte)keys[c]);
        Active = true;
    }

    /// <summary>The volume of a voice, 0 to 63.</summary>
    internal void Volume(int voice, int volume)
    {
        int c = Find(voice);
        if (c < 0) return;
        int at = 0x40 + OperatorAt(c), own = c * PatchBytes;
        if ((patches[own + 10] & 1) != 0) chip.Write(at, OplVoice.LevelFor(volume, patches[own + 2]));
        chip.Write(at + 3, OplVoice.LevelFor(volume, patches[own + 3]));
    }

    /// <summary>The level of the modulator, 0 to 63: what a filter macro does to a sound of the chip.</summary>
    internal void Modulation(int voice, int volume)
    {
        int c = Find(voice);
        if (c >= 0) chip.Write(0x40 + OperatorAt(c), OplVoice.LevelFor(volume, patches[c * PatchBytes + 2]));
    }

    internal void Pan(int voice, int pan)
    {
        int c = Find(voice);
        if (c >= 0) chip.Write(0xC0 + ChannelAt(c), (byte)((patches[c * PatchBytes + 10] & 0xCF) | OplVoice.SidesOf(pan)));
    }

    /// <summary>The key goes up.</summary>
    internal void Off(int voice)
    {
        int c = Find(voice);
        if (c < 0) return;
        keys[c] &= ~0x20;
        chip.Write(0xB0 + ChannelAt(c), (byte)keys[c]);
    }

    /// <summary>The key goes up, the volume to its lowest, and the channel is free.</summary>
    internal void Cut(int voice)
    {
        int c = Find(voice);
        if (c < 0) return;
        Off(voice);
        Volume(voice, 0);
        voiceOf[c] = -1;
        channelOf[voice] = c + 64;
    }

    /// <summary>A note goes on in another voice.</summary>
    internal void Move(int from, int to)
    {
        int c = Find(from);
        if (c < 0) return;
        int old = Find(to);
        if (old >= 0) voiceOf[old] = -1;
        channelOf[from] = -1;
        Give(to, c);
    }

    internal bool IsSilent => !Active || chip.IsSilent;

    internal void Render(float[] stereo, double[]? parts, int frames) => chip.Render(stereo, parts, frames);

    /// <summary>The voice that a channel of the chip played last.</summary>
    internal int VoiceOf(int channel) => lastVoice[channel];

    /// <summary>How long the notes that were released may still sound, in frames.</summary>
    internal long TailFrames(Score score)
    {
        if (!Active) return 0;
        long longest = 0;
        foreach (ScoreSample sample in score.Samples)
        {
            if (sample.IsOpl) longest = Math.Max(longest, Math.Min(OplVoice.ReleaseFrames(sample.Source.Opl!), 1L << 24));
        }

        return longest * rate / Opl3Chip.NativeRate + 1;
    }

    internal int StateWords => BankWords + channelOf.Length + 1;

    internal void Save(long[] words, int from)
    {
        long[] own = new long[Opl3Chip.Words];
        chip.Save(own);
        int at = from;
        foreach (long word in own) words[at++] = word;
        for (int c = 0; c < Count; c++)
        {
            words[at++] = voiceOf[c];
            words[at++] = keys[c];
            words[at++] = lastVoice[c];
            for (int i = 0; i < PatchBytes; i++) words[at++] = patches[c * PatchBytes + i];
        }

        foreach (int channel in channelOf) words[at++] = channel;
        words[at] = Active ? 1 : 0;
    }

    /// <summary>Puts a state back; false when it is none, and then nothing has changed.</summary>
    internal bool Load(long[] words, int from)
    {
        long[] own = new long[Opl3Chip.Words];
        for (int i = 0; i < own.Length; i++) own[i] = words[from + i];
        int at = from + own.Length;
        for (int c = 0; c < Count; c++)
        {
            bool good = words[at] >= -1 && words[at] < channelOf.Length && words[at + 1] >= 0 && words[at + 1] < 64
                && words[at + 2] >= 0 && words[at + 2] < channelOf.Length;
            for (int i = 0; i < PatchBytes; i++) good = good && words[at + 3 + i] >= 0 && words[at + 3 + i] < 256;
            if (!good) return false;
            at += Fields;
        }

        for (int i = 0; i < channelOf.Length; i++)
        {
            long channel = words[at + i];
            if (channel < -1 || (channel >= Count && (channel < 64 || channel >= 64 + Count))) return false;
        }

        if (!chip.Restore(own)) return false;
        at = from + own.Length;
        for (int c = 0; c < Count; c++)
        {
            voiceOf[c] = (int)words[at];
            keys[c] = (int)words[at + 1];
            lastVoice[c] = (int)words[at + 2];
            for (int i = 0; i < PatchBytes; i++) patches[c * PatchBytes + i] = (byte)words[at + 3 + i];
            at += Fields;
        }

        for (int i = 0; i < channelOf.Length; i++) channelOf[i] = (int)words[at + i];
        Active = words[at + channelOf.Length] != 0;
        return true;
    }
}
