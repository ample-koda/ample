using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>The MP3 engines of the export: which are there, the default order, what each offers, and an encode with each one that is available.</summary>
public sealed class ExportEngineTests
{
    private static IReadOnlyList<EngineStatus> Statuses(bool lame, bool mf, string? ffmpeg) => ExportEngines.Statuses(lame, mf, ffmpeg);

    [Fact]
    public void A_missing_engine_is_unavailable_with_a_reason_and_the_others_are_not_touched()
    {
        IReadOnlyList<EngineStatus> all = Statuses(false, true, null);
        Assert.Equal(3, all.Count);
        Assert.False(all[0].Available);
        Assert.Contains("libmp3lame", all[0].Why);
        Assert.True(all[1].Available);
        Assert.Empty(all[1].Why);
        Assert.False(all[2].Available);
        Assert.Contains("ffmpeg", all[2].Why);
    }

    [Fact]
    public void The_default_is_the_first_available_engine_in_the_order_lame_media_foundation_ffmpeg()
    {
        Assert.Equal(Mp3Engine.Lame, ExportEngines.Choose(Statuses(true, true, "f"), null));
        Assert.Equal(Mp3Engine.MediaFoundation, ExportEngines.Choose(Statuses(false, true, "f"), null));
        Assert.Equal(Mp3Engine.Ffmpeg, ExportEngines.Choose(Statuses(false, false, "f"), null));
        Assert.Null(ExportEngines.Choose(Statuses(false, false, null), null));
    }

    [Fact]
    public void The_person_may_pick_any_engine_that_is_there_also_when_lame_is_there()
    {
        Assert.Equal(Mp3Engine.MediaFoundation, ExportEngines.Choose(Statuses(true, true, "f"), Mp3Engine.MediaFoundation));
        Assert.Equal(Mp3Engine.Ffmpeg, ExportEngines.Choose(Statuses(true, true, "f"), Mp3Engine.Ffmpeg));
        Assert.Equal(Mp3Engine.Lame, ExportEngines.Choose(Statuses(true, true, null), Mp3Engine.Ffmpeg));   // a remembered engine that is gone falls back to the default
    }

    [Fact]
    public void Each_engine_offers_its_own_modes_and_rates()
    {
        Assert.Equal(["cbr", "vbr", "abr"], ExportEngines.ModesOf(Mp3Engine.Lame));
        Assert.Equal(["cbr"], ExportEngines.ModesOf(Mp3Engine.MediaFoundation));
        Assert.Equal(["cbr", "vbr", "abr"], ExportEngines.ModesOf(Mp3Engine.Ffmpeg));
        Assert.Equal([0, 44100, 48000], ExportEngines.RatesOf(Mp3Engine.MediaFoundation));
        Assert.Contains(96000, ExportEngines.RatesOf(Mp3Engine.Lame));
    }

    [Fact]
    public void Options_that_an_engine_cannot_do_are_put_back_when_the_engine_changes()
    {
        ExportFormatOptions mf = new() { Engine = Mp3Engine.MediaFoundation, Mode = "vbr", SampleRate = 96000 };
        mf.Clean();
        Assert.Equal("cbr", mf.Mode);
        Assert.Equal(0, mf.SampleRate);
        ExportFormatOptions lame = new() { Engine = Mp3Engine.Lame, Mode = "vbr", VbrQuality = 14 };
        lame.Clean();
        Assert.Equal("vbr", lame.Mode);
        Assert.Equal(9, lame.VbrQuality);
    }

    [Fact]
    public void The_defaults_are_lame_constant_320()
    {
        ExportFormatOptions options = new ExportSettings().For(ExportFormat.Mp3);
        Assert.Equal((Mp3Engine.Lame, "cbr", 320), (options.Engine, options.Mode, options.Kbps));
    }

    [Fact]
    public void The_engine_and_mode_are_remembered_in_the_settings_file()
    {
        ExportSettings settings = new();
        settings.Remember(ExportFormat.Mp3, new ExportFormatOptions { Engine = Mp3Engine.Ffmpeg, Mode = "abr", Kbps = 192 });
        string json = System.Text.Json.JsonSerializer.Serialize(new StudioSettings { Export = settings });
        ExportFormatOptions back = System.Text.Json.JsonSerializer.Deserialize<StudioSettings>(json)!.Export.For(ExportFormat.Mp3);
        Assert.Equal((Mp3Engine.Ffmpeg, "abr", 192), (back.Engine, back.Mode, back.Kbps));
    }

