using System.Net;
using Ample.Audio.Instruments;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;

namespace Ample.Core.Tests;

[Collection("AMPLE_HOME env")]
public sealed class AmpleHomeTests
{
    [Fact]
    public void Settings_folder_precedes_the_default_user_pack_folder()
    {
        using AmpleHomeTempFolder temp = new();
        string configured = Path.Combine(temp.Path, "configured");
        AmpleHome.WriteSettings(temp.Path, new AmpleSettings { PacksFolder = configured });

        IReadOnlyList<string> folders = AmpleHome.PackFolders(temp.Path, null, Path.Combine(temp.Path, "project"));

        Assert.True(Array.IndexOf([.. folders], Path.GetFullPath(configured)) < Array.IndexOf([.. folders], Path.Combine(temp.Path, "audio-packs")));
    }

    [Fact]
    public void Only_the_folder_next_to_the_program_is_searched_never_one_above_it()
    {
        // AMPLE_PACKS may name the repository's audio-packs, which is above the test program: that is the explicit way and is not under test here
        string? packs = Environment.GetEnvironmentVariable("AMPLE_PACKS");
        Environment.SetEnvironmentVariable("AMPLE_PACKS", null);
        try
        {
            using AmpleHomeTempFolder temp = new();
            List<string> folders = [.. AmpleHome.PackFolders(temp.Path, null, Path.Combine(temp.Path, "project"))];
            string program = Path.GetFullPath(AppContext.BaseDirectory);
            Assert.Contains(Path.Combine(program, "audio-packs"), folders);
            for (DirectoryInfo? above = new DirectoryInfo(program).Parent; above is not null; above = above.Parent)
            {
                Assert.DoesNotContain(Path.Combine(above.FullName, "audio-packs"), folders);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("AMPLE_PACKS", packs);
        }
    }

    [Fact]
    public void A_write_to_a_pack_file_the_build_read_or_a_file_created_beside_it_is_noticed()
    {
        using AmpleHomeTempFolder temp = new();
        string packs = Path.Combine(temp.Path, "extra");
        string kit = Path.Combine(packs, "free", "k", "kit");
        Directory.CreateDirectory(kit);
        File.WriteAllText(Path.Combine(kit, "kick.wav"), "one");
        string other = Path.Combine(packs, "free", "unused");
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(other, "x.wav"), "x");
        string build = Path.Combine(temp.Path, "stage");
        Directory.CreateDirectory(build);
        AmpleHome.RegisterBuildPacks(build, [packs]);
        try
        {
            AmpleHome.NotePackUse(build, kit);
            AmpleHome.NotePackUse(build, Path.Combine(temp.Path, "elsewhere"));
            Assert.Null(AmpleHome.PackChange(build));
            File.WriteAllText(Path.Combine(other, "x.wav"), "changed, not read by the build");
            Assert.Null(AmpleHome.PackChange(build));
            File.WriteAllText(Path.Combine(kit, "new.wav"), "created");
            Assert.NotNull(AmpleHome.PackChange(build));
            File.Delete(Path.Combine(kit, "new.wav"));
            Assert.Null(AmpleHome.PackChange(build));
            File.WriteAllText(Path.Combine(kit, "kick.wav"), "two!");
            Assert.Equal(kit, AmpleHome.PackChange(build));
        }
        finally
        {
            AmpleHome.UnregisterBuildPacks(build);
        }
    }

    [Fact]
    public void The_system_pack_folder_is_searched_after_the_person_s_own_folder()
    {
        using AmpleHomeTempFolder temp = new();

        List<string> folders = [.. AmpleHome.PackFolders(temp.Path, null, Path.Combine(temp.Path, "project"))];

        int own = folders.IndexOf(Path.Combine(temp.Path, "audio-packs"));
        int system = folders.IndexOf(AmpleHome.SystemPackFolder());
        Assert.True(own >= 0 && system > own, "the system folder must come after the person's own folder, so a person can override it");
    }

