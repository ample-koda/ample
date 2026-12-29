using System.Buffers.Binary;
using System.Text;
using Ample.Audio.Instruments;
using Ample.Core.Abstractions;

namespace Ample.Core.Tests.Instruments;

/// <summary>
/// The zones of a SoundFont name where their generators and modulators start, and these numbers only go up. A table whose numbers go up and down gives
/// every zone the same thousands of records: a small file then asks for gigabytes (issue 3275, finding 228).
/// </summary>
[Trait("Category", "Instruments")]
public sealed class Sf2BagOrderTests
{
    private const int Zones = 400, Mods = 2000;

    // The font of the other tests with another table: instruments (i) or presets (p) with 400 zones that name record 0 and record 2000 in turn.
    private static byte[] UpAndDown(char kind, int column)
    {
        byte[] font = Sf2Fixture.Tiny();
        byte[] bag = new byte[(Zones + 1) * 4];
        for (int z = 0; z <= Zones; z++) BinaryPrimitives.WriteUInt16LittleEndian(bag.AsSpan((z * 4) + column), (ushort)(z % 2 == 0 ? 0 : Mods));
        font = With(font, $"{kind}bag", bag);
        font = With(font, $"{kind}mod", new byte[(Mods + 1) * 10]);
        font = With(font, $"{kind}gen", new byte[(Mods + 1) * 4]);
        (string heads, int size, int at) = kind == 'i' ? ("inst", 22, 20) : ("phdr", 38, 24);
        byte[] head = Table(font, heads).ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(size + at), Zones);
        return With(font, heads, head);
    }

    private static int Find(byte[] font, string id) => font.AsSpan().IndexOf(Encoding.ASCII.GetBytes(id));

    private static ReadOnlySpan<byte> Table(byte[] font, string id)
    {
        int at = Find(font, id);
        return font.AsSpan(at + 8, BinaryPrimitives.ReadInt32LittleEndian(font.AsSpan(at + 4)));
    }

    // The same font with another table; the sizes of the list and the file follow.
    private static byte[] With(byte[] font, string id, byte[] data)
    {
        int at = Find(font, id), old = Table(font, id).Length, list = Find(font, "pdta") - 8;
        byte[] made = [.. font[..(at + 8)], .. data, .. font[(at + 8 + old)..]];
        BinaryPrimitives.WriteInt32LittleEndian(made.AsSpan(at + 4), data.Length);
        foreach (int size in new[] { 4, list + 4 }) BinaryPrimitives.WriteInt32LittleEndian(made.AsSpan(size), BinaryPrimitives.ReadInt32LittleEndian(made.AsSpan(size)) + data.Length - old);
        return made;
    }

    [Theory]
    [InlineData('i', 0, "generator index not ascending")]
    [InlineData('p', 0, "generator index not ascending")]
    [InlineData('i', 2, "modulator index not ascending")]
    [InlineData('p', 2, "modulator index not ascending")]
    public void A_table_whose_numbers_go_up_and_down_is_refused_before_it_is_read(char kind, int column, string says)
    {
        byte[] font = UpAndDown(kind, column);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Sf2FormatException wrong = Assert.Throws<Sf2FormatException>(() => Sf2Reader.Read(font));
        long took = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Contains(says, wrong.Message, StringComparison.Ordinal);
        Assert.InRange(took, 0, 4 << 20);
    }

    [Theory]
    [InlineData('i', 0)]
    [InlineData('p', 0)]
    [InlineData('i', 2)]
    [InlineData('p', 2)]
    public void No_smaller_font_is_made_of_a_table_whose_numbers_go_up_and_down(char kind, int column)
    {
        string folder = Directory.CreateTempSubdirectory("ample-sf2-order-").FullName;
        try
        {
            string from = Path.Combine(folder, "from.sf2"), to = Path.Combine(folder, "to.sf2");
            File.WriteAllBytes(from, UpAndDown(kind, column));
            AmpleException wrong = Assert.Throws<AmpleException>(() => Sf2Subset.Write(from, [(0, 5)], to, "test"));
            Assert.Equal("AMP5311", wrong.DiagnosticCode);
            Assert.False(File.Exists(to));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Theory]
    [InlineData("web/remix/assets/piano-sf2/piano.sf2")]
    [InlineData("spec-tests/sf2-twin/fonts/plain.sf2")]
    [InlineData("spec-tests/sf2-twin/fonts/rich.sf2")]
    [InlineData("spec-tests/sf2-twin/fonts/rich24.sf2")]
    public void The_fonts_of_the_repository_still_open_and_give_a_smaller_one(string name)
    {
        string font = Path.Combine(Ample.Testing.RepoRoot.Folder, name), to = Path.Combine(Path.GetTempPath(), $"ample-{Guid.NewGuid():N}.sf2");
        Sf2Bank bank = Sf2Reader.Read(font);
        Sf2Preset first = bank.Presets[0];
        try
        {
            Sf2Subset.Write(font, [(first.Bank, first.Program)], to, "test");
            Assert.Equal(first.Zones.Count, Sf2Reader.Read(to).Presets[0].Zones.Count);
        }
        finally
        {
            File.Delete(to);
        }
    }
}
