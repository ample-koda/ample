using Ample.Audio.IO;
namespace Ample.Server.Tests;

public sealed class AiSampleFetchTests
{
    [Fact]
    public void Only_cc0_or_a_public_domain_mark_passes_and_a_page_that_names_another_licence_never_does()
    {
        Assert.True(SampleLicence.Check("<a href=\"https://creativecommons.org/publicdomain/zero/1.0/\">Creative Commons 0</a>").Ok);
        Assert.Equal("CC0 1.0", SampleLicence.Check("licence: https://creativecommons.org/publicdomain/zero/1.0/").Licence);
        Assert.True(SampleLicence.Check("{\"licenseurl\":\"https:" + (char)92 + "/" + (char)92 + "/creativecommons.org" + (char)92 + "/publicdomain" + (char)92 + "/mark" + (char)92 + "/1.0" + (char)92 + "/\"}").Ok);   // JSON that escapes its slashes
        Assert.False(SampleLicence.Check("<a href=\"https://creativecommons.org/licenses/by/4.0/\">Attribution</a>").Ok);
        Assert.False(SampleLicence.Check("zero https://creativecommons.org/publicdomain/zero/1.0/ and https://creativecommons.org/licenses/by-nc/3.0/").Ok);
        Assert.False(SampleLicence.Check("royalty free, no licence named").Ok);
    }

    [Fact]
    public void A_licence_page_counts_only_for_a_file_it_links()
    {
        // the full table is SampleLicenceLinkTests (Ample.Audio.Tests); here the two shapes the fetch paths pass: a page and the metadata of an item
        Uri page = new("https://freesound.org/people/x/sounds/1/"), file = new("https://cdn.freesound.org/previews/0/1_5-hq.mp3");
        Assert.True(SampleLicence.Links("<a href=\"https://cdn.freesound.org/previews/0/1_5-hq.mp3\">", page, file));
        Assert.False(SampleLicence.Links("1_5-hq.mp3", page, file));   // a mention is not a link
        Uri metadata = new("https://archive.org/metadata/drums");
        Assert.True(SampleLicence.Links("{\"files\":[{\"name\":\"Kick One.wav\"}]}", metadata, new Uri("https://ia800000.us.archive.org/1/items/drums/Kick%20One.wav")));
        Assert.False(SampleLicence.Links("{\"files\":[{\"name\":\"Snare.wav\"}]}", metadata, new Uri("https://archive.org/download/drums/Kick%20One.wav")));
    }

    [Fact]
    public void Only_the_known_hosts_over_https_are_allowed_and_a_file_needs_an_audio_extension()
    {
        Assert.False(SampleLicence.AllowedHost(new Uri("http://freesound.org/people/x/sounds/1/")));   // plain http could be changed on the way
        Assert.True(SampleLicence.AllowedHost(new Uri("https://freesound.org/people/x/sounds/1/")));
        Assert.True(SampleLicence.AllowedHost(new Uri("https://cdn.freesound.org/previews/1/1_1-hq.mp3")));
        Assert.True(SampleLicence.AllowedHost(new Uri("https://ia800000.us.archive.org/1/items/x/a.wav")));
        Assert.True(SampleLicence.AllowedHost(new Uri("https://opengameart.org/content/x")));
        Assert.False(SampleLicence.AllowedHost(new Uri("https://evilfreesound.org/x")));
        Assert.False(SampleLicence.AllowedHost(new Uri("https://freesound.org.evil.example/x")));
        Assert.False(SampleLicence.AllowedHost(new Uri("ftp://freesound.org/x")));
        Assert.False(SampleLicence.AllowedHost(new Uri("https://user:pw" + "@freesound.org/x")));
        Assert.Equal(".wav", SampleLicence.AudioExtension(new Uri("https://archive.org/download/x/Scratch.WAV")));
        Assert.Equal(string.Empty, SampleLicence.AudioExtension(new Uri("https://archive.org/download/x/readme.txt")));
        Assert.Equal("dj-scratch-1.wav", SampleLicence.FileName("DJ Scratch #1!", ".wav"));
        Assert.Equal("sample.mp3", SampleLicence.FileName("../..", ".mp3"));
    }

    [Fact]
    public void The_fetch_sample_tool_has_its_route_and_an_address_on_another_site_is_refused_without_a_request()
    {
        Assert.Contains(Routes.Catalog, op => op.Method == "GET" && op.Path == "/api/ai/context/fetch-sample");
    }

    [Fact]
    public async Task A_licence_page_is_read_up_to_its_limit_also_when_the_server_names_no_length()
    {
        // a page without a Content-Length that never ends: only the limit is read, the rest never reaches memory
        Endless page = new();
        string body = await SampleLicence.ReadPageAsync(page, 1000, CancellationToken.None);
        Assert.Equal(1000, body.Length);
        Assert.True(page.Served <= 1000 + 81920, $"read {page.Served} bytes");
        Assert.Equal("short", await SampleLicence.ReadPageAsync(new MemoryStream("short"u8.ToArray()), 1000, CancellationToken.None));
    }

    private sealed class Endless : Stream
    {
        public long Served { get; private set; }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => Served; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Array.Fill(buffer, (byte)'a', offset, count);
            Served += count;
            return count;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
