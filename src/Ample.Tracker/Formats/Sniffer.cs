// After OpenMPT soundlib/Load_mod.cpp and the other loaders (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Formats;

/// <summary>Finds out which of the five formats a file is, and by which program.</summary>
internal static class Sniffer
{
    /// <summary>How much of a file Look needs.</summary>
    internal const int Head = 1 << 20;

    /// <summary>What a file is; null when it is none of the five.</summary>
    internal static TrackerSniff? Look(Bytes b)
    {
        if (b.Is(0, "Extended Module: ")) return Xm(b);
        if (b.Is(0, "IMPM") || b.Is(0, "tpm.")) return It(b);
        if (b.Is(44, "SCRM") && b.U8(29) == 16) return S3m(b);
        ModHeader? mod = ModHeader.Of(b);
        if (mod is null) return null;
        return new TrackerSniff(TrackerFormat.Mod, mod.Dialect, mod.Profile, mod.MadeWith, mod.Certain, TextCodec.Field(mod.File, 0, 20, CodePage.Latin1));
    }

    /// <summary>What a file that is none of the five looks like, for the message.</summary>
    internal static string Lookalike(Bytes b)
    {
        if (b.Length == 0) return "it is empty";
        if (b.Is(0, "MThd")) return "it is a MIDI file";
        if (b.Is(0, "RIFF") && b.Is(8, "sfbk")) return "it is a SoundFont";
        if (b.Is(0, "RIFF")) return $"it is a RIFF file of the kind {b.Ascii(8, 4).Trim()}";
        if (b.Is(0, "if") && b.U8(2) < 129 && b.U8(3) < 129) return "it looks like a 669 module";
        if (b.Is(0, "MTM")) return "it is a MultiTracker module (MTM)";
        if (b.Is(20, "!Scream!") || b.Is(20, "BMOD2STM") || b.Is(20, "WUZAMOD!")) return "it is a ScreamTracker 2 module (STM)";
        if (b.Is(0, "OKTASONG")) return "it is an Oktalyzer module (OKT)";
        if (b.Is(0, "MMD")) return "it is an OctaMED module (MED)";
        if (b.Is(0, "FAR\u00FE")) return "it is a Farandole module (FAR)";
        if (b.Is(0, "MAS_UTrack_V")) return "it is an UltraTracker module (ULT)";
        if (b.Is(44, "PTMF")) return "it is a PolyTracker module (PTM)";
        if (b.Is(0, "DBM0")) return "it is a DigiBooster Pro module (DBM)";
        if (b.Is(0, "IMPS") || b.Is(0, "IMPI")) return "it is an Impulse Tracker sample or instrument, not a song";
        if (b.Is(0, "Extended Instrument: ")) return "it is a FastTracker 2 instrument, not a song";
        if (b.Is(0, "PK\u0003\u0004")) return "it is a zip file: unpack it first";
        if (b.Is(0, "PP20")) return "it is packed with PowerPacker: unpack it first";
        if (b.Is(0, "ziRCONia")) return "it is packed with MMCMP: unpack it first";
        if (b.Is(0, "OggS")) return "it is an Ogg file";
        return "it has none of their marks";
    }

