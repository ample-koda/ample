namespace Ample.Tracker.Playing;

/// <summary>Writes the words of a state, or only counts them.</summary>
internal sealed class StateWriter
{
    /// <summary>The words; an empty list only counts.</summary>
    internal readonly long[] Words;

    /// <summary>How many were written.</summary>
    internal int Count;

    internal StateWriter(int size)
    {
        Words = new long[size];
    }

    internal void Put(long word)
    {
        if (Count < Words.Length) Words[Count] = word;
        Count++;
    }

    internal void PutDouble(double value)
    {
        Put(Bits.High(value));
        Put(Bits.Low(value));
    }

    internal void PutInts(int[] values)
    {
        for (int i = 0; i < values.Length; i++) Put(values[i]);
    }

    internal void PutDoubles(double[] values)
    {
        for (int i = 0; i < values.Length; i++) PutDouble(values[i]);
    }

    /// <summary>Numbers of 32 bits, one in a word.</summary>
    internal void PutFloats(float[] values)
    {
        for (int i = 0; i < values.Length; i++) Put(Bits.OfFloat(values[i]));
    }

    /// <summary>Bytes: how many, then six in a word.</summary>
    internal void PutBytes(byte[] bytes)
    {
        Put(bytes.Length);
        for (int i = 0; i < bytes.Length; i += 6)
        {
            long word = 0, weight = 1;
            for (int b = 0; b < 6; b++)
            {
                word += (i + b < bytes.Length ? bytes[i + b] : 0) * weight;
                weight *= 256;
            }

            Put(word);
        }
    }

    /// <summary>Leaves room for a part that writes itself.</summary>
    internal int Room(int size)
    {
        int at = Count;
        Count += size;
        return at;
    }
}

/// <summary>Reads the words of a state. A word that cannot be there makes the whole reading bad; what was read then does not matter.</summary>
internal sealed class StateReader
{
    /// <summary>False after the first word that is wrong.</summary>
    internal bool Good = true;

    /// <summary>The place of the next word.</summary>
    internal int At;

    internal readonly long[] Words;
    private readonly int end;

    internal StateReader(long[] words, int from, int end)
    {
        Words = words;
        At = from;
        this.end = end;
    }

    /// <summary>The next word, which lies between two numbers.</summary>
    internal long Take(long low, long high)
    {
        if (At >= end || Words[At] < low || Words[At] > high)
        {
            Good = false;
            At++;
            return low;
        }

        return Words[At++];
    }

    internal int TakeInt(int low, int high) => (int)Take(low, high);

    internal double TakeDouble()
    {
        long high = Take(0, 4294967295), low = Take(0, 4294967295);
        double value = Bits.Join(high, low);
        if (double.IsFinite(value)) return value;
        Good = false;
        return 0;
    }

    internal void TakeInts(int[] values)
    {
        for (int i = 0; i < values.Length; i++) values[i] = TakeInt(int.MinValue, int.MaxValue);
    }

    internal void TakeDoubles(double[] values)
    {
        for (int i = 0; i < values.Length; i++) values[i] = TakeDouble();
    }

    internal void TakeFloats(float[] values)
    {
        for (int i = 0; i < values.Length; i++) values[i] = Bits.ToFloat(Take(0, 4294967295));
    }

    internal byte[] TakeBytes()
    {
        int count = TakeInt(0, int.MaxValue);
        if (!Fits((count + 5L) / 6)) return [];
        byte[] bytes = new byte[count];
        for (int i = 0; i < count; i += 6)
        {
            long word = Take(0, 281474976710655);
            for (int b = 0; b < 6 && i + b < count; b++)
            {
                bytes[i + b] = (byte)(word % 256);
                word /= 256;
            }
        }

        return bytes;
    }

    /// <summary>Whether so many words are left; without them the reading is bad.</summary>
    internal bool Fits(long size)
    {
        if (Good && At + size <= end) return true;
        Good = false;
        return false;
    }

    /// <summary>True when everything was good and nothing is left.</summary>
    internal bool IsWhole => Good && At == end;
}
