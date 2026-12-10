using Ample.Audio.IO;

namespace Ample.Audio.Tests;

/// <summary>
/// A licence page counts for a file only when it is the page of that file (issue #1827, review of #2019): an address on the page that is the file (same host, path
/// and, when the file has one, query), on the page of that one sound (freesound), in the files field of the entry (opengameart), or a file of that item
/// (archive.org). A file name that is only mentioned, a file of another sound or item, a link in a comment and any other page do not count.
/// </summary>
public sealed class SampleLicenceLinkTests
{
    private static readonly Uri Page = new("https://freesound.org/people/x/sounds/1/");
    private static readonly Uri Preview = new("https://cdn.freesound.org/previews/0/1_5-hq.mp3");

    [Fact]
    public void A_mention_or_another_file_of_the_same_name_is_not_a_link()
    {
        Assert.False(SampleLicence.Links("<p>Sounds like 1_5-hq.mp3 from another site</p>", Page, Preview));
        Assert.False(SampleLicence.Links("<a href=\"https://opengameart.org/sites/default/files/1_5-hq.mp3\">x</a>", Page, Preview));
        Assert.False(SampleLicence.Links("<a href=\"/previews/0/1_5-hq.mp3\">x</a>", Page, Preview));   // freesound.org, not cdn.freesound.org
        Assert.False(SampleLicence.Links("<a href=\"https://cdn.freesound.org/previews/9/1_5-hq.mp3\">x</a>", Page, Preview));   // another path
        Assert.False(SampleLicence.Links("<a href=\"http://cdn.freesound.org/previews/0/1_5-hq.mp3\">x</a>", Page, Preview));   // plain http
        Assert.False(SampleLicence.Links("<a href=\"https://cdn.freesound.org.evil.example/previews/0/1_5-hq.mp3\">", Page, Preview));
        Assert.False(SampleLicence.Links("<a href=\"https://cdn.freesound.org/previews/0/1_5-hq.mp3.txt\">", Page, Preview));
    }

    [Fact]
    public void A_link_to_the_same_host_and_path_counts_however_it_is_written()
    {
        Uri file = new("https://cdn.freesound.org/previews/0/1_5%20One.wav");
        Assert.True(SampleLicence.Links("<a href=\"https://cdn.freesound.org/previews/0/1_5%20One.wav\">", Page, file));
        Assert.True(SampleLicence.Links("<audio src='https://CDN.freesound.org/previews/0/1_5 One.wav?x=1&amp;y=2'>", Page, file));   // case of host, a query the file has not
        Assert.True(SampleLicence.Links("<div data-mp3=\"https://cdn.freesound.org/previews/0/1_5%20One.wav\"></div>", Page, file));
        Assert.True(SampleLicence.Links("{\"preview\":\"https:\\/\\/cdn.freesound.org\\/previews\\/0\\/1_5%20One.wav\"}", Page, file));   // JSON in a script
        Assert.True(SampleLicence.Links("<meta property=\"og:audio\" content=\"https://cdn.freesound.org/previews/0/1_5%20One.wav\">", Page, file));
        Assert.True(SampleLicence.Links("<a href=\"https://cdn.freesound.org/previews/0/1_5%20One.wav\">", new Uri("https://freesound.org/s/1/"), file));   // short page address

        Uri download = new("https://freesound.org/people/x/sounds/1/download/1__x__kick.wav");
        Assert.True(SampleLicence.Links("<a href=\"/people/x/sounds/1/download/1__x__kick.wav\">k</a>", Page, download));   // relative to the page
        Assert.True(SampleLicence.Links("<a href=\"../../../../people/x/sounds/1/download/1__x__kick.wav\">k</a>", Page, download));
    }

    [Fact]
    public void A_freesound_page_counts_only_for_the_files_of_its_own_sound()
    {
        Uri other = new("https://cdn.freesound.org/previews/0/2_5-hq.mp3");
        string both = "<div data-mp3=\"https://cdn.freesound.org/previews/0/1_5-hq.mp3\"></div><div data-mp3=\"https://cdn.freesound.org/previews/0/2_5-hq.mp3\"></div>";
        Assert.True(SampleLicence.Links(both, Page, Preview));
        Assert.False(SampleLicence.Links(both, Page, other));   // a similar sound shown on the page of sound 1
        Assert.False(SampleLicence.Links(both, new Uri("https://freesound.org/people/x/packs/9/"), Preview));   // a pack page: whose licence is not known
        Assert.False(SampleLicence.Links(both, new Uri("https://freesound.org/search/?q=kick"), Preview));
        Assert.False(SampleLicence.Links(both, Page, new Uri("https://cdn.freesound.org/previews/0/12_5-hq.mp3")));   // 12 is not 1
    }