    private static TrackerSniff Xm(Bytes b)
    {
        string maker = TextCodec.Field(b, 38, 20, CodePage.Windows);
        string dialect = "FastTracker 2", profile = "fasttracker-2.09";
        bool certain = true;
        string own = WriterMark.XmProfile(maker);
        if (own.Length > 0)
        {
            dialect = "AMPLE";
            profile = own;
        }
        else if (maker.StartsWith("OpenMPT ", StringComparison.Ordinal))
        {
            dialect = "OpenMPT";
            profile = "xm-openmpt";
        }
        else if (maker.StartsWith("MilkyTracker", StringComparison.Ordinal))
        {
            dialect = "MilkyTracker";
            profile = "milkytracker";
        }
        else if (maker == "FastTracker v 2.00")
        {
            dialect = "ModPlug Tracker or PlayerPRO";
            profile = "xm-openmpt";
            certain = false;
        }
        else if (maker.StartsWith("*Converted", StringComparison.Ordinal))
        {
            dialect = "Digitrakker converter";
        }
        else if (maker.StartsWith("DigiTrakker", StringComparison.Ordinal) || maker.StartsWith("DIGITrakker", StringComparison.Ordinal))
        {
            dialect = "DigiTrakker";
        }
        else if (maker.StartsWith("Skale Tracker", StringComparison.Ordinal) || maker.StartsWith("Sk@le", StringComparison.Ordinal))
        {
            dialect = "Skale Tracker";
        }
        else if (maker.StartsWith("MadTracker 2", StringComparison.Ordinal))
        {
            dialect = "MadTracker 2";
        }
        else if (maker.StartsWith("Fasttracker II clone", StringComparison.Ordinal))
        {
            dialect = "FastTracker 2 clone";
        }
        else if (maker != "FastTracker v2.00")
        {
            dialect = maker.Length == 0 ? "unnamed XM writer" : maker;
            certain = false;
        }

        string made = maker == "FastTracker v 2.00" || maker.Length == 0 ? dialect : maker == "FastTracker v2.00" ? "FastTracker 2" : maker;
        return new TrackerSniff(TrackerFormat.Xm, dialect, profile, made, certain, TextCodec.Field(b, 17, 20, CodePage.Windows));
    }

    private static TrackerSniff It(Bytes b)
    {
        int made = b.U16(0x28), needs = b.U16(0x2A), kind = made >> 12;
        bool mptm = b.Is(0, "tpm.") || (made >= 0x0889 && made <= 0x08FF);
        int version = OldOpenMpt.OfIt(b);
        string title = TextCodec.Field(b, 4, 26, mptm || version != 0 ? CodePage.Windows : CodePage.Dos);
        string own = WriterMark.ItProfile(b);
        if (own.Length > 0 && mptm == (Profiles.FormatOf(own) == TrackerFormat.Mptm))
            return new TrackerSniff(Profiles.FormatOf(own), "AMPLE", own, "AMPLE", true, TextCodec.Field(b, 4, 26, mptm || own == "it-openmpt" ? CodePage.Windows : CodePage.Dos));
        if (mptm) return new TrackerSniff(TrackerFormat.Mptm, "OpenMPT", "openmpt", "OpenMPT", true, title);
        string dialect = "Impulse Tracker", profile = "impulse-tracker-2.14", program, other = kind == 0 ? ImpulseLike(b, made, needs) : "";
        bool certain = true;
        if (b.Is(0x3C, "CHBI"))
        {
            dialect = "ChibiTracker";
            program = "ChibiTracker";
        }
        else if (made == 0x0217 && needs == 0x0200)
        {
            dialect = "ModPlug Tracker";
            profile = "it-openmpt";
            program = "ModPlug Tracker or OpenMPT 1.17";
            certain = false;
        }
        else if (version != 0 && kind != 5)
        {
            dialect = version >= 0x01170000 ? "OpenMPT" : "ModPlug Tracker";
            profile = "it-openmpt";
            program = version == 0x01170000 ? "OpenMPT 1.17" : OldOpenMpt.NameOf(version);
        }
        else if (made == 0x7FFF && needs == 0x0215)
        {
            dialect = "munch.py";
            program = "munch.py";
        }
        else if (made is 0xDAEB or 0xD1CE or 0xEFFF)
        {
            dialect = made == 0xDAEB ? "spc2it" : made == 0xD1CE ? "itwriter" : "rosetracker";
            program = dialect;
        }
        else if (other.Length > 0)
        {
            dialect = other;
            program = other;
        }
        else if (kind == 0)
        {
            program = made > 0x0214 ? $"Impulse Tracker 2.14p{made - 0x0214}" : $"Impulse Tracker {Version(made)}";
        }
        else if (kind == 1)
        {
            dialect = "Schism Tracker";
            profile = "schism";
            program = made > 0x1050 ? $"Schism Tracker (build {made - 0x1050} days after 2009-10-31)" : $"Schism Tracker {Version(made & 0xFFF)}";
        }
        else if (kind == 4)
        {
            dialect = "pyIT";
            program = $"pyIT {Version(made & 0xFFF)}";
        }
        else if (kind == 5)
        {
            dialect = "OpenMPT";
            profile = "it-openmpt";
            program = $"OpenMPT {Version(made & 0xFFF)}";
        }
        else if (kind == 6)
        {
            dialect = "BeRoTracker";
            program = $"BeRoTracker {Version(made & 0xFFF)}";
        }
        else if (kind == 7)
        {
            dialect = "ITMCK";
            program = "ITMCK";
        }
        else
        {
            dialect = "unknown IT writer";
            program = $"a program with the number {Foundations.Num.ToHex(made, 4)}";
            certain = false;
        }

        return new TrackerSniff(TrackerFormat.It, dialect, profile, program, certain, title);
    }

