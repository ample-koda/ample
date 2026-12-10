using Ample.Audio.Engine;
using Ample.Audio.Mutable.Plaits;
using Ample.Core.Abstractions;

namespace Ample.Audio.Tests;

/// <summary>The user data files of the macro block: the path rules of the project, the exact sizes, and what each file does to the sound.</summary>
public sealed class MacroUserDataTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "macro-ud-" + Guid.NewGuid().ToString("N"));
    private readonly string project;
    private readonly string outside;

    public MacroUserDataTests()
    {
        project = Path.Combine(root, "project");
        outside = Path.Combine(root, "outside");
        Directory.CreateDirectory(Path.Combine(project, "sub"));
        Directory.CreateDirectory(outside);
        File.WriteAllBytes(Path.Combine(outside, "outside.bin"), new byte[MacroUserData.PageSize]);
    }

    public void Dispose()
    {
        try
        {
            string link = Path.Combine(project, "linked");
            if (Directory.Exists(link)) Directory.Delete(link);   // the link itself, before the folder that holds it
            Directory.Delete(root, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private byte[]? Read(string value, MacroUserData.Kind kind = MacroUserData.Kind.Terrain) =>
        MacroUserData.Read(project, "m", "terrain", value, kind);

    private string Write(string name, byte[] data)
    {
        File.WriteAllBytes(Path.Combine(project, name), data);
        return name;
    }

    [Theory]
    [InlineData("../outside/outside.bin")]
    [InlineData("..\\outside\\outside.bin")]
    [InlineData("./../outside/outside.bin")]
    [InlineData("sub/../../outside/outside.bin")]
    [InlineData("SUB\\..\\..\\OUTSIDE\\OUTSIDE.BIN")]
    [InlineData("/outside/outside.bin")]
    [InlineData("\\outside\\outside.bin")]
    [InlineData("\\\\server\\share\\outside.bin")]
    [InlineData("C:outside.bin")]
    [InlineData("C:/outside/outside.bin")]
    [InlineData("%2e%2e/outside/outside.bin")]
    public void A_path_that_leaves_the_project_is_refused(string path)
    {
        Assert.ThrowsAny<AmpleException>(() => Read(path));
    }

    [Fact]
    public void An_absolute_path_to_a_real_file_is_refused()
    {
        Assert.ThrowsAny<AmpleException>(() => Read(Path.Combine(outside, "outside.bin")));
        Assert.ThrowsAny<AmpleException>(() => Read(Path.Combine(outside, "outside.bin").Replace('\\', '/')));
    }

    [Fact]
    public void A_link_in_the_project_that_leads_out_is_refused()
    {
        string link = Path.Combine(project, "linked");
        bool made = OperatingSystem.IsWindows() ? Ample.Audio.IO.Junction.TryCreate(link, outside) : TrySymlink(link, outside);
        Assert.True(made, "could not make the link");
        Assert.ThrowsAny<AmpleException>(() => Read("linked/outside.bin"));
        Assert.ThrowsAny<AmpleException>(() => Read("LINKED\\outside.bin"));
    }

    private static bool TrySymlink(string link, string target)
    {
        Directory.CreateSymbolicLink(link, target);
        return true;
    }

    [Fact]
    public void Only_the_exact_size_is_taken()
    {
        Assert.Null(Read(string.Empty));
        Assert.ThrowsAny<AmpleException>(() => Read("missing.bin"));
        Assert.ThrowsAny<AmpleException>(() => Read(Write("short.bin", new byte[4095])));
        Assert.ThrowsAny<AmpleException>(() => Read(Write("long.bin", new byte[4097])));
        Assert.ThrowsAny<AmpleException>(() => Read(Write("syx-size.bin", new byte[MacroUserData.SyxSize])));   // a terrain has no .syx form
        Assert.Equal(MacroUserData.PageSize, Read(Write("ok.bin", new byte[4096]))!.Length);
    }

    private static byte[] Syx(byte[] page)
    {
        byte[] syx = new byte[MacroUserData.SyxSize];
        byte[] header = [0xF0, 0x43, 0x00, 0x09, 0x20, 0x00];
        header.CopyTo(syx, 0);
        page.CopyTo(syx, 6);
        int sum = 0;
        foreach (byte b in page) sum += b;
        syx[6 + page.Length] = (byte)((-sum) & 0x7F);
        syx[^1] = 0xF7;
        return syx;
    }

    [Fact]
    public void A_six_op_bank_is_4096_bytes_or_a_checked_32_voice_syx()
    {
        byte[] page = PlaitsTables.FmPatches[1];
        Assert.Equal(page, MacroUserData.Read(project, "m", "six-op-bank", Write("raw.bin", page), MacroUserData.Kind.SixOpBank));
        Assert.Equal(page, MacroUserData.Read(project, "m", "six-op-bank", Write("bank.syx", Syx(page)), MacroUserData.Kind.SixOpBank));
        byte[] badSum = Syx(page);
        badSum[^2] ^= 1;
        Assert.ThrowsAny<AmpleException>(() => MacroUserData.Read(project, "m", "six-op-bank", Write("bad.syx", badSum), MacroUserData.Kind.SixOpBank));
        byte[] badHeader = Syx(page);
        badHeader[3] = 0x00;   // a single voice, not a bank
        Assert.ThrowsAny<AmpleException>(() => MacroUserData.Read(project, "m", "six-op-bank", Write("one.syx", badHeader), MacroUserData.Kind.SixOpBank));
    }

    [Fact]
    public void A_wavetable_bank_may_not_name_a_wave_past_its_page()
    {
        byte[] data = new byte[4096];
        data[10] = 206;
        Assert.NotNull(MacroUserData.Read(project, "m", "wavetable-bank", Write("ok.bin", data), MacroUserData.Kind.WavetableBank));
        data[10] = 207;
        Assert.ThrowsAny<AmpleException>(() => MacroUserData.Read(project, "m", "wavetable-bank", Write("bad.bin", data), MacroUserData.Kind.WavetableBank));
    }

    private static float[] Play(MacroRenderer.Knobs k, Func<int, byte[]?>? userData)
    {
        (float[] l, _) = MacroRenderer.RenderModule(k, [new MacroRenderer.Note(4800, 30000, 48.0f, 100)], 48000, 0, 48000, null, userData);
        return l;
    }

    [Fact]
    public void A_six_op_bank_takes_the_place_of_the_bank_of_the_chosen_engine()
    {
        MacroRenderer.Knobs one = MacroRenderer.Knobs.Default with { Engine = 2, Harmonics = 0.3f };
        float[] builtIn = Play(one, null);

        // the same bytes as a file: the same sound (the mark only covers the name of the last patch)
        Assert.Equal(builtIn, Play(one, MacroRenderer.UserData(one, null, null, PlaitsTables.FmPatches[0])));

        // the second bank as the file of six-op-1 plays as six-op-2
        float[] second = Play(one, MacroRenderer.UserData(one, null, null, PlaitsTables.FmPatches[1]));
        Assert.NotEqual(builtIn, second);
        Assert.Equal(Play(one with { Engine = 3 }, null), second);
    }

    [Fact]
    public void A_terrain_and_a_wavetable_bank_change_the_sound_of_their_engine_only()
    {
        byte[] terrain = new byte[4096];
        for (int i = 0; i < terrain.Length; i++) terrain[i] = (byte)(sbyte)(100 * Math.Sin(i * 0.37));
        MacroRenderer.Knobs wt = MacroRenderer.Knobs.Default with { Engine = 5, Harmonics = 1.0f };
        Assert.False(Play(wt, null).SequenceEqual(Play(wt, MacroRenderer.UserData(wt, null, terrain, null))), "terrain");
        MacroRenderer.Knobs other = MacroRenderer.Knobs.Default with { Engine = 8 };
        Assert.Equal(Play(other, null), Play(other, MacroRenderer.UserData(other, null, terrain, null)));

        byte[] bank = new byte[4096];
        for (int i = 0; i < 64; i++) bank[i] = (byte)(192 + (i % 15));
        for (int i = 64; i + 1 < 4096; i += 2) bank[i + 1] = (byte)((i / 2 % 132) - 66);
        MacroRenderer.Knobs table = MacroRenderer.Knobs.Default with { Engine = 13, Harmonics = 0.5f };   // the fourth bank: harmonics runs 1 2 3 4 4 3 2 1
        Assert.False(Play(table, null).SequenceEqual(Play(table, MacroRenderer.UserData(table, bank, null, null))), "wavetable");
    }
}
