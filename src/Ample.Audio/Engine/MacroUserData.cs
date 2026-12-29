using Ample.Core.Abstractions;

namespace Ample.Audio.Engine;

/// <summary>
/// The user data of the macro block: a file of the project that takes the place of the data the module receives as audio and keeps in one 4096-byte
/// flash page. The path is resolved with <see cref="EngineFiles.Resolve"/> (inside the project, no link that leads out); the size is checked before
/// the read and the bytes that really arrive are counted.
/// </summary>
internal static class MacroUserData
{
    /// <summary>The size of the page.</summary>
    public const int PageSize = 4096;

    /// <summary>The size of a 32-voice bank as a system exclusive file: 6 header bytes, the page, a checksum and the end byte.</summary>
    public const int SyxSize = PageSize + 8;

    /// <summary>The kinds of data, by option name.</summary>
    internal enum Kind
    {
        /// <summary><c>wavetable-bank</c>: 64 wave numbers for the fourth bank, then up to 15 waves of 132 16-bit samples (integrated).</summary>
        WavetableBank,

        /// <summary><c>terrain</c>: 64 x 64 signed bytes.</summary>
        Terrain,

        /// <summary><c>six-op-bank</c>: 32 packed patches of 128 bytes, raw or as a 32-voice system exclusive file.</summary>
        SixOpBank,
    }

    /// <summary>The options that name a file.</summary>
    private static readonly string[] Options = ["wavetable-bank", "terrain", "six-op-bank"];

    /// <summary>The files the options of a macro block name, as the renderer reads the options.</summary>
    public static IEnumerable<string> Files(Ample.Language.BlockNode block) =>
        Options.Select(option => block.Parameters.LastOrDefault(p => p.Name == option)?.Value.Trim().Trim('"') ?? string.Empty).Where(v => v.Length > 0);

    /// <summary>Reads and checks the data an option names, or null when the option is empty.</summary>
    /// <exception cref="AmpleException">AMP5201-AMP5203 for the path, AMP5351 for a missing file or data of the wrong form.</exception>
    public static byte[]? Read(string? projectRoot, string blockName, string option, string value, Kind kind)
    {
        if (value.Length == 0) return null;
        if (projectRoot is null) throw new AmpleException("AMP5351", $"{blockName}: {option} {value} needs a project folder.");
        string full = EngineFiles.Resolve(projectRoot, value);
        FileInfo info = new(full);
        if (!info.Exists) throw new AmpleException("AMP5351", $"{blockName}: the file {value} of {option} is not there.");
        int max = kind == Kind.SixOpBank ? SyxSize : PageSize;
        if (info.Length > max) throw new AmpleException("AMP5351", $"{blockName}: {option} {value} is {info.Length} bytes; {Expected(kind)}.");
        byte[] data = ReadAtMost(full, max + 1);
        return Check(blockName, option, value, kind, data);
    }

    /// <summary>Checks the bytes of a file (a six-op system exclusive file becomes its 4096-byte page).</summary>
    internal static byte[] Check(string blockName, string option, string value, Kind kind, byte[] data)
    {
        if (kind == Kind.SixOpBank && data.Length == SyxSize) data = FromSyx(blockName, option, value, data);
        if (data.Length != PageSize) throw new AmpleException("AMP5351", $"{blockName}: {option} {value} is {data.Length} bytes; {Expected(kind)}.");
        if (kind == Kind.WavetableBank)
        {
            // 0-191 are the built-in waves, 192-206 the 15 waves of the file; the module reads a higher number past the end of its page
            for (int i = 0; i < 64; i++)
            {
                if (data[i] > 206) throw new AmpleException("AMP5351", $"{blockName}: {option} {value}: wave number {data[i]} at byte {i} is above 206.");
            }
        }

        return data;
    }

    /// <summary>The page as the module keeps it: its last two bytes hold the mark 'U' and the slot (space + engine number).</summary>
    public static byte[] AsStored(byte[] data, int slot)
    {
        byte[] page = (byte[])data.Clone();
        page[PageSize - 2] = (byte)'U';
        page[PageSize - 1] = (byte)(' ' + slot);
        return page;
    }

    private static string Expected(Kind kind) => kind switch
    {
        Kind.WavetableBank => "a wavetable bank is 4096 bytes",
        Kind.Terrain => "a terrain is 4096 bytes (64 x 64)",
        _ => "a six-op bank is 4096 bytes (32 packed patches) or a 4104-byte 32-voice .syx",
    };

    // F0 43 0n 09 20 00, the 4096 bytes, a checksum (the 7-bit two's complement of their sum), F7
    private static byte[] FromSyx(string blockName, string option, string value, byte[] data)
    {
        bool header = data[0] == 0xF0 && data[1] == 0x43 && (data[2] & 0xF0) == 0x00 && data[3] == 0x09 && data[4] == 0x20 && data[5] == 0x00;
        if (!header || data[SyxSize - 1] != 0xF7) throw new AmpleException("AMP5351", $"{blockName}: {option} {value} is not a 32-voice bank (.syx header).");
        int sum = 0;
        for (int i = 6; i < 6 + PageSize; i++) sum += data[i];
        if (((-sum) & 0x7F) != data[6 + PageSize]) throw new AmpleException("AMP5351", $"{blockName}: {option} {value}: the checksum of the bank does not match.");
        return data[6..(6 + PageSize)];
    }

    private static byte[] ReadAtMost(string full, int limit)
    {
        using FileStream input = File.OpenRead(full);
        byte[] buffer = new byte[limit];
        int total = 0;
        while (total < limit)
        {
            int read = input.Read(buffer, total, limit - total);
            if (read == 0) break;
            total += read;
        }

        return buffer[..total];
    }
}
