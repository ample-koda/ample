// After OpenMPT soundlib/Load_mod.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Formats;

/// <summary>What the head of a MOD file says: its channels, its samples and the program that made it.</summary>
internal sealed class ModHeader
{
    private ModHeader(int samples, int channels, string dialect, string profile, string madeWith)
    {
        Samples = samples;
        Channels = channels;
        Dialect = dialect;
        Profile = profile;
        MadeWith = madeWith;
    }

    /// <summary>31, or 15 for the oldest files.</summary>
    internal int Samples { get; }

    /// <summary>The channels of the song.</summary>
    internal int Channels { get; private set; }

    /// <summary>The program or family.</summary>
    internal string Dialect { get; private set; }

    /// <summary>The profile that plays it.</summary>
    internal string Profile { get; }

    /// <summary>The program, for people.</summary>
    internal string MadeWith { get; private set; }

    /// <summary>Whether the mark leaves no doubt.</summary>
    internal bool Certain { get; private set; } = true;

    /// <summary>Whether a pattern of 8 channels is stored as two patterns of 4.</summary>
    internal bool Halves { get; private set; }

    /// <summary>Where the patterns start.</summary>
    internal long PatternsAt { get; private set; } = 1084;

    /// <summary>The mark in the file, or nothing for the oldest files.</summary>
    internal string Mark { get; private set; } = "";

    /// <summary>The bytes of the file, in the order that they should have.</summary>
    internal Bytes File { get; private set; } = new Bytes([], 0);

    /// <summary>The program of a file with 15 samples.</summary>
    internal OldSoundTracker? Program { get; private set; }

    /// <summary>Whether the samples are stored as steps.</summary>
    internal bool Steps => Mark.Length > 0 && Mark[1] == '\0';

    /// <summary>Where the song length stands; the restart byte and the 128 orders follow.</summary>
    internal long SongAt => Samples == 31 ? 950 : 470;

    /// <summary>Reads the head; null when this is no MOD.</summary>
    internal static ModHeader? Of(Bytes b)
    {
        if (b.Length >= 1084)
        {
            string mark = b.Ascii(1080, 4);
            Bytes file = mark == ".M.K" ? Straight(b) : b;
            ModHeader? marked = Marked(file, mark);
            if (marked is not null && Wrong(file) <= (mark[1] == '\0' ? 1 : 40))
            {
                marked.Mark = mark;
                marked.File = file;
                return marked;
            }
        }

        return Old(b);
    }

    private static int Digit(char c) => c >= '0' && c <= '9' ? c - '0' : -1;

    private static ModHeader? Marked(Bytes b, string mark)
    {
        if (mark is "M.K." or "M!K!" or "PATT" or "NSMS" or "LARD" or ".M.K")
        {
            ModHeader header = new ModHeader(31, 4, "ProTracker", "protracker-2.3", mark == "M!K!" ? "ProTracker 2.3 or later" : "ProTracker");
            if (mark == "M.K." && IsGrave(b))
            {
                header.Channels = 8;
                header.Dialect = "Mod's Grave";
                header.MadeWith = "Mod's Grave";
            }
            else if (mark is not "M.K." and not "M!K!")
            {
                header.MadeWith = "a ProTracker relative";
            }

            return header;
        }

        if (mark is "M\0\0\0" or "8\0\0\0")
        {
            return new ModHeader(31, mark[0] == '8' ? 8 : 4, "Inconexia", "mod-pc", "the demo Inconexia") { Certain = false };
        }

        if (mark == "N.T.") return new ModHeader(31, 4, "NoiseTracker", "protracker-vblank", "NoiseTracker");
        if (mark is "M&K!" or "FEST") return new ModHeader(31, 4, "His Master's Noise", "protracker-vblank", "His Master's NoiseTracker");
        if (mark is "FLT4" or "EXO4") return new ModHeader(31, 4, "StarTrekker", "startrekker", "StarTrekker");
        if (mark is "FLT8" or "EXO8") return new ModHeader(31, 8, "StarTrekker", "startrekker", "StarTrekker") { Halves = true };
        if (mark is "OKTA" or "OCTA" or "CD81") return new ModHeader(31, 8, "Octalyser", "mod-pc", "Octalyser");
        if (mark == "WARD") return new ModHeader(31, 8, "FastTracker 2", "mod-pc", "a program for the PC") { Certain = false };
        if (mark == "CD61") return new ModHeader(31, 6, "Octalyser", "mod-pc", "Octalyser");
        int one = Digit(mark[0]), two = Digit(mark[1]), last = Digit(mark[3]);
        if (one > 0 && mark.EndsWith("CHN", StringComparison.Ordinal))
        {
            return new ModHeader(31, one, one % 2 == 1 ? "TakeTracker" : "FastTracker 2", "mod-pc", one % 2 == 1 ? "TakeTracker" : "FastTracker") { Certain = false };
        }

        if (one > 0 && two >= 0 && (mark.EndsWith("CH", StringComparison.Ordinal) || mark.EndsWith("CN", StringComparison.Ordinal)))
        {
            string name = mark[3] == 'N' ? "TakeTracker" : "FastTracker 2";
            return new ModHeader(31, one * 10 + two, name, "mod-pc", name) { Certain = false };
        }

        if (last > 0 && mark.StartsWith("TDZ", StringComparison.Ordinal)) return new ModHeader(31, last, "TakeTracker", "mod-pc", "TakeTracker");
        if (last is >= 4 and <= 8 && mark.StartsWith("FA0", StringComparison.Ordinal))
        {
            return new ModHeader(31, last, "Digital Tracker", "mod-pc", "Digital Tracker") { PatternsAt = 1088 };
        }

        return null;
    }

