namespace Ample.Tracker.Formats;

/// <summary>What AMPLE writes in the bytes that a format keeps free for the program that made a file: that it was AMPLE, and by which
/// program's rules the module has to be played.</summary>
internal static class WriterMark
{
    /// <summary>The start of the 8 reserved bytes of an S3M.</summary>
    internal const string S3m = "AMPLE";

    /// <summary>The start of the 4 reserved bytes of an IT or MPTM.</summary>
    internal const string It = "AMP";

    /// <summary>The version of OpenMPT that the list behind a file names: no song of ours has to be put right for an older one. No OpenMPT
    /// has this number, so that a reader of ours knows it.</summary>
    internal const int Version = 0x013210FF;

    private static readonly string[] S3mProfiles = ["scream-tracker-3-sb", "scream-tracker-3-gus", "s3m-openmpt"];
    private static readonly string[] ItProfiles = ["impulse-tracker-2.14", "schism", "it-openmpt", "openmpt", "openmpt-legacy"];

    /// <summary>The profile that an S3M of AMPLE names, or nothing.</summary>
    internal static string S3mProfile(Bytes b)
    {
        int n = b.U8(0x36 + 5) - '1';
        return b.Is(0x36, S3m) && n >= 0 && n < S3mProfiles.Length ? S3mProfiles[n] : "";
    }

    /// <summary>The profile that an IT or MPTM of AMPLE names, or nothing.</summary>
    internal static string ItProfile(Bytes b)
    {
        int n = b.U8(0x3C + 3) - '1';
        return b.Is(0x3C, It) && n >= 0 && n < ItProfiles.Length ? ItProfiles[n] : "";
    }

    // The field for the program has 20 bytes: too few for the whole name of this profile.
    private const string ShortFt2 = "fasttracker-2";

    /// <summary>The profile in the name of the program that made an XM, or nothing.</summary>
    internal static string XmProfile(string maker)
    {
        if (!maker.StartsWith("AMPLE ", StringComparison.Ordinal)) return "";
        string name = maker.Substring(6);
        if (name == ShortFt2) name = "fasttracker-2.09";
        return Profiles.Of(name) is not null && Profiles.FormatOf(name) == TrackerFormat.Xm ? name : "";
    }

    /// <summary>Whether a reader would not find the profile without the mark: the others need the free bytes for what stood there.</summary>
    internal static bool IsNeeded(TrackerProfile profile) => profile.Format switch
    {
        TrackerFormat.S3m => profile.Name != S3mProfiles[0],
        TrackerFormat.It => profile.Name != ItProfiles[0],
        _ => profile.Name != "openmpt",
    };

    /// <summary>What stood in the free bytes of the file that a module came from, or null when they are for the mark.</summary>
    internal static TrackerExtra? Kept(TrackerModule m)
    {
        foreach (TrackerExtra e in m.Extras)
        {
            if (e.Place == ExtraPlace.Reserved) return e;
        }

        return null;
    }

    /// <summary>The number of a profile in the mark, as a digit; 1 when the format has no such profile.</summary>
    internal static int Digit(string profile)
    {
        int n = Math.Max(Array.IndexOf(S3mProfiles, profile), Array.IndexOf(ItProfiles, profile));
        return '1' + Math.Max(n, 0);
    }

    /// <summary>The name of the program in an XM: FastTracker's own for a module with its rules, because other players look for that. A file
    /// with what FastTracker cannot have gets our name: under its own, a reader takes such a file for one of ModPlug Tracker.</summary>
    internal static string XmMaker(TrackerProfile profile, bool extended) =>
        profile.Name != "fasttracker-2.09" ? "AMPLE " + profile.Name : extended || profile.ExtendedFilterRange ? "AMPLE " + ShortFt2 : "FastTracker v2.00";
}
