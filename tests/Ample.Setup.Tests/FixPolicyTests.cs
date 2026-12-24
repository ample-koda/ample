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
    [InlineData("vlc-path", "user", null, true)]
    [InlineData("vlc-path", "user", "machine", false)]
    [InlineData("vlc-path", "C:/x", null, false)]
    [InlineData("vlc-system", "vlc-x64", "machine", true)]
    [InlineData("vlc-system", "vlc-x86", "machine", true)]
    [InlineData("vlc-system-remove", "vlc-x64", "machine", true)]
    [InlineData("vlc-system", "vlc-x64", "user", false)]
    [InlineData("vlc-system", "vlc-arm64", "machine", false)]
    [InlineData("vlc-system", "C:/Program Files/VideoLAN/VLC", "machine", false)]
    [InlineData("vlc-system", "vlc-x64 --x", "machine", false)]
    public void A_fix_is_a_known_kind_with_a_plain_id_and_a_known_scope(string kind, string id, string scope, bool allowed) =>
        Assert.Equal(allowed, FixPolicy.CheckFix(kind, id, scope) is null);

    [Fact]
    public void An_id_that_is_too_long_or_not_ascii_is_refused()
    {
        Assert.False(FixPolicy.IsPlainId(new string('a', 101)));
        Assert.True(FixPolicy.IsPlainId(new string('a', 100)));
        Assert.False(FixPolicy.IsPlainId("p\u00E4ck"));
        Assert.False(FixPolicy.IsPlainId(null!));
    }

    /// <summary>Security finding 179: with administrator rights only the steps that need them, and never a step that starts ample.exe.</summary>
    [Theory]
    [InlineData("winget", "Microsoft.DotNet.DesktopRuntime.9", "machine", true)]
    [InlineData("vlc-system", "vlc-x64", "machine", true)]
    [InlineData("vlc-system-remove", "vlc-x86", "machine", true)]
    [InlineData("winget", "Microsoft.DotNet.DesktopRuntime.9", "user", false)]
    [InlineData("winget", "Some.Other.Package", "machine", false)]
    [InlineData("pack", "musescore-general", "machine", false)]
    [InlineData("pack-remove", "koda-browser", "machine", false)]
    [InlineData("vlc-path", "user", "", false)]
    [InlineData("vlc-system", "vlc-arm64", "machine", false)]
    public void The_elevated_copy_takes_only_the_steps_that_need_an_administrator(string kind, string id, string scope, bool allowed) =>
        Assert.Equal(allowed, FixPolicy.CheckElevated(kind, id, scope) is null);

    [Fact]
    public void The_elevated_copy_starts_the_newest_winget_of_windows_itself()
    {
        string apps = Directory.CreateTempSubdirectory("ample-apps-").FullName;
        try
        {
            Assert.Null(FixPolicy.SystemWinget(apps, "x64"));
            foreach (string name in new[]
            {
                "Microsoft.DesktopAppInstaller_1.9.25200.0_x64__8wekyb3d8bbwe", "Microsoft.DesktopAppInstaller_1.24.100.0_x64__8wekyb3d8bbwe",
                "Microsoft.DesktopAppInstaller_1.30.0.0_arm64__8wekyb3d8bbwe", "Microsoft.DesktopAppInstaller_9.0.0.0_x64__evilpublisher",
                "Microsoft.DesktopAppInstaller_x_x64__8wekyb3d8bbwe", "Microsoft.DesktopAppInstaller_x64__8wekyb3d8bbwe",
            })
            {
                Directory.CreateDirectory(Path.Combine(apps, name));
                File.WriteAllText(Path.Combine(apps, name, "winget.exe"), "x");
            }

            Directory.CreateDirectory(Path.Combine(apps, "Microsoft.DesktopAppInstaller_2.0.0.0_x64__8wekyb3d8bbwe"));   // newer, but without the program
            Assert.Equal(Path.Combine(apps, "Microsoft.DesktopAppInstaller_1.24.100.0_x64__8wekyb3d8bbwe", "winget.exe"), FixPolicy.SystemWinget(apps, "x64"));
            Assert.Null(FixPolicy.SystemWinget(apps, "x86"));
        }
        finally
        {
            Directory.Delete(apps, true);
        }
    }

    /// <summary>A program with administrator rights sees no variable that a program of the person can set, such as the plugin folder that AMPLE itself puts in one.</summary>
    [Fact]
    public void A_program_that_starts_with_administrator_rights_gets_no_variable_of_the_person()
    {
        System.Diagnostics.ProcessStartInfo start = new("x");
        start.EnvironmentVariables["VLC_PLUGIN_PATH"] = "somewhere";
        FixPolicy.UseCleanEnvironment(start);
        IEnumerable<string> names = start.EnvironmentVariables.Keys.Cast<string>().Order(StringComparer.OrdinalIgnoreCase);
        Assert.Equal(["PATH", "SystemRoot", "TEMP", "TMP", "windir"], names, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void Winget_looks_only_in_its_own_source()
    {
        string arguments = FixPolicy.WingetArguments(FixPolicy.MachinePackage, "machine");
        Assert.StartsWith("install --id Microsoft.DotNet.DesktopRuntime.9 --exact --source winget --scope machine ", arguments, StringComparison.Ordinal);
    }
}
