using Ample.Storage.Takes;

namespace Ample.Serendipity.Tests;

/// <summary>SA-05: the words of the question about folders outside a project.</summary>
public sealed class StorageFoldersInfoTests
{
    private static StorageFolder Folder(bool network = false, bool? exists = true, string? refused = null, string use = "takes") =>
        new("D:\\takes", [use], StorageFolderUse.Pending, null, network, exists, refused);

    [Fact]
    public void The_safe_answer_comes_first_and_an_impossible_one_says_why()
    {
        IReadOnlyList<StorageFoldersInfo.Answer> answers = StorageFoldersInfo.Answers(Folder(refused: "is a path of another kind of computer"));
        Assert.Equal([StorageFolderUse.Project, StorageFolderUse.Replace, StorageFolderUse.Accept], answers.Select(a => a.Use));
        Assert.False(answers[2].Enabled);
        Assert.Contains("another kind of computer", answers[2].Note, StringComparison.Ordinal);
        Assert.Equal("Do not archive", StorageFoldersInfo.Answers(Folder(use: "archive"))[0].Label);
    }

    [Fact]
    public void A_network_folder_warns_about_signing_in()
    {
        StorageFolder far = Folder(network: true, exists: null);
        Assert.Equal("On another computer", StorageFoldersInfo.State(far).Text);
        Assert.Contains("signs you in", StorageFoldersInfo.Answers(far)[2].Note, StringComparison.Ordinal);
        Assert.Equal("Not on this computer", StorageFoldersInfo.State(Folder(exists: false)).Text);
        Assert.Equal("On this computer", StorageFoldersInfo.State(Folder()).Text);
    }

    [Fact]
    public void A_link_of_the_project_itself_is_used_or_not_and_never_replaced()
    {
        IReadOnlyList<StorageFoldersInfo.Answer> answers = StorageFoldersInfo.Answers(Folder(use: StorageFolders.Own));
        Assert.Equal([StorageFolderUse.Project, StorageFolderUse.Accept], answers.Select(a => a.Use));
        Assert.Contains("does not open", answers[0].Note, StringComparison.Ordinal);
        Assert.Contains("made the link yourself", answers[1].Note, StringComparison.Ordinal);
        Assert.False(StorageFoldersInfo.Answers(Folder(refused: "is a system folder", use: StorageFolders.Own))[1].Enabled);
        Assert.Equal("The project's own folder", StorageFoldersInfo.Purpose(Folder(use: StorageFolders.Own)));
    }
}
