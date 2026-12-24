// After Opal, the OPL3 emulator of Reality, which its author gave to the public domain, with the corrections of OpenMPT.
using Ample.Speech;

namespace Ample.Tracker.Foundations;

public sealed partial class Opl3Chip
{
    private const int Operators = 36;
    private const int Off = 0;
    private const int Attacks = 1;
    private const int Decays = 2;
    private const int Holds = 3;
    private const int Releases = 4;
    private const int LevelOff = 511;
    private const int Registers = 512;

    // what an operator remembers: phase, level, stage, its last two results, whether its key is down
    private const int Fields = 6;
    private const int Globals = 10;

    private static readonly int[] Sines = MakeSines();
    private static readonly int[] Powers = MakePowers();
    private static readonly int[] Multipliers = [1, 2, 4, 6, 8, 10, 12, 14, 16, 18, 20, 20, 24, 24, 30, 30];
    private static readonly int[] ScaleRom = [0, 32, 40, 45, 48, 51, 53, 55, 56, 58, 59, 60, 61, 62, 63, 64];
    private static readonly int[] ScaleShifts = [15, 1, 2, 0];
    private static readonly int[] RateSteps = [1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 0, 0, 1, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0];

    private readonly int rate;
    private readonly byte[] registers = new byte[Registers];

    private readonly int[] phase = new int[Operators];
    private readonly int[] level = new int[Operators];
    private readonly int[] stage = new int[Operators];
    private readonly int[] out0 = new int[Operators];
    private readonly int[] out1 = new int[Operators];
    private readonly int[] key = new int[Operators];

    // worked out from the registers
    private readonly int[] shifts = new int[Operators * 3];
    private readonly int[] adds = new int[Operators * 3];
    private readonly int[] lows = new int[Operators * 3];
    private readonly int[] quiet = new int[Operators];
    private readonly int[] hold = new int[Operators];
    private readonly int[] pairOf = new int[Channels];

    // the last two samples of each channel, left and right
    private readonly int[] lastOf = new int[Channels * 2];
    private readonly int[] nowOf = new int[Channels * 2];

    private int clock;
    private int tremoloClock;
    private int tremolo;
    private int vibratoTick;
    private int vibratoClock;
    private int saved;
    private int lastLeft;
    private int lastRight;
    private int nowLeft;
    private int nowRight;

