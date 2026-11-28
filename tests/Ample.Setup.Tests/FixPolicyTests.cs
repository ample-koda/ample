namespace Ample.Setup.Tests;

/// <summary>The elevated copy of the wizard (administrator rights) takes only the shapes the wizard itself makes.</summary>
public class FixPolicyTests
{
    [Theory]
    [InlineData("winget", "Microsoft.DotNet.DesktopRuntime.9", "machine", true)]
    [InlineData("winget", "Microsoft.DotNet.DesktopRuntime.9", "user", true)]
    [InlineData("pack", "musescore-general", null, true)]
    [InlineData("pack-remove", "koda-browser", "", true)]
    [InlineData("shell", "calc", null, false)]
    [InlineData("", "x", null, false)]
    [InlineData("winget", "x --override \"calc\"", "machine", false)]
    [InlineData("winget", "--source evil", "machine", false)]
    [InlineData("winget", "a b", "machine", false)]
    [InlineData("winget", "a\"b", "machine", false)]
    [InlineData("winget", "", "machine", false)]
    [InlineData("pack", "-rf", null, false)]
    [InlineData("pack", "x&y", null, false)]
    [InlineData("winget", "ok.id", "system", false)]
    [InlineData("winget", "ok.id", "machine --x", false)]
    public void A_fix_is_a_known_kind_with_a_plain_id_and_a_known_scope(string kind, string id, string? scope, bool allowed) =>
        Assert.Equal(allowed, FixPolicy.CheckFix(kind, id, scope) is null);

    [Fact]
    public void An_id_that_is_too_long_or_not_ascii_is_refused()
    {
        Assert.False(FixPolicy.IsPlainId(new string('a', 101)));
        Assert.True(FixPolicy.IsPlainId(new string('a', 100)));
        Assert.False(FixPolicy.IsPlainId("p\u00E4ck"));
        Assert.False(FixPolicy.IsPlainId(null!));
    }

    [Fact]
    public void The_progress_file_must_be_one_the_wizard_made_in_the_temporary_folder()
    {
        string temp = Path.Combine(Path.GetTempPath(), "x-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            string good = Path.Combine(temp, "ample-setup-" + Guid.NewGuid().ToString("N") + ".progress");
            Assert.True(FixPolicy.IsOwnProgressFile(good, temp));
            Assert.False(FixPolicy.IsOwnProgressFile(Path.Combine(temp, "sub", "ample-setup-" + Guid.NewGuid().ToString("N") + ".progress"), temp));
            Assert.False(FixPolicy.IsOwnProgressFile(Path.Combine(temp, "..", "ample-setup-" + Guid.NewGuid().ToString("N") + ".progress"), temp));
            Assert.False(FixPolicy.IsOwnProgressFile(Path.Combine(temp, "ample-setup-short.progress"), temp));
            Assert.False(FixPolicy.IsOwnProgressFile(Path.Combine(temp, "ample-setup-" + Guid.NewGuid().ToString("N").ToUpperInvariant() + ".progress"), temp));
            Assert.False(FixPolicy.IsOwnProgressFile(Path.Combine(temp, "ample-setup-" + Guid.NewGuid().ToString("N") + ".txt"), temp));
            Assert.False(FixPolicy.IsOwnProgressFile(Path.Combine(Path.GetTempPath(), "other.progress"), temp));
            Assert.False(FixPolicy.IsOwnProgressFile(string.Empty, temp));
            Assert.False(FixPolicy.IsOwnProgressFile(null!, temp));
        }
        finally
        {
            Directory.Delete(temp, true);
        }
    }

    [Fact]
    public void The_program_is_only_the_ample_exe_next_to_the_wizard()
    {
        string folder = Path.Combine(Path.GetTempPath(), "x-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            Assert.Null(FixPolicy.TrustedAmple(folder));
            File.WriteAllText(Path.Combine(folder, "ample.exe"), "x");
            Assert.Equal(Path.Combine(folder, "ample.exe"), FixPolicy.TrustedAmple(folder));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void The_data_folder_is_an_absolute_path_without_quotes_or_control_characters()
    {
        string root = Path.GetFullPath(Path.GetTempPath());
        Assert.True(FixPolicy.IsPlainHome(Path.Combine(root, "ample")));
        Assert.False(FixPolicy.IsPlainHome("relative"));
        Assert.False(FixPolicy.IsPlainHome(string.Empty));
        Assert.False(FixPolicy.IsPlainHome(null!));
        Assert.False(FixPolicy.IsPlainHome(Path.Combine(root, "a\"b")));
        Assert.False(FixPolicy.IsPlainHome(Path.Combine(root, "a\nb")));
    }
}