    // The programs that call themselves Impulse Tracker and leave other marks; empty is Impulse Tracker itself.
    private static string ImpulseLike(Bytes b, int made, int needs)
    {
        int orders = b.U16(0x20), instruments = b.U16(0x22), samples = b.U16(0x24), patterns = b.U16(0x26), flags = b.U16(0x2C), special = b.U16(0x2E);
        bool plain = b.U8(0x35) == 0 && b.U32(0x3C) == 0, unlit = b.U16(0x1E) == 0;
        bool full = b.U8(0x30) == 128 && b.U8(0x34) == 128 && b.U16(0x36) == 0;
        if (!plain) return "";
        long pointers = 0xC0 + orders, after = pointers + (instruments + samples + patterns) * 4L;
        if (made == 0x0214 && needs == 0x0200 && flags == 9 && special == 0 && unlit && instruments == 0 && patterns + 1 == orders && full
            && b.U8(0x31) == 100 && b.U8(0x32) == 1 && b.U32(0x38) == 0) return "OpenSPC conversion";
        if (made == 0x0204 && needs == 0x0200 && special == 0 && (flags & ~8) == 0x15 && full && b.U8(0x31) == 48 && FromXm(b)) return "XM conversion";
        if (needs != 0x0214 || made is not (0x0214 or 0)) return "";
        long first = samples > 0 ? b.U32(pointers + instruments * 4L) : 0;
        if (made == 0x0214 && special <= 1 && (flags & 0x10C6) == 4 && first > 0 && b.Is(first + 4, "XXXXXXXX.YYY")) return "CheeseTracker";
        if (!unlit || (flags & 0xC0) != 0) return "";
        if (made == 0) return "UNMO3";

        // UNMO3 writes a history of edits with nothing in it; the others leave it out or fill it
        bool history = (special & 2) != 0 || special <= 1;
        return history && after + 2 <= first && b.U16(after) == 0 ? "UNMO3" : "";
    }

    // The converter of XM files leaves every channel in the middle or at rest, ends the name after 20 letters and writes unsigned samples.
    private static bool FromXm(Bytes b)
    {
        for (int i = 0; i < 64; i++)
        {
            if (b.U8(0x40 + i) is not (0x20 or 0xA0) || b.U8(0x80 + i) != 64) return false;
        }

        for (int i = 24; i < 30; i++)
        {
            if (b.U8(i) != 0) return false;
        }

        long pointers = 0xC0 + b.U16(0x20) + b.U16(0x22) * 4L;
        for (int i = 0; i < b.U16(0x24); i++)
        {
            long at = b.U32(pointers + i * 4L);
            if ((b.U8(at + 0x2E) & 1) == 0 && b.U32(at + 0x30) != 0) return true;
        }

        return false;
    }

    // The programs that call themselves ScreamTracker 3 and leave other marks; empty is Scream Tracker itself.
    private static string ScreamLike(Bytes b, int made, bool bare)
    {
        int flags = b.U16(0x26), volume = b.U8(0x30), master = b.U8(0x33), click = b.U8(0x34);
        bool pans = b.U8(0x35) == 0xFC, plain = made == 0x1320 && b.U16(0x3E) == 0 && click == 0 && !pans;
        if (b.Is(0x36, "SCLUB2.0")) return "Sound Club 2";
        if (plain && flags == 0) return volume == 64 && master == 48 ? "PlayerPRO" : "Velvet Studio";
        if (plain && flags == 8) return "Impulse Tracker before 1.03";
        if (!bare || made == 0x1300) return "";
        if (made == 0x1301 && click == 0)
        {
            int speed = b.U8(0x31), tempo = b.U8(0x32);
            if ((flags & ~0x50) == 0 && master >= 128 && pans) return "UNMO3";
            if (flags == 0 && volume == 48 && master == 176 && tempo == 150 && !pans) return "deMODifier";
            if (flags == 0 && volume == 64 && master % 128 == 48 && speed == 6 && tempo == 125 && !pans) return "Kosmic To-S3M";
        }

        return "a program that calls itself ScreamTracker";
    }

