namespace Ample.Setup.Tests;

/// <summary>With administrator permission AMPLE writes and starts programs only where no other program can change something (security finding 179).</summary>
public sealed class TrustedPlaceTests : IDisposable
{
    private const string System = "S-1-5-18", Admins = "S-1-5-32-544", Users = "S-1-5-32-545", SignedIn = "S-1-5-11", Person = "S-1-5-21-1-2-3-1001", CreatorOwner = "S-1-3-0";
    private const uint Full = 0x1F01FF, ReadAndRun = 0x1200A9, Modify = 0x1301BF, MakeFolder = 0x4, Write = 0x2;

    private readonly string root = Directory.CreateTempSubdirectory("ample-trust-").FullName;
    private readonly Dictionary<string, Permissions> special = [];

    public TrustedPlaceTests()
    {
        Directory.CreateDirectory(Path.Combine(root, "VLC", "plugins", "demux"));
        File.WriteAllText(Path.Combine(root, "VLC", "plugins", "demux", "a.dll"), "a");
    }

    public void Dispose() => Directory.Delete(root, true);

    private string Vlc => Path.Combine(root, "VLC");

    private static Permissions Of(string owner, params (string Sid, uint Rights, bool InheritOnly)[] grants) =>
        new() { Owner = owner, Grants = [.. grants.Select(g => new Grant { Sid = g.Sid, Rights = g.Rights, InheritOnly = g.InheritOnly })] };

    // Program Files: the administrators all, the others read, and the maker of something inside gets all of that
    private static Permissions Good => Of(Admins, (System, Full, false), (Admins, Full, false), (Users, ReadAndRun, false), (CreatorOwner, Full, true));

    private string Problem(bool inside = true) => TrustedPlace.Problem(Vlc, inside, p => special.GetValueOrDefault(p) ?? Good);

    [Fact]
    public void A_folder_as_in_program_files_passes() => Assert.Null(Problem());

    /// <summary>C:\VLC gets this from C:\: everybody who is signed in may change it.</summary>
    [Theory]
    [InlineData(SignedIn, Modify)]
    [InlineData(Users, Write)]
    [InlineData(Users, MakeFolder)]
    [InlineData(Person, Full)]
    [InlineData(Users, 0x00040000u)]
    [InlineData(Users, 0x40000000u)]
    [InlineData(Users, 0x10000000u)]
    public void A_place_that_somebody_else_can_change_is_refused_wherever_it_is(string sid, uint rights)
    {
        foreach (string place in new[] { Vlc, Path.Combine(Vlc, "plugins"), Path.Combine(Vlc, "plugins", "demux"), Path.Combine(Vlc, "plugins", "demux", "a.dll") })
        {
            special.Clear();
            special[place] = Of(Admins, (Admins, Full, false), (sid, rights, false));
            Assert.Equal(place + " can be changed without administrator permission", Problem());
        }
    }

    [Fact]
    public void An_owner_who_is_no_administrator_is_refused()
    {
        special[Path.Combine(Vlc, "plugins")] = Of(Person, (Admins, Full, false));
        Assert.EndsWith("belongs to an account that is no administrator", Problem(), StringComparison.Ordinal);
        special.Clear();
        special[root] = Of(Person, (Admins, Full, false));
        Assert.StartsWith(root + " belongs", Problem(), StringComparison.Ordinal);
    }

    /// <summary>In C:\ everybody may make a folder, but not take Program Files away; whoever may do that puts another folder in its place.</summary>
    [Fact]
    public void Of_a_folder_above_only_the_right_to_replace_counts()
    {
        special[root] = Of(Admins, (SignedIn, MakeFolder, false), (SignedIn, Modify, true));
        Assert.Null(Problem());
        foreach (uint rights in new[] { 0x40u, 0x10000u, 0x40000u, 0x80000u })
        {
            special[root] = Of(Admins, (SignedIn, rights, false));
            Assert.StartsWith(root + " can be changed", Problem(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_link_is_refused_in_the_folder_and_above_it()
    {
        string demux = Path.Combine(Vlc, "plugins", "demux"), elsewhere = Path.Combine(root, "elsewhere");
        Directory.Move(demux, elsewhere);
        TestLinks.Folder(demux, elsewhere);
        try
        {
            Assert.Equal(demux + " is a link", Problem());
            Assert.Null(Problem(inside: false));
            Assert.Equal(demux + " is a link", TrustedPlace.Problem(Path.Combine(demux, "a.dll"), false, _ => Good));
        }
        finally { Directory.Delete(demux); }
    }

    /// <summary>The real permissions, where there are any: the folder of Windows passes, and one of this account does not.</summary>
    [WindowsFact("the permissions of NTFS")]
    public void The_permissions_of_windows_itself_are_read()
    {
        Assert.Null(TrustedPlace.Problem(Path.Combine(Environment.SystemDirectory, "cmd.exe"), false));
        Assert.Null(TrustedPlace.Problem(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), false));
        Assert.NotNull(TrustedPlace.Problem(root, false));
    }
}