    /// <summary>A silent chip.</summary>
    /// <param name="sampleRate">The rate of its output, 8000 to 192000.</param>
    /// <exception cref="ArgumentOutOfRangeException">The rate is outside its range.</exception>
    public Opl3Chip(int sampleRate)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 8000);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sampleRate, 192000);
        rate = sampleRate;
        Reset();
    }

    private static int[] MakeSines()
    {
        int[] table = new int[256];
        for (int i = 0; i < 256; i++) table[i] = (int)Math.Floor(-Logs.Log2(DeterministicMath.Sin((i + 0.5) * Math.PI / 512)) * 256 + 0.5);
        return table;
    }

    private static int[] MakePowers()
    {
        int[] table = new int[256];
        for (int i = 0; i < 256; i++) table[i] = (int)Math.Floor((DeterministicMath.Exp2((255 - i) / 256.0) - 1) * 1024 + 0.5);
        return table;
    }

    public partial void Reset()
    {
        Array.Clear(registers);
        Array.Clear(phase);
        Array.Clear(stage);
        Array.Clear(out0);
        Array.Clear(out1);
        Array.Clear(key);
        Array.Clear(lastOf);
        Array.Clear(nowOf);
        Array.Fill(level, LevelOff);
        clock = 0;
        tremoloClock = 0;
        tremolo = 0;
        vibratoTick = 0;
        vibratoClock = 0;
        saved = 0;
        lastLeft = 0;
        lastRight = 0;
        nowLeft = 0;
        nowRight = 0;
        WorkOutAll();
    }

    /// <summary>The first operator of a channel; the second is 3 further.</summary>
    private static int FirstOperator(int channel) => channel / 3 * 6 + channel % 3;

    private static int ChannelOf(int op) => op / 6 * 3 + op % 3;

    private static int RegisterOfOperator(int op) => (op >= 18 ? 256 : 0) + op % 18 / 6 * 8 + op % 6;

    private static int RegisterOfChannel(int channel) => (channel >= 9 ? 256 : 0) + channel % 9;

    private void WorkOutAll()
    {
        for (int c = 0; c < Channels; c++) pairOf[c] = PairOf(c);
        for (int op = 0; op < Operators; op++) WorkOut(op);
    }

    /// <summary>0 is a channel of two operators, 1 the first of a pair of four, 2 the second.</summary>
    private int PairOf(int channel)
    {
        int place = channel % 9, bit = channel >= 9 ? 3 : 0;
        if (place >= 6 || ((registers[0x104] >> (bit + place % 3)) & 1) == 0) return 0;
        return place < 3 ? 1 : 2;
    }

    private void WorkOut(int op)
    {
        int at = RegisterOfOperator(op), channel = ChannelOf(op);
        int home = RegisterOfChannel(pairOf[channel] == 2 ? channel - 3 : channel);
        int number = registers[0xA0 + home] | ((registers[0xB0 + home] & 3) << 8), octave = (registers[0xB0 + home] >> 2) & 7;
        int half = (registers[8] & 0x40) != 0 ? number >> 9 : (number >> 8) & 1;
        int scale = ((octave << 1) | half) >> ((registers[0x20 + at] & 0x10) != 0 ? 0 : 2);
        SetRate(op * 3, registers[0x60 + at] >> 4, scale);
        SetRate(op * 3 + 1, registers[0x60 + at] & 15, scale);
        SetRate(op * 3 + 2, registers[0x80 + at] & 15, scale);
        if (registers[0x60 + at] >> 4 == 15) adds[op * 3] = 0xFFF;
        int held = registers[0x80 + at] >> 4;
        hold[op] = (held < 15 ? held : 31) * 16;
        int down = Math.Max(0, ScaleRom[number >> 6] * 4 - (8 - octave) * 32);
        quiet[op] = (registers[0x40 + at] & 63) * 4 + (down >> ScaleShifts[registers[0x40 + at] >> 6]);
    }

    private void SetRate(int at, int value, int scale)
    {
        int both = value * 4 + scale, high = both >> 2;
        shifts[at] = high < 12 ? 12 - high : 0;
        adds[at] = value == 0 ? 0 : high < 12 ? 1 : 1 << (high - 12);
        lows[at] = (both & 3) * 8;
    }

    public partial void Write(int register, byte value)
    {
        if (register < 0 || register >= Registers) return;
        registers[register] = value;
        int low = register & 255, bank = register >> 8;
        if (register is 8 or 0x104)
        {
            WorkOutAll();
            return;
        }

        if (low >= 0xA0 && low < 0xC9)
        {
            int channel = low & 15;
            if (channel > 8 || low >= 0xC0) return;
            channel += bank * 9;
            int first = FirstOperator(channel);
            WorkOut(first);
            WorkOut(first + 3);
            if (pairOf[channel] == 1)
            {
                WorkOut(first + 6);
                WorkOut(first + 9);
            }

            if (low >= 0xB0) SetKey(channel, (value & 0x20) != 0 ? 1 : 0);
            return;
        }

        int place = low & 31;
        if (low < 0x20 || place > 21 || place % 8 > 5) return;
        WorkOut(bank * 18 + place / 8 * 6 + place % 8);
    }

    private void SetKey(int channel, int down)
    {
        if (pairOf[channel] == 2) return;
        int first = FirstOperator(channel);
        KeyOperator(first, down);
        KeyOperator(first + 3, down);
        if (pairOf[channel] != 1) return;
        KeyOperator(first + 6, down);
        KeyOperator(first + 9, down);
    }

    private void KeyOperator(int op, int down)
    {
        if (key[op] == down) return;
        key[op] = down;
        if (down != 0)
        {
            bool atOnce = registers[0x60 + RegisterOfOperator(op)] >> 4 == 15;
            stage[op] = atOnce ? Decays : Attacks;
            if (atOnce) level[op] = 0;
            phase[op] = 0;
        }
        else if (stage[op] != Off && stage[op] != Releases) stage[op] = Releases;
    }

    public partial bool IsSilent => Quiet() && lastLeft == 0 && lastRight == 0 && nowLeft == 0 && nowRight == 0;

    private bool Quiet()
    {
        for (int op = 0; op < Operators; op++)
        {
            if (stage[op] != Off) return false;
        }

        return true;
    }

    //js-skip: JavaScript has the one below, with null for the parts
    public partial void Render(Span<float> stereo, int frames) => Render(stereo, null, frames);

    /// <summary>The next frames, and those of each channel: per frame left and right of channel 0, then of channel 1, and so on.</summary>
    internal void Render(Span<float> stereo, double[]? parts, int frames)
    {
        bool runs = !Quiet();
        for (int i = 0; i < frames; i++)
        {
            while (saved >= rate)
            {
                lastLeft = nowLeft;
                lastRight = nowRight;
                for (int c = 0; c < Channels * 2; c++) lastOf[c] = nowOf[c];
                Step(runs);
                saved -= rate;
            }

            stereo[i * 2] = (float)((lastLeft * (double)(rate - saved) + nowLeft * (double)saved) / rate / 32768);
            stereo[i * 2 + 1] = (float)((lastRight * (double)(rate - saved) + nowRight * (double)saved) / rate / 32768);
            for (int c = 0; parts is not null && c < Channels * 2; c++)
            {
                parts[i * Channels * 2 + c] = (lastOf[c] * (double)(rate - saved) + nowOf[c] * (double)saved) / rate / 32768;
            }

            saved += NativeRate;
        }
    }

    /// <summary>One sample at the rate of the chip.</summary>
    private void Step(bool runs)
    {
        int left = 0, right = 0;
        for (int c = 0; c < Channels * 2; c++) nowOf[c] = 0;
        if (runs)
        {
            for (int c = 0; c < Channels; c++)
            {
                if (pairOf[c] == 2) continue;
                int first = FirstOperator(c), feedback = registers[0xC0 + RegisterOfChannel(c)];
                if (stage[first] == Off && stage[first + 3] == Off && (pairOf[c] == 0 || (stage[first + 6] == Off && stage[first + 9] == Off)))
                {
                    out0[first] = 0;
                    out1[first] = 0;
                    continue;
                }

                int value = pairOf[c] == 0 ? Two(c, first, feedback) : Four(c, first, feedback);
                nowOf[c * 2] = (feedback & 0x10) != 0 ? value : 0;
                nowOf[c * 2 + 1] = (feedback & 0x20) != 0 ? value : 0;
                left += nowOf[c * 2];
                right += nowOf[c * 2 + 1];
            }
        }

        nowLeft = Math.Clamp(left, -32768, 32767);
        nowRight = Math.Clamp(right, -32768, 32767);
        clock = (clock + 1) & 0xFFFF;
        tremoloClock = tremoloClock == 13439 ? 0 : tremoloClock + 1;
        tremolo = (tremoloClock < 6720 ? tremoloClock : 13440 - tremoloClock) >> ((registers[0xBD] & 0x80) != 0 ? 8 : 10);
        vibratoTick++;
        if (vibratoTick < 1024) return;
        vibratoTick = 0;
        vibratoClock = (vibratoClock + 1) & 7;
    }

    private int Two(int channel, int first, int feedback)
    {
        int shift = (feedback >> 1) & 7, one = Operate(channel, first, 0, shift);
        return (feedback & 1) == 0 ? Operate(channel, first + 3, one, 0) : one + Operate(channel, first + 3, 0, 0);
    }

    private int Four(int channel, int first, int feedback)
    {
        int shift = (feedback >> 1) & 7, one = Operate(channel, first, 0, shift);
        bool apart = (feedback & 1) != 0, second = (registers[0xC0 + RegisterOfChannel(channel + 3)] & 1) != 0;
        if (!second)
        {
            if (!apart)
            {
                int chain = Operate(channel, first + 3, one, 0);
                chain = Operate(channel, first + 6, chain, 0);
                return Operate(channel, first + 9, chain, 0);
            }

            int three = Operate(channel, first + 3, 0, 0);
            three = Operate(channel, first + 6, three, 0);
            return one + Operate(channel, first + 9, three, 0);
        }

        if (!apart)
        {
            int pair = Operate(channel, first + 3, one, 0), other = Operate(channel, first + 6, 0, 0);
            return pair + Operate(channel, first + 9, other, 0);
        }

        int middle = Operate(channel, first + 3, 0, 0);
        int sum = one + Operate(channel, first + 6, middle, 0);
        return sum + Operate(channel, first + 9, 0, 0);
    }

    /// <summary>One operator: its phase, its envelope, its wave.</summary>
    private int Operate(int channel, int op, int modulation, int feedback)
    {
        int at = RegisterOfOperator(op), home = RegisterOfChannel(channel), flags = registers[0x20 + at];
        int number = registers[0xA0 + home] | ((registers[0xB0 + home] & 3) << 8), octave = (registers[0xB0 + home] >> 2) & 7;
        int step = number << octave;
        if ((flags & 0x40) != 0) step += Vibrato(number) << octave;
        phase[op] = (phase[op] + step * Multipliers[flags & 15] / 2) & 0xFFFFF;
        int loud = (level[op] + quiet[op] + ((flags & 0x80) != 0 ? tremolo : 0)) << 3;
        if (!Envelope(op, (flags & 0x20) != 0))
        {
            out0[op] = 0;
            out1[op] = 0;
            return 0;
        }

        int turn = modulation;
        if (feedback != 0) turn += (out0[op] + out1[op]) >> (9 - feedback);
        int value = Wave(registers[0xE0 + at] & 7, (phase[op] >> 10) + turn, loud);
        out1[op] = out0[op];
        out0[op] = value;
        return value;
    }

    private int Vibrato(int number)
    {
        if ((vibratoClock & 3) == 0) return 0;
        int size = (number >> 7) & 7;
        if ((registers[0xBD] & 0x40) == 0) size >>= 1;
        if ((vibratoClock & 1) != 0) size >>= 1;
        return (vibratoClock & 4) != 0 ? -size : size;
    }

    /// <summary>The next step of the envelope; false when the operator is off.</summary>
    private bool Envelope(int op, bool held)
    {
        int now = stage[op];
        if (now == Off) return false;
        if (now == Holds && held) return true;
        int at = op * 3 + (now == Attacks ? 0 : now == Decays ? 1 : 2), shift = shifts[at], add = 0;
        if ((clock & ((1 << shift) - 1)) == 0) add = adds[at] >> RateSteps[lows[at] + ((clock >> shift) & 7)];
        if (now == Attacks)
        {
            level[op] += (add * ~level[op]) >> 3;
            if (level[op] > 0) return true;
            level[op] = 0;
            stage[op] = Decays;
            return true;
        }

        level[op] += add;
        if (now == Decays)
        {
            if (level[op] < hold[op]) return true;
            level[op] = hold[op];
            stage[op] = Holds;
            return true;
        }

        if (level[op] < LevelOff) return true;
        level[op] = LevelOff;
        stage[op] = Off;
        return false;
    }

    private static int Wave(int wave, int place, int loud)
    {
        int offset = place & 255, sine;
        bool negative = false;
        switch (wave)
        {
            case 1:
                if ((place & 0x200) != 0) offset = 0;
                else if ((place & 0x100) != 0) offset ^= 255;
                sine = Sines[offset];
                break;
            case 2:
                if ((place & 0x100) != 0) offset ^= 255;
                sine = Sines[offset];
                break;
            case 3:
                if ((place & 0x100) != 0) offset = 0;
                sine = Sines[offset];
                break;
            case 4:
            case 5:
                if ((place & 0x200) != 0) offset = 0;
                else
                {
                    // the two halves are mirrored before and after the doubling, so they are one step apart
                    if (wave == 4 && (place & 0x80) != 0) offset ^= 255;
                    offset = (offset + offset) & 255;
                    if (wave == 5 && (place & 0x80) != 0) offset ^= 255;
                    negative = wave == 4 && (place & 0x100) != 0;
                }

                sine = Sines[offset];
                break;
            case 6:
                sine = 0;
                negative = (place & 0x200) != 0;
                break;
            case 7:
                sine = place & 0x1FF;
                if ((place & 0x200) != 0)
                {
                    sine ^= 0x1FF;
                    negative = true;
                }

                sine <<= 3;
                break;
            default:
                if ((place & 0x100) != 0) offset ^= 255;
                sine = Sines[offset];
                negative = (place & 0x200) != 0;
                break;
        }

        int mix = Math.Min(sine + loud, 0x1FFF);
        int value = ((Powers[mix & 255] + 1024) >> (mix >> 8)) * 2;
        return negative ? ~value : value;
    }

    internal const int Words = Registers + Operators * Fields + Globals + Channels * 4;

    public static partial int StateWords => Words;

    public partial void Save(Span<long> words)
    {
        int at = 0;
        for (int i = 0; i < Registers; i++) words[at++] = registers[i];
        for (int op = 0; op < Operators; op++)
        {
            words[at++] = phase[op];
            words[at++] = level[op];
            words[at++] = stage[op];
            words[at++] = out0[op];
            words[at++] = out1[op];
            words[at++] = key[op];
        }

        words[at++] = clock;
        words[at++] = tremoloClock;
        words[at++] = tremolo;
        words[at++] = vibratoTick;
        words[at++] = vibratoClock;
        words[at++] = saved;
        words[at++] = lastLeft;
        words[at++] = lastRight;
        words[at++] = nowLeft;
        words[at++] = nowRight;
        for (int c = 0; c < Channels * 2; c++)
        {
            words[at++] = lastOf[c];
            words[at++] = nowOf[c];
        }
    }

    private static bool Within(long value, long low, long high) => value >= low && value <= high;

    private bool Fits(ReadOnlySpan<long> words)
    {
        if (words.Length != StateWords) return false;
        int at = 0;
        for (int i = 0; i < Registers; i++)
        {
            if (!Within(words[at++], 0, 255)) return false;
        }

        for (int op = 0; op < Operators; op++)
        {
            bool good = Within(words[at], 0, 0xFFFFF) && Within(words[at + 1], 0, LevelOff) && Within(words[at + 2], Off, Releases)
                && Within(words[at + 3], -32768, 32767) && Within(words[at + 4], -32768, 32767) && Within(words[at + 5], 0, 1);
            if (!good) return false;
            at += Fields;
        }

        for (int c = 0; c < Channels * 4; c++)
        {
            if (!Within(words[at + Globals + c], -65536, 65535)) return false;
        }

        return Within(words[at], 0, 0xFFFF) && Within(words[at + 1], 0, 13439) && Within(words[at + 2], 0, 26) && Within(words[at + 3], 0, 1023)
            && Within(words[at + 4], 0, 7) && Within(words[at + 5], 0, rate + NativeRate) && Within(words[at + 6], -32768, 32767)
            && Within(words[at + 7], -32768, 32767) && Within(words[at + 8], -32768, 32767) && Within(words[at + 9], -32768, 32767);
    }

    public partial bool Restore(ReadOnlySpan<long> words)
    {
        if (!Fits(words)) return false;
        int at = 0;
        for (int i = 0; i < Registers; i++) registers[i] = (byte)words[at++];
        for (int op = 0; op < Operators; op++)
        {
            phase[op] = (int)words[at++];
            level[op] = (int)words[at++];
            stage[op] = (int)words[at++];
            out0[op] = (int)words[at++];
            out1[op] = (int)words[at++];
            key[op] = (int)words[at++];
        }

        clock = (int)words[at++];
        tremoloClock = (int)words[at++];
        tremolo = (int)words[at++];
        vibratoTick = (int)words[at++];
        vibratoClock = (int)words[at++];
        saved = (int)words[at++];
        lastLeft = (int)words[at++];
        lastRight = (int)words[at++];
        nowLeft = (int)words[at++];
        nowRight = (int)words[at++];
        for (int c = 0; c < Channels * 2; c++)
        {
            lastOf[c] = (int)words[at++];
            nowOf[c] = (int)words[at++];
        }

        WorkOutAll();
        return true;
    }
}