    // An M.K. file with 8 channels: made from a 669, which has no finetune and no volumes, and as long as eight channels need.
    private static bool IsGrave(Bytes b)
    {
        long samples = 0;
        for (int i = 0; i < 31; i++)
        {
            long at = 20 + i * 30;
            int words = b.U16Be(at + 22);
            if (b.U8(at + 24) != 0 || (words > 0 && b.U8(at + 25) != 64)) return false;
            samples += words * 2L;
        }

        int patterns = 0;
        for (int i = 0; i < 128; i++)
        {
            int order = b.U8(952 + i);
            if (order < 128) patterns = Math.Max(patterns, order + 1);
        }

        if (b.U8(951) != 0 || samples == 0 || 1084 + patterns * 2048L + samples != b.Length / 2 * 2) return false;
        return b.Length > Sniffer.Head || OldSoundTracker.Wrong(b, 1084 + patterns * 1024L, true) <= 16;
    }

    // What cannot be right in the heads of the samples.
    private static int Wrong(Bytes b)
    {
        int count = 0;
        for (int i = 0; i < 31; i++)
        {
            long at = 20 + i * 30;
            if (b.U8(at + 25) > 64) count++;
            if (b.U8(at + 24) > 15) count++;
            if (b.U16Be(at + 26) > b.U16Be(at + 22) * 2) count++;
        }

        return count;
    }

    // In one game the bytes of the head and of the first pattern stand the wrong way round, two by two.
    private static Bytes Straight(Bytes b)
    {
        byte[] data = b.Take(0, b.Length);
        for (int i = 0; i + 1 < Math.Min(data.Length, 1084 + 1024); i += 2)
        {
            if (i is 1080 or 1082) continue;
            (data[i], data[i + 1]) = (data[i + 1], data[i]);
        }

        return new Bytes(data, b.Length);
    }

    /// <summary>How many patterns of a file are read. An order behind the end of the song counts too, unless the file is too short for that
    /// and what stands there is no pattern.</summary>
    /// <param name="stored">The channels of one pattern in the file.</param>
    internal int Patterns(int stored)
    {
        int length = File.U8(SongAt), all = 0, used = 0, most = 0;
        if (length == 0 || length > 128) length = 128;
        long samples = 0;
        for (int i = 0; i < 128; i++)
        {
            int order = File.U8(SongAt + 2 + i);
            most = Math.Max(most, order + 1);
            if (order >= 128 || order < all) continue;
            all = order + 1;
            if (i < length) used = all;
        }

        for (int i = 0; i < Samples; i++)
        {
            int words = File.U16Be(20 + i * 30 + 22);
            if (words > 1) samples += words * 2L;
        }

        long size = 256L * stored, rest = File.Length / 2 * 2 - PatternsAt - samples, hidden = PatternsAt + used * size;
        if (all != used && (Samples == 15 || rest == used * size) && (hidden + 1024 > File.Length || OldSoundTracker.Wrong(File, hidden, true) > 64)) all = used;
        return most > all && rest == most * size ? most : all;
    }

    private static ModHeader? Old(Bytes b)
    {
        if (!OldSoundTracker.Is(b)) return null;
        ModHeader header = new ModHeader(15, 4, "SoundTracker", "soundtracker-15", "") { Certain = false, PatternsAt = 600, File = b };
        int patterns = header.Patterns(4), wrong = 0;
        long samples = 0;
        for (int i = 0; i < 15; i++) samples += b.U16Be(20 + i * 30 + 22) * 2L;
        long needed = patterns * 1024L + samples;
        if (600 + needed - Math.Min(needed, 65536) > b.Length) return null;
        for (int p = 0; p < patterns && 600 + p * 1024L + 1024 <= Math.Min(b.Length, Sniffer.Head); p++)
        {
            bool plays = false;
            for (int i = 0; i < Math.Min(b.U8(470), 128); i++) plays |= b.U8(472 + i) == p;
            if (plays) wrong += OldSoundTracker.Wrong(b, 600 + p * 1024L, false);
        }

        if (wrong > Math.Max(512, patterns * 128)) return null;
        header.Program = OldSoundTracker.Of(b, patterns);
        header.MadeWith = header.Program.Name;
        if (header.Program.IsUltimate) header.Dialect = "Ultimate SoundTracker";
        return header;
    }
}
