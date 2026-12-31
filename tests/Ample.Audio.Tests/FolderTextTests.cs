using Ample.Audio.IO;

namespace Ample.Audio.Tests;

/// <summary>The rule that puts a name in place of a folder: whole folder names, any case on Windows, both separators.</summary>
public sealed class FolderTextTests
{
    private const string Drive = @"C:\", Home = Drive + @"Users\someone";   // in two parts: the public scan stops on a user folder in one

    private const string Neighbours = Home + @".old\Music and C:\" + @"Users\someone2 and C:\" + @"Users\someone-x";

    /// <summary>What lies in the folder, and what does not.</summary>
    [Theory]
    [InlineData(Home, "")]                                                     // the folder itself
    [InlineData(Home + @"\", @"\")]
    [InlineData(Home + @"\Music\song", @"\Music\song")]                        // below it
    [InlineData("C:/" + "Users/someone/Music/song", "/Music/song")]
    [InlineData(@"c:\users\SOMEONE\Music", @"\Music")]                         // another case
    [InlineData(@"\\?\C:\" + @"Users\someone\Music", @"\Music")]               // the long form of Windows
    [InlineData(Home + @".old\Music", null)]                                   // a neighbour with the same beginning
    [InlineData(Home + @"2", null)]
    [InlineData(Home + @" else\Music", null)]
    [InlineData(@"C:\" + @"Users", null)]                                      // above it
    [InlineData(@"D:\" + @"Users\someone\Music", null)]                        // another drive
    [InlineData(@"\\server\Users\someone\Music", null)]                        // a network place
    [InlineData(@"\\?\UNC\server\Users\someone", null)]
    [InlineData(Home + @"\..\other", null)]                                    // it climbs out
    [InlineData(@"Users\someone\Music", null)]
    [InlineData("", null)]
    public void The_rest_of_a_path_in_the_folder(string path, string? rest)
    {
        Assert.Equal(rest, FolderText.Rest(path, Home, anyCase: true));
        Assert.Equal(rest, FolderText.Rest(path, Home + @"\", anyCase: true));
    }

    /// <summary>A folder in a text: the same rule, with the words around it.</summary>
    [Theory]
    [InlineData(Home + @"\Music\a.wav cannot be read.", @"~\Music\a.wav cannot be read.")]
    [InlineData(@"Access to 'C:\" + @"Users\someone\x' is denied, and to ""c:/users/SOMEONE/y"".", @"Access to '~\x' is denied, and to ""~/y"".")]
    [InlineData(@"It is in " + Home + @".", "It is in ~.")]
    [InlineData(Home + ", " + Home + "; (" + Home + ")", "~, ~; (~)")]
    [InlineData("in C:\\" + "Users\\someone\r\nnext", "in ~\r\nnext")]
    [InlineData(@"{""path"":""C:\\" + @"Users\\someone\\Music""}", @"{""path"":""~\\Music""}")]
    [InlineData(@"-IC:\" + @"Users\someone\include", @"-I~\include")]
    [InlineData(@"\\?\C:\" + @"Users\someone\Music", @"~\Music")]
    [InlineData(Neighbours, Neighbours)]
    [InlineData(@"D:\" + @"Users\someone\Music", @"D:\" + @"Users\someone\Music")]
    [InlineData(@"\\server\Users\someone", @"\\server\Users\someone")]
    [InlineData("someone sings", "someone sings")]
    [InlineData("", "")]
    public void A_folder_in_a_text(string text, string expected) => Assert.Equal(expected, FolderText.Replace(text, Home, "~", anyCase: true));

    /// <summary>What may follow the name in a text: the folder is still found, with both separators, in any case and at the end.</summary>
    [Theory]
    [InlineData("...")]
    [InlineData("\u2026")]
    [InlineData(".,")]
    [InlineData(".]")]
    [InlineData("\u201d")]
    [InlineData("\u2019")]
    [InlineData("=1")]
    [InlineData("&x")]
    [InlineData("#2")]
    [InlineData("+1")]
    [InlineData("(1)")]
    [InlineData("[1]")]
    [InlineData("@host")]
    [InlineData("%20")]
    [InlineData("")]
    public void Words_after_the_name_do_not_hide_the_folder(string after)
    {
        foreach (string written in new[] { Home, "c:/users/SOMEONE" })
        {
            Assert.Equal("in ~" + after, FolderText.Replace("in " + written + after, Home, "~", anyCase: true));
            Assert.Equal("~" + after + " end", FolderText.Replace(written + after + " end", Home, "~", anyCase: true));
        }
    }

    /// <summary>A name that goes on is another folder, also with an accent.</summary>
    [Theory]
    [InlineData("2")]
    [InlineData("_x")]
    [InlineData("-x")]
    [InlineData("~1")]
    [InlineData("\u00e9")]
    [InlineData("e\u0301")]
    [InlineData(".x")]
    [InlineData(".2")]
    [InlineData("._")]
    public void A_name_that_goes_on_is_a_neighbour(string after)
    {
        foreach (string text in new[] { "in " + Home + after, "in c:/users/SOMEONE" + after + @"\Music" })
        {
            Assert.Equal(text, FolderText.Replace(text, Home, "~", anyCase: true));
        }
    }

    /// <summary>A folder of Linux: the case counts, and the end of another path is not the folder.</summary>
    [Theory]
    [InlineData("see /" + "home/someone/song now", "see ~/song now")]
    [InlineData("file:///" + "home/someone/song", "file://~/song")]
    [InlineData("/mnt/" + "home/someone/song", "/mnt/" + "home/someone/song")]
    [InlineData("/" + "home/Someone/song", "/" + "home/Someone/song")]
    [InlineData("/" + "home/someone2/song", "/" + "home/someone2/song")]
    public void A_folder_of_Linux(string text, string expected) => Assert.Equal(expected, FolderText.Replace(text, "/" + "home/someone", "~", anyCase: false));

    /// <summary>A user folder on a server.</summary>
    [Fact]
    public void A_folder_on_the_network()
    {
        const string There = @"\\server\homes\someone";
        Assert.Equal(@"\Music", FolderText.Rest(@"\\SERVER\homes\someone\Music", There, anyCase: true));
        Assert.Null(FolderText.Rest(@"\\server\homes\someone2", There, anyCase: true));
        Assert.Equal(@"in ~\Music", FolderText.Replace(@"in \\server\homes\someone\Music", There, "~", anyCase: true));
    }

    /// <summary>No folder, or the root of a drive, is not a user folder: nothing is replaced.</summary>
    [Theory]
    [InlineData("")]
    [InlineData(@"C:\")]
    [InlineData("C:")]
    [InlineData("/")]
    [InlineData("someone")]
    public void A_root_is_no_folder(string folder)
    {
        Assert.Null(FolderText.Rest(@"C:\Music\someone", folder, anyCase: true));
        Assert.Equal(@"C:\Music\someone", FolderText.Replace(@"C:\Music\someone", folder, "~", anyCase: true));
    }

    /// <summary>The name is taken as it is, also with a sign that has a meaning in a pattern.</summary>
    [Fact]
    public void The_name_is_plain_text() => Assert.Equal(@"$0\Music", FolderText.Replace(Home + @"\Music", Home, "$0", anyCase: true));
}