    [Fact]
    public void A_query_that_names_the_file_must_be_the_same_and_reserved_escapes_stay_apart()
    {
        Uri details = new("https://archive.org/details/drums");
        Uri one = new("https://archive.org/download/drums/get.wav?file=1");
        Assert.True(SampleLicence.Links("<a href=\"/download/drums/get.wav?file=1\">", details, one));
        Assert.False(SampleLicence.Links("<a href=\"/download/drums/get.wav?file=2\">", details, one));
        Assert.False(SampleLicence.Links("<a href=\"/download/drums/get.wav\">", details, one));

        Uri nested = new("https://archive.org/download/drums/a/b.wav");
        Assert.False(SampleLicence.Links("<a href=\"/download/drums/a%2Fb.wav\">", details, nested));   // %2F is not a folder
        Assert.True(SampleLicence.Links("<a href=\"/download/drums/a/b.wav\">", details, nested));
        Assert.True(SampleLicence.Links("<a href=\"/download/drums/%61/b.wav\">", details, nested));   // %61 is a plain "a"
    }

    [Fact]
    public void An_opengameart_entry_counts_only_for_the_files_in_its_files_field()
    {
        Uri entry = new("https://opengameart.org/content/drum-kit");
        Uri kit = new("https://opengameart.org/sites/default/files/kit.wav"), other = new("https://opengameart.org/sites/default/files/other.wav");
        const string Html = "<div class=\"field field-name-field-art-files\"><span class=\"file\"><a href=\"https://opengameart.org/sites/default/files/kit.wav\">kit.wav</a></span></div>"
            + "<div class=\"field field-name-field-art-license\">CC0</div>"
            + "<div class=\"comment\">my version: <a href=\"https://opengameart.org/sites/default/files/other.wav\">other.wav</a></div>";
        Assert.True(SampleLicence.Links(Html, entry, kit));
        Assert.False(SampleLicence.Links(Html, entry, other));   // a link in a comment
        Assert.False(SampleLicence.Links("<a href=\"https://opengameart.org/sites/default/files/kit.wav\">", entry, kit));   // no files field
        Assert.False(SampleLicence.Links(Html, new Uri("https://opengameart.org/art-search?keys=kit"), kit));
    }

    [Fact]
    public void Archive_metadata_links_the_files_of_its_own_item_that_it_lists()
    {
        Uri metadata = new("https://archive.org/metadata/drums");
        const string Listed = "{\"files\":[{\"name\":\"Kick One.wav\"},{\"name\":\"sub/snare.wav\"}]}";
        Assert.True(SampleLicence.Links(Listed, metadata, new Uri("https://archive.org/download/drums/Kick%20One.wav")));
        Assert.True(SampleLicence.Links(Listed, metadata, new Uri("https://ia800000.us.archive.org/1/items/drums/Kick%20One.wav")));
        Assert.True(SampleLicence.Links(Listed, metadata, new Uri("https://archive.org/download/drums/sub/snare.wav")));
        Assert.False(SampleLicence.Links(Listed, metadata, new Uri("https://archive.org/download/other/Kick%20One.wav")));   // another item
        Assert.False(SampleLicence.Links(Listed, metadata, new Uri("https://archive.org/download/drums/Snare.wav")));   // not listed
        Assert.False(SampleLicence.Links(Listed, metadata, new Uri("https://freesound.org/download/drums/Kick%20One.wav")));   // not archive.org
        Assert.False(SampleLicence.Links(Listed, metadata, new Uri("https://archive.org/download/drums/")));
        Assert.False(SampleLicence.Links("{\"title\":\"Kick One.wav\"}", metadata, new Uri("https://archive.org/download/drums/Kick%20One.wav")));   // only mentioned
        Assert.False(SampleLicence.Links("{\"files\":[{\"name\":\"Kick One.wav\"}", metadata, new Uri("https://archive.org/download/drums/Kick%20One.wav")));   // cut JSON

        // the details page of an item links only files of that item, and other archive.org pages link nothing
        Uri details = new("https://archive.org/details/drums");
        Assert.False(SampleLicence.Links("<a href=\"/download/other/a.wav\">", details, new Uri("https://archive.org/download/other/a.wav")));
        Assert.False(SampleLicence.Links("<a href=\"/download/drums/a.wav\">", new Uri("https://archive.org/search?query=drums"), new Uri("https://archive.org/download/drums/a.wav")));
    }
}