    [Fact]
    public void Ffmpeg_gets_the_arguments_of_each_mode()
    {
        Assert.Equal(["-b:a", "256k"], ExportEngines.FfmpegMp3Rate(new ExportFormatOptions { Mode = "cbr", Kbps = 256 }));
        Assert.Equal(["-q:a", "2"], ExportEngines.FfmpegMp3Rate(new ExportFormatOptions { Mode = "vbr", VbrQuality = 2 }));
        Assert.Equal(["-abr", "1", "-b:a", "160k"], ExportEngines.FfmpegMp3Rate(new ExportFormatOptions { Mode = "abr", Kbps = 160 }));
    }

    [Fact]
    public void Flac_without_ffmpeg_is_greyed_with_a_note_in_the_filter_and_in_the_window()
    {
        Assert.False(ExportEngines.FlacAvailable(null));
        Assert.True(ExportEngines.FlacAvailable("ffmpeg"));
        Assert.Contains("needs ffmpeg", ExportOptions.FilterFor(false));
        Assert.DoesNotContain("needs ffmpeg", ExportOptions.FilterFor(true));
        Assert.Contains("needs ffmpeg", ExportEngines.FlacNote);
        // the type mapping of the filter does not move when the label changes
        Assert.Equal(3, ExportOptions.FilterFor(false).Split('|').Length / 2);
        Assert.Equal(ExportFormat.Flac, ExportOptions.Target(@"C:\out\a.flac", 1)?.Format);
    }

    // #2523: one test per engine, each Skipped with the reason where its engine is not on this machine (was one theory that returned early)
    [Mp3EngineFact(Mp3Engine.Lame)]
    public Task Lame_writes_an_mp3_with_a_header_and_a_length() => WritesAnMp3WithAHeaderAndALength(Mp3Engine.Lame);

    [Mp3EngineFact(Mp3Engine.MediaFoundation)]
    public Task Media_Foundation_writes_an_mp3_with_a_header_and_a_length() => WritesAnMp3WithAHeaderAndALength(Mp3Engine.MediaFoundation);

    [Mp3EngineFact(Mp3Engine.Ffmpeg)]
    public Task Ffmpeg_writes_an_mp3_with_a_header_and_a_length() => WritesAnMp3WithAHeaderAndALength(Mp3Engine.Ffmpeg);

    private static async Task WritesAnMp3WithAHeaderAndALength(Mp3Engine engine)
    {
        string root = Directory.CreateTempSubdirectory("export").FullName;
        try
        {
            short[] tone = [.. Enumerable.Range(0, 44100 * 2).Select(i => (short)(Math.Sin(i * 0.05) * 8000))];
            byte[] wav = Ample.Audio.Engine.Wav.Encode(tone, 44100);
            string target = Path.Combine(root, "out.mp3");
            ExportFormatOptions options = new() { Engine = engine, Kbps = 128 };
            await SongExport.RunAsync(target, ExportFormat.Mp3, options, new MemoryStream(wav), null, CancellationToken.None);
            byte[] bytes = await File.ReadAllBytesAsync(target);
            Assert.InRange(bytes.Length, 20_000, 60_000);   // two seconds at 128 kbps are about 32 kB
            Assert.True((bytes[0] == (byte)'I' && bytes[1] == (byte)'D' && bytes[2] == (byte)'3') || bytes[0] == 0xFF, engine + " header");
            Assert.Single(Directory.GetFiles(root));
        }
        finally { Directory.Delete(root, true); }
    }

    [Mp3EngineFact(Mp3Engine.Lame)]
    public async Task A_stop_during_a_native_encode_leaves_no_file()
    {
        string root = Directory.CreateTempSubdirectory("export").FullName;
        try
        {
            byte[] wav = Ample.Audio.Engine.Wav.Encode(new short[44100 * 30], 44100);
            using CancellationTokenSource stop = new();
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                SongExport.RunAsync(Path.Combine(root, "out.mp3"), ExportFormat.Mp3, new ExportFormatOptions(), new MemoryStream(wav), null, stop.Token));
            Assert.Empty(Directory.GetFiles(root));
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>A test that encodes with one MP3 engine: Skipped with the reason where that engine is not on this machine.</summary>
    [AttributeUsage(AttributeTargets.Method)]
    private sealed class Mp3EngineFactAttribute(Mp3Engine engine) : FactAttribute
    {
        public override string? Skip
        {
            get => base.Skip ?? (ExportEngines.Here().First(s => s.Engine == engine).Available ? null : engine + " is not on this machine: nothing to encode with");
            set => base.Skip = value;
        }
    }
}
