using System.Buffers.Binary;
using System.Text;

namespace Ample.Plugins.Standard;

/// <summary>What the header of a Windows library says, read without loading it or running any of its code.</summary>
/// <param name="Bits">32 or 64, or 0 when it is another kind of machine.</param>
/// <param name="Machine">The machine type field.</param>
/// <param name="IsLibrary">Whether it is a library (the DLL flag).</param>
/// <param name="Exports">The names it exports.</param>
public sealed record PeFile(int Bits, ushort Machine, bool IsLibrary, IReadOnlyList<string> Exports)
{
    private const int MaxExports = 20000;

    /// <summary>Reads the header of a file.</summary>
    /// <param name="path">The file.</param>
    /// <returns>What it says, or null when it is not a portable executable.</returns>
    public static PeFile? Read(string path)
    {
        try
        {
            using FileStream stream = File.OpenRead(path);
            byte[] dos = new byte[64];
            if (stream.Read(dos, 0, 64) < 64 || dos[0] != 'M' || dos[1] != 'Z') return null;
            int pe = BinaryPrimitives.ReadInt32LittleEndian(dos.AsSpan(60));
            if (pe < 64 || pe > 4096) return null;
            stream.Position = pe;
            byte[] head = new byte[24];
            if (stream.Read(head, 0, 24) < 24 || head[0] != 'P' || head[1] != 'E' || head[2] != 0 || head[3] != 0) return null;
            ushort machine = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(4));
            int sections = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(6));
            int optionalSize = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(20));
            bool library = (BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(22)) & 0x2000) != 0;
            int bits = machine switch { 0x14c => 32, 0x8664 => 64, _ => 0 };
            if (optionalSize < 96 || sections is < 1 or > 96) return new PeFile(bits, machine, library, []);
            byte[] optional = new byte[optionalSize];
            if (stream.Read(optional, 0, optionalSize) < optionalSize) return new PeFile(bits, machine, library, []);
            bool plus = BinaryPrimitives.ReadUInt16LittleEndian(optional) == 0x20b;
            int directories = plus ? 112 : 96;
            if (optionalSize < directories + 8) return new PeFile(bits, machine, library, []);
            uint exportRva = BinaryPrimitives.ReadUInt32LittleEndian(optional.AsSpan(directories));
            byte[] table = new byte[sections * 40];
            if (stream.Read(table, 0, table.Length) < table.Length) return new PeFile(bits, machine, library, []);
            long Offset(uint rva)
            {
                for (int i = 0; i < sections; i++)
                {
                    uint virtualSize = BinaryPrimitives.ReadUInt32LittleEndian(table.AsSpan((i * 40) + 8));
                    uint address = BinaryPrimitives.ReadUInt32LittleEndian(table.AsSpan((i * 40) + 12));
                    uint rawSize = BinaryPrimitives.ReadUInt32LittleEndian(table.AsSpan((i * 40) + 16));
                    uint raw = BinaryPrimitives.ReadUInt32LittleEndian(table.AsSpan((i * 40) + 20));
                    if (rva >= address && rva < address + Math.Max(virtualSize, rawSize)) return raw + (rva - address);
                }

                return -1;
            }

            List<string> names = [];
            long exportAt = exportRva == 0 ? -1 : Offset(exportRva);
            if (exportAt > 0)
            {
                stream.Position = exportAt;
                byte[] directory = new byte[40];
                if (stream.Read(directory, 0, 40) == 40)
                {
                    uint count = Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(directory.AsSpan(24)), MaxExports);
                    long namesAt = Offset(BinaryPrimitives.ReadUInt32LittleEndian(directory.AsSpan(32)));
                    if (namesAt > 0)
                    {
                        byte[] pointers = new byte[count * 4];
                        stream.Position = namesAt;
                        if (stream.Read(pointers, 0, pointers.Length) == pointers.Length)
                        {
                            for (int i = 0; i < count; i++)
                            {
                                long nameAt = Offset(BinaryPrimitives.ReadUInt32LittleEndian(pointers.AsSpan(i * 4)));
                                if (nameAt <= 0) continue;
                                stream.Position = nameAt;
                                names.Add(ReadName(stream));
                            }
                        }
                    }
                }
            }

            return new PeFile(bits, machine, library, names);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static string ReadName(FileStream stream)
    {
        StringBuilder text = new();
        for (int i = 0; i < 256; i++)
        {
            int b = stream.ReadByte();
            if (b <= 0) break;
            text.Append((char)b);
        }

        return text.ToString();
    }
}
