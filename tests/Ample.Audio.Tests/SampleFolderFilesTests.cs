using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;

namespace Ample.Audio.Tests;

/// <summary>The sample folder routes of the browser read only what a folder lists, and only inside the folder (case table: spec-tests/sample-folder-files).</summary>
public sealed class SampleFolderFilesTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("ample-folder-files-").FullName;

    public void Dispose()
    {
        foreach (string link in new[] { Path.Combine(root, "project", "samples", "linked"), Path.Combine(root, "project", "linked") })
        {
            if (Directory.Exists(link)) Directory.Delete(link);   // a junction: only the link goes, not what it leads to
        }

        Directory.Delete(root, recursive: true);
    }

    private static JsonElement Cases()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "spec-tests", "sample-folder-files", "cases.json"))) dir = Path.GetDirectoryName(dir);
        return JsonDocument.Parse(File.ReadAllText(Path.Combine(dir!, "spec-tests", "sample-folder-files", "cases.json"))).RootElement;
    }

    private (string Project, string Ample) Rig()
    {
        string project = Path.Combine(root, "project"), ample = Path.Combine(root, "ample");
        foreach (string folder in new[] { Path.Combine(project, "samples", "kit"), Path.Combine(ample, "audio-packs", "free", "kit") })
        {
            Directory.CreateDirectory(folder);
            foreach (string name in new[] { "kick", "snare_v1_r1" }) File.WriteAllBytes(Path.Combine(folder, name + ".wav"), [1, 2, 3, 4]);
        }

        File.WriteAllBytes(Path.Combine(project, "samples", "secret.wav"), [9]);
        File.WriteAllText(Path.Combine(project, "samples", "kit", "set.json"), "{\"gain\":-3}");
        return (project, ample);
    }

    [Fact]
    public void A_folder_value_is_accepted_only_when_its_text_is_plain()
    {
        foreach (JsonElement c in Cases().GetProperty("folders").EnumerateArray())
        {
            Assert.True(SampleFolderFiles.IsAcceptable(c.GetProperty("value").GetString()!) == c.GetProperty("ok").GetBoolean(), c.GetProperty("value").GetString());
        }
    }

    [Fact]
    public void Every_folder_of_the_table_lists_when_it_is_ok_and_is_refused_when_it_is_not()
    {
        (string project, string ample) = Rig();
        foreach (JsonElement c in Cases().GetProperty("folders").EnumerateArray())
        {
            string value = c.GetProperty("value").GetString()!;
            if (c.GetProperty("ok").GetBoolean())
            {
                SampleFolderFiles.Listing listing = SampleFolderFiles.List(project, ample, value);
                Assert.Equal(["kick", "snare_v1_r1"], listing.Names);
            }
            else
            {
                Assert.ThrowsAny<Exception>(() => SampleFolderFiles.List(project, ample, value));
            }
        }
    }

    [Fact]
    public void A_file_is_found_by_its_name_in_the_list_and_nothing_else_is_read()
    {
        (string project, string ample) = Rig();
        foreach (string folder in new[] { "samples/kit", "pack:free/kit" })
        {
            foreach (JsonElement c in Cases().GetProperty("names").EnumerateArray())
            {
                string name = c.GetProperty("value").GetString()!;
                if (c.GetProperty("ok").GetBoolean()) Assert.EndsWith(name + ".wav", SampleFolderFiles.FileOf(project, ample, folder, name));
                else Assert.ThrowsAny<AmpleException>(() => SampleFolderFiles.FileOf(project, ample, folder, name));
            }
        }
    }

    [Fact]
    public void The_settings_text_is_given_and_a_folder_that_is_a_link_out_of_the_project_is_refused()
    {
        (string project, string ample) = Rig();
        Assert.Equal("{\"gain\":-3}", SampleFolderFiles.List(project, ample, "samples/kit").Settings);
        Assert.Null(SampleFolderFiles.List(project, ample, "pack:free/kit").Settings);
        string outside = Path.Combine(root, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllBytes(Path.Combine(outside, "kick.wav"), [7]);
        if (Ample.Audio.IO.Junction.TryCreate(Path.Combine(project, "samples", "linked"), outside))
        {
            Assert.ThrowsAny<AmpleException>(() => SampleFolderFiles.List(project, ample, "samples/linked"));
            Assert.ThrowsAny<AmpleException>(() => SampleFolderFiles.FileOf(project, ample, "samples/linked", "kick"));
        }
    }

    [Fact]
    public void A_voice_file_is_read_only_when_its_path_is_plain_and_inside_the_project()
    {
        (string project, _) = Rig();
        foreach (string path in new[] { "drums/mine.ampledrum", "kit/voices.ampledrum", ".ample/mine.ampledrum" })
        {
            Directory.CreateDirectory(Path.Combine(project, Path.GetDirectoryName(path)!));
            File.WriteAllText(Path.Combine(project, path), "voice kick { preset 808-kick }");
        }

        File.WriteAllText(Path.Combine(project, "drums", "big.ampledrum"), new string('#', Ample.Language.DrumVoiceFile.MaxBytes + 1));
        foreach (JsonElement c in Cases().GetProperty("voiceFiles").EnumerateArray())
        {
            string value = c.GetProperty("value").GetString()!;
            if (c.GetProperty("ok").GetBoolean()) Assert.Equal("voice kick { preset 808-kick }", SampleFolderFiles.VoiceFile(project, value));
            else Assert.ThrowsAny<AmpleException>(() => SampleFolderFiles.VoiceFile(project, value));
        }

        string outside = Path.Combine(root, "outside-voices");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "x.ampledrum"), "voice kick { preset 808-kick }");
        if (Ample.Audio.IO.Junction.TryCreate(Path.Combine(project, "linked"), outside)) Assert.ThrowsAny<AmpleException>(() => SampleFolderFiles.VoiceFile(project, "linked/x.ampledrum"));
    }
}
