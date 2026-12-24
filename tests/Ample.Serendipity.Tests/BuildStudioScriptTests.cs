using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The script that stages the native Studio for the installer never removes a folder that holds something it did not make. Only its checks run here (-CheckOnly, or a refusal): nothing is published.
/// </summary>
public sealed class BuildStudioScriptTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "serendipity-stage-" + Guid.NewGuid().ToString("N")[..8]);

    public BuildStudioScriptTests() => Directory.CreateDirectory(root);

    public void Dispose() => Directory.Delete(root, recursive: true);

    private static (int Code, string Text) Run(params string[] arguments) => Run([], arguments);

    private static (int Code, string Text) Run((string Name, string? Value)[] environment, params string[] arguments)
    {
        string script = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "install", "msi", "build-studio.ps1");
        ProcessStartInfo info = new("pwsh") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach ((string name, string? value) in environment) info.Environment[name] = value;
        foreach (string item in new[] { "-NoProfile", "-NonInteractive", "-File", script }.Concat(arguments)) info.ArgumentList.Add(item);
        try
        {
            using Process process = Process.Start(info)!;
            Task<string> error = process.StandardError.ReadToEndAsync();
            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            // a console colours an error and breaks its message over several lines, each after a "|": compare the plain words
            string text = Regex.Replace(output + error.Result, "\u001b\\[[0-9;]*m", string.Empty);
            return (process.ExitCode, Regex.Replace(text, @"[\s|]+", " "));
        }
        catch (Win32Exception e)
        {
            throw new InvalidOperationException("PowerShell 7 (pwsh) could not start; PwshFact should have skipped this test", e);
        }
    }

    private string Sentinel(string name)
    {
        string folder = Path.Combine(root, name);
        Directory.CreateDirectory(Path.Combine(folder, "valuable"));
        File.WriteAllText(Path.Combine(folder, "valuable", "sentinel.txt"), "keep me");
        return folder;
    }

    private static void StillThere(string folder) => Assert.Equal("keep me", File.ReadAllText(Path.Combine(folder, "valuable", "sentinel.txt")));

    [PwshFact("the script under test is a PowerShell 7 script")]
    public void A_folder_with_something_in_it_is_refused_and_everything_in_it_survives()
    {
        string folder = Sentinel("mine");
        (int Code, string Text) plain = Run("-Out", folder);
        Assert.NotEqual(0, plain.Code);
        Assert.Contains("not empty", plain.Text, StringComparison.Ordinal);
        StillThere(folder);
        Assert.NotEqual(0, Run("-Out", folder, "-CheckOnly").Code);
        StillThere(folder);
    }

    [PwshFact("the script under test is a PowerShell 7 script")]
    public void Replace_does_not_help_for_a_folder_the_script_did_not_make()
    {
        string folder = Sentinel("mine");
        (int Code, string Text) replace = Run("-Out", folder, "-Replace");
        Assert.NotEqual(0, replace.Code);
        Assert.Contains("was not made by this script", replace.Text, StringComparison.Ordinal);
        StillThere(folder);
    }

    [PwshFact("the script under test is a PowerShell 7 script")]
    public void A_new_folder_and_an_empty_one_are_fine_and_so_is_a_replace_of_a_folder_with_the_marker()
    {
        (int Code, string Text) fresh = Run("-Out", Path.Combine(root, "new"), "-CheckOnly");
        Assert.Equal(0, fresh.Code);
        string empty = Path.Combine(root, "empty");
        Directory.CreateDirectory(empty);
        Assert.Equal(0, Run("-Out", empty, "-CheckOnly").Code);
        string made = Sentinel("made-before");
        File.WriteAllText(Path.Combine(made, ".stairway-staging"), "made by the script");
        Assert.NotEqual(0, Run("-Out", made, "-CheckOnly").Code);   // without -Replace it still refuses
        Assert.Equal(0, Run("-Out", made, "-Replace", "-CheckOnly").Code);
        StillThere(made);   // -CheckOnly changes nothing
    }

    [PwshFact("the script under test is a PowerShell 7 script")]
    public void A_drive_a_profile_and_the_repository_are_never_an_output_folder()
    {
        (int Code, string Text) drive = Run("-Out", Path.GetPathRoot(root)!, "-CheckOnly");
        Assert.NotEqual(0, drive.Code);
        Assert.NotEqual(0, Run("-Out", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "-CheckOnly").Code);
        Assert.NotEqual(0, Run("-Out", global::Ample.Testing.RepoRoot.Folder, "-CheckOnly").Code);
        Assert.NotEqual(0, Run("-Out", Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src"), "-Replace", "-CheckOnly").Code);   // not empty and no marker
        Assert.NotEqual(0, Run("-Out", Path.GetDirectoryName(global::Ample.Testing.RepoRoot.Folder)!, "-CheckOnly").Code);   // a folder around the repository
    }

    [PwshFact("the script under test is a PowerShell 7 script")]
    public void A_link_is_never_an_output_folder_and_what_it_points_to_survives()
    {
        string target = Sentinel("target");
        string link = Path.Combine(root, "link");
        Assert.True(FileKindsTests.MakeJunction(link, target), "the junction could not be made");
        try
        {
            File.WriteAllText(Path.Combine(link, ".stairway-staging"), "made by the script");   // even with the marker inside, a link is not replaced
            (int Code, string Text) refused = Run("-Out", link, "-Replace", "-CheckOnly");
            Assert.NotEqual(0, refused.Code);
            Assert.Contains("is a link", refused.Text, StringComparison.Ordinal);
            StillThere(target);
        }
        finally
        {
            Directory.Delete(link, recursive: false);   // the link only: the clean-up of the test must not walk through it
        }
    }

    [PwshFact("the script under test is a PowerShell 7 script")]
    public void A_file_that_is_put_into_the_output_folder_during_the_build_is_not_removed()
    {
        // a stand-in for dotnet that makes the files the script asks for and, meanwhile, someone puts a file into the (still empty) output folder
        string fake = Path.Combine(root, "fake");
        Directory.CreateDirectory(fake);
        File.WriteAllText(
            Path.Combine(fake, "dotnet.cmd"),
            """
            @echo off
            setlocal enabledelayedexpansion
            set "next="
            for %%a in (%*) do (
              if "!next!"=="1" set "dest=%%~a" & set "next="
              if "%%~a"=="-o" set "next=1"
            )
            mkdir "!dest!" 2>nul
            for %%f in (Ample.Serendipity.exe Ample.Serendipity.dll libmp3lame.64.dll NAudio.Lame.dll) do echo x> "!dest!\%%f"
            echo !dest!| findstr /i "plugin-glue" >nul && echo x> "!dest!\ample-plugin-glue.exe"
            echo precious> "%RACE_FILE%"
            exit /b 0
            """);
        string output = Path.Combine(root, "out-race");
        Directory.CreateDirectory(output);
        (int Code, string Text) raced = Run(
                [("PATH", fake + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH")), ("RACE_FILE", Path.Combine(output, "precious.txt"))],
                "-Out",
                output);

        Assert.NotEqual(0, raced.Code);
        Assert.Contains("not empty", raced.Text, StringComparison.Ordinal);
        Assert.Equal("precious", File.ReadAllText(Path.Combine(output, "precious.txt")).Trim());
        Assert.DoesNotContain(Directory.GetDirectories(root), folder => Path.GetFileName(folder).StartsWith(".serendipity-build-", StringComparison.Ordinal));   // the half-made build is gone
    }

    [PwshFact("the script under test is a PowerShell 7 script")]
    public void A_link_inside_an_otherwise_valid_output_folder_is_refused_and_what_it_points_to_survives()
    {
        string target = Sentinel("target");
        string made = Sentinel("made-before");
        File.WriteAllText(Path.Combine(made, ".stairway-staging"), "made by the script");
        string link = Path.Combine(made, "inner-link");
        Assert.True(FileKindsTests.MakeJunction(link, target), "the junction could not be made");
        try
        {
            (int Code, string Text) refused = Run("-Out", made, "-Replace", "-CheckOnly");
            Assert.NotEqual(0, refused.Code);
            Assert.Contains("holds a link", refused.Text, StringComparison.Ordinal);
            StillThere(target);
            StillThere(made);
        }
        finally
        {
            Directory.Delete(link, recursive: false);   // the link only
        }
    }

    [PwshFact("the script under test is a PowerShell 7 script")]
    public async Task A_relative_output_folder_is_taken_from_the_PowerShell_location_not_from_the_process_folder()
    {
        string script = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "install", "msi", "build-studio.ps1");
        string where = Path.GetFullPath(Path.Combine(root, "elsewhere"));
        Directory.CreateDirectory(where);
        ProcessStartInfo info = new("pwsh") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        info.Environment["STAGE_WHERE"] = where;
        info.Environment["STAGE_SCRIPT"] = script;
        string command = "Set-Location -LiteralPath $env:STAGE_WHERE; & $env:STAGE_SCRIPT -Out rel-out -CheckOnly";
        foreach (string item in new[] { "-NoProfile", "-NonInteractive", "-Command", command }) info.ArgumentList.Add(item);
        string text;
        int code;
        try
        {
            using Process process = Process.Start(info)!;
            Task<string> error = process.StandardError.ReadToEndAsync();
            string output = await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();
            code = process.ExitCode;
            text = output + await error;
        }
        catch (Win32Exception e)
        {
            throw new InvalidOperationException("PowerShell 7 (pwsh) could not start; PwshFact should have skipped this test", e);
        }

        Assert.Equal(0, code);
        Assert.Contains(Path.Combine(where, "rel-out"), text, StringComparison.OrdinalIgnoreCase);
        Assert.False(Directory.Exists(Path.Combine(where, "rel-out")));   // -CheckOnly makes nothing
    }

    [Fact]
    public void The_script_demands_PowerShell_7()
    {
        string text = File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "install", "msi", "build-studio.ps1"));
        Assert.Contains("\n#Requires -Version 7.0\n", "\n" + text.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    // a stand-in for dotnet that only makes the files the script asks for
    private string FakeDotnet()
    {
        string fake = Path.Combine(root, "fake");
        Directory.CreateDirectory(fake);
        File.WriteAllText(
            Path.Combine(fake, "dotnet.cmd"),
            """
            @echo off
            setlocal enabledelayedexpansion
            set "next="
            for %%a in (%*) do (
              if "!next!"=="1" set "dest=%%~a" & set "next="
              if "%%~a"=="-o" set "next=1"
            )
            mkdir "!dest!" 2>nul
            for %%f in (Ample.Serendipity.exe Ample.Serendipity.dll libmp3lame.64.dll NAudio.Lame.dll) do echo x> "!dest!\%%f"
            echo !dest!| findstr /i "plugin-glue" >nul && echo x> "!dest!\ample-plugin-glue.exe"
            exit /b 0
            """);
        return fake;
    }

    private (string Name, string? Value)[] FakePath() => [("PATH", FakeDotnet() + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"))];

    private static bool LeftOver(string parent) => Directory.GetDirectories(parent).Any(folder =>
        Path.GetFileName(folder).StartsWith(".serendipity-build-", StringComparison.Ordinal) || Path.GetFileName(folder).StartsWith(".serendipity-old-", StringComparison.Ordinal));

    [PwshFact("the script under test is a PowerShell 7 script")]
    public void A_failed_replace_leaves_the_old_folder_complete_and_no_half_made_folder()
    {
        string output = Path.Combine(root, "out-locked");
        Directory.CreateDirectory(Path.Combine(output, "sub"));
        File.WriteAllText(Path.Combine(output, ".stairway-staging"), "made by the script");
        File.WriteAllText(Path.Combine(output, "first.txt"), "one");
        File.WriteAllText(Path.Combine(output, "sub", "inner.txt"), "two");
        File.WriteAllText(Path.Combine(output, "z-locked.txt"), "three");   // sorts last: a removal that goes in order has deleted the rest before it reaches this file
        using FileStream held = new(Path.Combine(output, "z-locked.txt"), FileMode.Open, FileAccess.Read, FileShare.None);   // a program still running from the folder
        (int Code, string Text) failed = Run(FakePath(), "-Out", output, "-Replace");
        Assert.NotEqual(0, failed.Code);
        Assert.Equal("one", File.ReadAllText(Path.Combine(output, "first.txt")));
        Assert.True(File.Exists(Path.Combine(output, ".stairway-staging")));
        Assert.Equal("two", File.ReadAllText(Path.Combine(output, "sub", "inner.txt")));
        Assert.False(File.Exists(Path.Combine(output, "Ample.Serendipity.exe")));   // the new build did not get in
        held.Dispose();
        Assert.Equal("two", File.ReadAllText(Path.Combine(output, "sub", "inner.txt")));
        Assert.Equal("three", File.ReadAllText(Path.Combine(output, "z-locked.txt")));
        Assert.False(LeftOver(root), "no .serendipity-build-* or .serendipity-old-* folder is left");
    }

    [PwshFact("the script under test is a PowerShell 7 script")]
    public void A_replace_puts_the_new_build_in_place_and_leaves_nothing_behind()
    {
        string output = Path.Combine(root, "out-replace");
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, ".stairway-staging"), "made by the script");
        File.WriteAllText(Path.Combine(output, "old.txt"), "old");
        (int Code, string Text) done = Run(FakePath(), "-Out", output, "-Replace");
        Assert.True(done.Code == 0, done.Text);
        Assert.True(File.Exists(Path.Combine(output, "Ample.Serendipity.exe")));
        Assert.True(File.Exists(Path.Combine(output, ".stairway-staging")));
        Assert.False(File.Exists(Path.Combine(output, "old.txt")));
        Assert.False(LeftOver(root));
    }
}
