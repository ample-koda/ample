using System.IO;
using System.Text;

namespace Ample.Serendipity.Tests;

/// <summary>H5 follow-up: the formats, the save dialog mapping, the defaults, the remembered choice and the encode of each format.</summary>
public sealed class ExportFormatTests
{
    [Fact]
    public void The_dialog_filter_and_the_formats_agree()
    {
        string[] types = ExportOptions.DialogFilter.Split('|');
        foreach (ExportFormat format in Enum.GetValues<ExportFormat>())
        {
            Assert.EndsWith(ExportOptions.Extension(format), types[((ExportOptions.FilterIndexOf(format) - 1) * 2) + 1]);
            Assert.Equal(format, ExportOptions.FormatOfFilter(ExportOptions.FilterIndexOf(format)));
        }
    }

    [Theory]
    [InlineData(@"C:\out\a.MP3", 1, ExportFormat.Mp3, @"C:\out\a.MP3")]
    [InlineData(@"C:\out\a", 2, ExportFormat.Flac, @"C:\out\a.flac")]
    [InlineData(@"C:\out\a.txt", 3, ExportFormat.Mp3, @"C:\out\a.txt.mp3")]
    [InlineData(@"C:\out\sub\..\a.wav", 3, ExportFormat.Wav, @"C:\out\a.wav")]
    public void The_extension_follows_the_chosen_type(string chosen, int filter, ExportFormat format, string path)
    {
        Assert.Equal((path, format), ExportOptions.Target(chosen, filter));
    }

    [Theory]
    [InlineData("")]
    [InlineData("a.wav")]
    [InlineData(@"\\.\COM1")]
    [InlineData(@"\\?\C:\a.wav")]
    [InlineData(@"C:\out\a:b.wav")]
    [InlineData(@"C:\out\")]
    public void Only_a_plain_file_path_is_taken(string chosen) => Assert.Null(ExportOptions.Target(chosen, 1));

    [Fact]
    public void The_defaults_are_the_best_quality_and_a_choice_is_remembered()
    {
        ExportSettings settings = new();
        Assert.Equal(24, settings.For(ExportFormat.Wav).BitDepth);
        Assert.Equal(24, settings.For(ExportFormat.Flac).BitDepth);
        Assert.Equal(320, settings.For(ExportFormat.Mp3).Kbps);
        Assert.False(settings.For(ExportFormat.Mp3).Vbr);
        Assert.Equal(0, settings.For(ExportFormat.Wav).SampleRate);
        settings.Remember(ExportFormat.Mp3, new ExportFormatOptions { Kbps = 190, Vbr = true });
        settings.Remember(ExportFormat.Wav, new ExportFormatOptions { BitDepth = 16, SampleRate = 48000 });
        Assert.Equal(ExportFormat.Wav, settings.Last());
        Assert.Equal(192, settings.For(ExportFormat.Mp3).Kbps);   // the nearest offered rate
        Assert.True(settings.For(ExportFormat.Mp3).Vbr);
        Assert.Equal(16, settings.For(ExportFormat.Wav).BitDepth);
        string json = System.Text.Json.JsonSerializer.Serialize(new StudioSettings { Export = settings });
        Assert.Equal(16, System.Text.Json.JsonSerializer.Deserialize<StudioSettings>(json)!.Export.Wav.BitDepth);
    }

    [Fact]
    public void The_arguments_carry_the_options_one_by_one()
    {
        IReadOnlyList<string> mp3 = ExportOptions.FfmpegArguments("in.wav", "out.tmp", ExportFormat.Mp3, new ExportFormatOptions { Kbps = 256, SampleRate = 48000 });
        Assert.Contains("256k", mp3);
        Assert.Contains("48000", mp3);
        Assert.Equal("out.tmp", mp3[^1]);
        Assert.Contains("1", ExportOptions.FfmpegArguments("i", "o", ExportFormat.Mp3, new ExportFormatOptions { Mode = "vbr", VbrQuality = 1 }));
        Assert.Contains("pcm_s16le", ExportOptions.FfmpegArguments("i", "o", ExportFormat.Wav, new ExportFormatOptions { BitDepth = 16 }));
        Assert.Contains("s32", ExportOptions.FfmpegArguments("i", "o", ExportFormat.Flac, new ExportFormatOptions()));
    }

    [FfmpegFact]
    public async Task Each_format_is_written_with_a_header_and_a_length()
    {
        string root = Directory.CreateTempSubdirectory("export").FullName;
        try
        {
            byte[] wav = Ample.Audio.Engine.Wav.Encode(new short[44100 * 2], 44100);   // two seconds of silence
            foreach ((ExportFormat format, string head) in new[] { (ExportFormat.Wav, "RIFF"), (ExportFormat.Flac, "fLaC"), (ExportFormat.Mp3, "ID3") })
            {
                string target = Path.Combine(root, "out" + ExportOptions.Extension(format));
                List<double> seen = [];
                await SongExport.RunAsync(target, format, new ExportFormatOptions(), new MemoryStream(wav), seen.Add, CancellationToken.None);
                byte[] bytes = await File.ReadAllBytesAsync(target);
                Assert.True(bytes.Length > 100, format.ToString());
                string start = Encoding.ASCII.GetString(bytes, 0, 4);
                Assert.True(start.StartsWith(head, StringComparison.Ordinal) || (format == ExportFormat.Mp3 && bytes[0] == 0xFF), format + " " + start);
                Assert.Equal(1, seen[^1]);
            }

            Assert.Equal(3, Directory.GetFiles(root).Length);   // no temporary file stays
            Assert.InRange(new FileInfo(Path.Combine(root, "out.wav")).Length, 264_600, 264_800);   // 2 s, mono, 24 bit, plus the header
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>A test that encodes with ffmpeg: Skipped with the reason where it is not on the PATH (#2523: was a silent return).</summary>
    [AttributeUsage(AttributeTargets.Method)]
    private sealed class FfmpegFactAttribute : FactAttribute
    {
        public override string? Skip { get => base.Skip ?? (SongExport.FindFfmpeg() is null ? "ffmpeg is not on the PATH of this machine: nothing to encode with" : null); set => base.Skip = value; }
    }
}