    private static TrackerSniff S3m(Bytes b)
    {
        int made = b.U16(0x28), kind = made >> 12, orders = b.U16(0x20), instruments = b.U16(0x22);
        string title = TextCodec.Stop(b, 0, 28, OldOpenMpt.OfS3m(b) != 0 ? CodePage.Windows : CodePage.Dos), version = Version(made & 0xFFF);
        string dialect = "unknown S3M writer", profile = "s3m-openmpt", program = $"a program with the number {Foundations.Num.ToHex(made, 4)}";
        bool certain = true;
        string own = WriterMark.S3mProfile(b);
        if (own.Length > 0) return new TrackerSniff(TrackerFormat.S3m, "AMPLE", own, "AMPLE", true, title);
        if (made == 0xCA00)
        {
            dialect = "Camoto";
            program = "Camoto";
        }
        else if (kind == 1)
        {
            if (OldOpenMpt.LikeModPlug(b))
            {
                bool modPlug = OldOpenMpt.OfS3m(b) != 0;
                dialect = modPlug ? "ModPlug Tracker" : "Schism Tracker";
                program = modPlug ? "ModPlug Tracker or OpenMPT 1.17" : "Schism Tracker";
                certain = false;
            }
            else
            {
                bool gus = false, sounds = false, addressed = false;
                for (int i = 0; i < instruments && i < 255; i++)
                {
                    long at = b.U16(0x60 + orders + i * 2) * 16L;
                    if (at <= 0 || b.U8(at) > 1) continue;
                    if (b.U32(at + 0x10) != 0) sounds = true;
                    if (b.U16(at + 0x28) > 0) addressed = true;
                    if (b.U16(at + 0x28) > 1) gus = true;
                }

                // Scream Tracker gives every sample an address in the memory of a Gravis card, or 1: without them another program wrote this
                string other = ScreamLike(b, made, sounds && !addressed);
                if (other.Length > 0) return new TrackerSniff(TrackerFormat.S3m, other, profile, other, certain, title);
                dialect = gus ? "ScreamTracker 3 with a Gravis card" : "ScreamTracker 3";
                profile = gus ? "scream-tracker-3-gus" : "scream-tracker-3-sb";
                program = $"ScreamTracker {version}";
            }
        }
        else if (kind == 2)
        {
            dialect = "Imago Orpheus";
            program = $"Imago Orpheus {version}";
        }
        else if (kind == 3)
        {
            dialect = "Impulse Tracker";
            program = $"Impulse Tracker {version}";
        }
        else if (kind == 4)
        {
            dialect = "Schism Tracker";
            program = "Schism Tracker";
        }
        else if (kind == 5)
        {
            string other = made >> 8 == 0x57 ? $"NESMusa {version}" : made == 0x5447 ? "Graoumf Tracker" : OldOpenMpt.IsLiquid(b) ? $"Liquid Tracker {version}" : "";
            dialect = other.Length > 0 ? other : "OpenMPT";
            program = other.Length > 0 ? other : $"OpenMPT {version}";
        }
        else if (kind == 6)
        {
            dialect = "BeRoTracker";
            program = $"BeRoTracker {version}";
        }
        else if (kind == 7)
        {
            dialect = "CreamTracker";
            program = "CreamTracker";
        }
        else
        {
            certain = false;
        }

        return new TrackerSniff(TrackerFormat.S3m, dialect, profile, program, certain, title);
    }

    private static string Version(int number) => $"{Foundations.Num.Text(number >> 8)}.{Foundations.Num.ToHex(number & 255, 2)}";
}
