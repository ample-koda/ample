// After OpenMPT soundlib/Fastmix.cpp and MixerLoops.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Playing;

/// <summary>What voices leave behind that ended away from silence: their last value, which loses 1/256 in every frame, so that the end is no click
/// (nROfs and nLOfs, CSoundFile::MixChannel and EndChannelOfs of OpenMPT). They stand in the order in which they began, and at one frame in that of the
/// voices, so the length of the pieces changes nothing.</summary>
internal sealed class Rests
{
    /// <summary>The most that sound at once; one more takes the place of the oldest.</summary>
    internal const int Most = 256;

    /// <summary>What is left after each frame.</summary>
    internal const double Keep = 255.0 / 256;

    /// <summary>Below this it is over.</summary>
    internal const double Least = 1.0 / 1048576;

    /// <summary>How many there are.</summary>
    internal int Count;

    /// <summary>The first frame of each, its voice, its channel from 1 (0 is a note from outside, -1 one for the ear), its sound and its plugin slot.</summary>
    internal readonly long[] Frame = new long[Most];
    internal readonly int[] Voice = new int[Most];
    internal readonly int[] Channel = new int[Most];
    internal readonly int[] Sound = new int[Most];
    internal readonly int[] Effect = new int[Most];

    /// <summary>The value now; 0 on both sides is one that is over.</summary>
    internal readonly double[] Left = new double[Most];
    internal readonly double[] Right = new double[Most];

    /// <summary>Puts one in its place.</summary>
    internal void Add(long frame, int voice, int channel, int sound, int effect, double left, double right)
    {
        if (Count == Most)
        {
            Left[0] = 0;
            Right[0] = 0;
            Sweep();
        }

        int at = Count++;
        for (; at > 0 && (Frame[at - 1] > frame || (Frame[at - 1] == frame && Voice[at - 1] > voice)); at--) Copy(at - 1, at);
        Frame[at] = frame;
        Voice[at] = voice;
        Channel[at] = channel;
        Sound[at] = sound;
        Effect[at] = effect;
        Left[at] = left;
        Right[at] = right;
    }

    /// <summary>Takes away those that are over.</summary>
    internal void Sweep()
    {
        int kept = 0;
        for (int i = 0; i < Count; i++)
        {
            if (Left[i] == 0 && Right[i] == 0) continue;
            if (kept < i) Copy(i, kept);
            kept++;
        }

        Count = kept;
    }

    private void Copy(int from, int to)
    {
        Frame[to] = Frame[from];
        Voice[to] = Voice[from];
        Channel[to] = Channel[from];
        Sound[to] = Sound[from];
        Effect[to] = Effect[from];
        Left[to] = Left[from];
        Right[to] = Right[from];
    }

    /// <summary>Writes them, without those of notes for the ear.</summary>
    internal void Save(StateWriter to)
    {
        int count = 0;
        for (int i = 0; i < Count; i++) count += Channel[i] >= 0 ? 1 : 0;
        to.Put(count);
        for (int i = 0; i < Count; i++)
        {
            if (Channel[i] < 0) continue;
            to.Put(Frame[i]);
            to.Put(Voice[i]);
            to.Put(Channel[i]);
            to.Put(Sound[i]);
            to.Put(Effect[i]);
            to.PutDouble(Left[i]);
            to.PutDouble(Right[i]);
        }
    }

    /// <summary>Reads them into a list that is empty.</summary>
    internal void Load(StateReader from, long now, int voices, int channels)
    {
        int count = from.TakeInt(0, Most);
        for (int i = 0; i < count && from.Good; i++)
        {
            Frame[i] = from.Take(0, now);
            Voice[i] = from.TakeInt(0, voices - 1);
            Channel[i] = from.TakeInt(0, channels);
            Sound[i] = from.TakeInt(0, 255);
            Effect[i] = from.TakeInt(0, 255);
            Left[i] = from.TakeDouble();
            Right[i] = from.TakeDouble();
            Count = i + 1;
        }
    }
}
