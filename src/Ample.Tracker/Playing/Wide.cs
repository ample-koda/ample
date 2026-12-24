namespace Ample.Tracker.Playing;

/// <summary>Whole numbers of 128 bits, positive, in eight numbers of 16 bits, the lowest first, inside a list. Allocates nothing.</summary>
internal static class Wide
{
    /// <summary>How many places of the list a number takes.</summary>
    internal const int Size = 8;

    /// <summary>Puts a number below 2^53 in its place.</summary>
    internal static void Set(int[] a, int at, long value)
    {
        long rest = value;
        for (int i = 0; i < Size; i++)
        {
            a[at + i] = (int)(rest % 65536);
            rest /= 65536;
        }
    }

    /// <summary>Copies a number.</summary>
    internal static void Copy(int[] a, int from, int[] b, int to)
    {
        for (int i = 0; i < Size; i++) b[to + i] = a[from + i];
    }

    /// <summary>a = a x value, with a value below 2^36.</summary>
    internal static void Multiply(int[] a, int at, long value)
    {
        long carry = 0;
        for (int i = 0; i < Size; i++)
        {
            long product = a[at + i] * value + carry;
            a[at + i] = (int)(product % 65536);
            carry = product / 65536;
        }
    }

    /// <summary>a = a + b.</summary>
    internal static void Add(int[] a, int at, int[] b, int from)
    {
        int carry = 0;
        for (int i = 0; i < Size; i++)
        {
            int sum = a[at + i] + b[from + i] + carry;
            a[at + i] = sum & 65535;
            carry = sum >> 16;
        }
    }

    /// <summary>a = a - b, where b is not larger.</summary>
    internal static void Subtract(int[] a, int at, int[] b, int from)
    {
        int borrow = 0;
        for (int i = 0; i < Size; i++)
        {
            int left = a[at + i] - b[from + i] - borrow;
            borrow = left < 0 ? 1 : 0;
            a[at + i] = left + borrow * 65536;
        }
    }

    /// <summary>-1, 0 or 1.</summary>
    internal static int Compare(int[] a, int at, int[] b, int from)
    {
        for (int i = Size - 1; i >= 0; i--)
        {
            int left = a[at + i] - b[from + i];
            if (left != 0) return left < 0 ? -1 : 1;
        }

        return 0;
    }

    /// <summary>a = 2 a + bit.</summary>
    internal static void Double(int[] a, int at, int bit)
    {
        int carry = bit;
        for (int i = 0; i < Size; i++)
        {
            int sum = a[at + i] * 2 + carry;
            a[at + i] = sum & 65535;
            carry = sum >> 16;
        }
    }

    /// <summary>One bit of a number.</summary>
    internal static int Bit(int[] a, int at, int bit) => (a[at + (bit >> 4)] >> (bit & 15)) & 1;
}
