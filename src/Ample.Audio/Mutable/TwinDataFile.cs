using System.Reflection;

namespace Ample.Audio.Mutable;

/// <summary>
/// The data files built into this assembly that a browser twin needs (the Plaits tables of the macro block, the exciter samples of the modal block,
/// the waves of the mda-epiano and mda-piano blocks): GET /api/macro/tables, /api/modal/samples, /api/epiano/waves and /api/mda-piano/waves send them, and web/lib/twin-data.mjs checks
/// their size and SHA-256. The files are a fixed table here; no name or path from outside reaches this.
/// </summary>
public static class TwinDataFile
{
    /// <summary>The files a route can send.</summary>
    public enum Kind
    {
        /// <summary>PlaitsTables.bin (86,135 bytes) of the macro block.</summary>
        MacroTables,

        /// <summary>ModalSamples.bin (337,952 bytes) of the modal block.</summary>
        ModalSamples,

        /// <summary>MdaEPianoWaves.bin (844,836 bytes) of the mda-epiano block: the original's wave table, before the cross-fades of its loops.</summary>
        EPianoWaves,
        /// <summary>MdaPianoWaves.bin (1,172,698 bytes) of the mda-piano block.</summary>
        MdaPianoWaves,
    }

    /// <summary>The most bytes any of the files may have; the twin refuses more as well.</summary>
    public const int MaxBytes = 2 * 1024 * 1024;

    private static readonly Lazy<byte[]> MacroTables = new(() => Load("PlaitsTables.bin"));
    private static readonly Lazy<byte[]> ModalSamples = new(() => Load("ModalSamples.bin"));
    private static readonly Lazy<byte[]> EPianoWaves = new(() => Load("MdaEPianoWaves.bin"));
    private static readonly Lazy<byte[]> MdaPianoWaves = new(() => Load("MdaPianoWaves.bin"));

    /// <summary>The bytes of a file, read once.</summary>
    public static ReadOnlyMemory<byte> Bytes(Kind kind) => kind switch
    {
        Kind.MacroTables => MacroTables.Value,
        Kind.ModalSamples => ModalSamples.Value,
        Kind.EPianoWaves => EPianoWaves.Value,
        Kind.MdaPianoWaves => MdaPianoWaves.Value,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static byte[] Load(string resource)
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"{resource} is not in the assembly");
        if (stream.Length > MaxBytes) throw new InvalidDataException($"{resource} has {stream.Length} bytes (at most {MaxBytes})");
        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
}