    [Fact]
    public void Lookup_finds_the_server_ample_root_when_the_project_is_elsewhere()
    {
        using AmpleHomeTempFolder temp = new();
        string project = Path.Combine(temp.Path, "project");
        string root = Path.Combine(temp.Path, "server-copy");
        string relative = "licensed/musescore-general/MuseScore_General.sf2";
        string expected = Path.Combine(root, "audio-packs", "licensed", "musescore-general", "MuseScore_General.sf2");
        Directory.CreateDirectory(Path.GetDirectoryName(expected)!);
        File.WriteAllBytes(expected, [1]);

        PackLookup lookup = AmpleHome.LookupPackFile(Path.Combine(temp.Path, "home"), root, project, relative);

        Assert.Equal(expected, lookup.Path);
    }

    [Fact]
    public void Lookup_finds_the_user_level_pack_when_project_and_server_copy_are_elsewhere()
    {
        using AmpleHomeTempFolder temp = new();
        string home = Path.Combine(temp.Path, "home");
        string expected = Path.Combine(home, "audio-packs", "licensed", "musescore-general", "MuseScore_General.sf2");
        Directory.CreateDirectory(Path.GetDirectoryName(expected)!);
        File.WriteAllBytes(expected, [1]);

        PackLookup lookup = AmpleHome.LookupPackFile(home, Path.Combine(temp.Path, "server-copy"), Path.Combine(temp.Path, "project"), "licensed/musescore-general/MuseScore_General.sf2");

        Assert.Equal(expected, lookup.Path);
    }

    [Fact]
    public void Missing_soundfont_names_the_locations_that_were_searched()
    {
        using AmpleHomeTempFolder temp = new();
        string project = Path.Combine(temp.Path, "project");
        string root = Path.Combine(temp.Path, "server-copy");

        // the searched locations always include the user home, whatever is installed on this machine
        string home = Path.Combine(temp.Path, "empty-home");
        PackLookup searchedLookup = AmpleHome.LookupPackFile(home, root, project, "licensed/musescore-general/MuseScore_General.sf2");
        Assert.Contains(searchedLookup.Searched, location => location.StartsWith(home, StringComparison.Ordinal));
        if (searchedLookup.Path is not null)
        {
            return;   // the pack is installed next to this checkout (audio-packs): the error text below needs a machine without it
        }

        // the resolver reads the home and the pack folders from the environment: for this check they are empty (a machine that has the packs set up, like a CI server, must not change the answer)
        string? oldHome = Environment.GetEnvironmentVariable("AMPLE_HOME"), oldPacks = Environment.GetEnvironmentVariable("AMPLE_PACKS");
        AmpleException error;
        try
        {
            Environment.SetEnvironmentVariable("AMPLE_HOME", home);
            Environment.SetEnvironmentVariable("AMPLE_PACKS", null);
            error = Assert.Throws<AmpleException>(() => SoundFontAsset.Resolve(project, root, SoundFontAsset.GeneralMidi));
        }
        finally
        {
            Environment.SetEnvironmentVariable("AMPLE_HOME", oldHome);
            Environment.SetEnvironmentVariable("AMPLE_PACKS", oldPacks);
        }


        Assert.Equal("AMP5311", error.DiagnosticCode);
        Assert.Contains("Searched:", error.Message, StringComparison.Ordinal);
        Assert.Contains("ample packs link", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ace_health_check_reports_http_failure_without_reading_a_response_body()
    {
        using HttpMessageHandler handler = new StaticHandler(HttpStatusCode.ServiceUnavailable);

        AceHealthResult result = await AceServerHealth.CheckAsync(new Uri("http://127.0.0.1:8085/"), TimeSpan.FromSeconds(1), handler, CancellationToken.None);

        Assert.False(result.IsHealthy);
        Assert.Equal("HTTP 503", result.Problem);
    }

    private sealed class AmpleHomeTempFolder : IDisposable
    {
        internal AmpleHomeTempFolder()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ample-home-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        internal string Path { get; }

        public void Dispose() => Directory.Delete(Path, true);
    }

    private sealed class StaticHandler(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(new HttpResponseMessage(status));
    }
}
