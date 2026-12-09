using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace Ample.Stairway.Tests;

/// <summary>
/// The script that stages the native Studio for the installer never removes a folder that holds something it did not make. Only its checks run here (-CheckOnly, or a refusal): nothing is published.
/// </summary>
public sealed class BuildStudioScriptTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "stairway-stage-" + Guid.NewGuid().ToString("N")[..8]);

    public BuildStudioScriptTests() => Directory.CreateDirectory(root);

    public void Dispose() => Directory.Delete(root, recursive: true);

    private static (int Code, string Text)? Run(params string[] arguments) => Run([], arguments);

    private static (int Code, string Text)? Run((string Name, string? Value)[] environment, params string[] arguments)
    {
        string script = Path.Combine(StudioSession.FindAmpleRoot(), "install", "msi", "build-studio.ps1");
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
        catch (Win32Exception)
        {
            return null;   // no PowerShell 7 here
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

    [Fact]
    public void A_folder_with_something_in_it_is_refused_and_everything_in_it_survives()
    {
        string folder = Sentinel("mine");
        if (Run("-Out", folder) is not { } plain) return;
        Assert.NotEqual(0, plain.Code);
        Assert.Contains("not empty", plain.Text, StringComparison.Ordinal);
        StillThere(folder);
        Assert.NotEqual(0, Run("-Out", folder, "-CheckOnly")!.Value.Code);
        StillThere(folder);
    }

    [Fact]
    public void Replace_does_not_help_for_a_folder_the_script_did_not_make()
    {
        string folder = Sentinel("mine");
        if (Run("-Out", folder, "-Replace") is not { } replace) return;
        Assert.NotEqual(0, replace.Code);
        Assert.Contains("was not made by this script", replace.Text, StringComparison.Ordinal);
        StillThere(folder);
    }

    [Fact]
    public void A_new_folder_and_an_empty_one_are_fine_and_so_is_a_replace_of_a_folder_with_the_marker()
    {
        if (Run("-Out", Path.Combine(root, "new"), "-CheckOnly") is not { } fresh) return;
        Assert.Equal(0, fresh.Code);
        string empty = Path.Combine(root, "empty");
        Directory.CreateDirectory(empty);
        Assert.Equal(0, Run("-Out", empty, "-CheckOnly")!.Value.Code);
        string made = Sentinel("made-before");
        File.WriteAllText(Path.Combine(made, ".stairway-staging"), "made by the script");
        Assert.NotEqual(0, Run("-Out", made, "-CheckOnly")!.Value.Code);   // without -Replace it still refuses
        Assert.Equal(0, Run("-Out", made, "-Replace", "-CheckOnly")!.Value.Code);
        StillThere(made);   // -CheckOnly changes nothing
    }

    [Fact]
    public void A_drive_a_profile_and_the_repository_are_never_an_output_folder()
    {
        if (Run("-Out", Path.GetPathRoot(root)!, "-CheckOnly") is not { } drive) return;
        Assert.NotEqual(0, drive.Code);
        Assert.NotEqual(0, Run("-Out", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "-CheckOnly")!.Value.Code);
        Assert.NotEqual(0, Run("-Out", StudioSession.FindAmpleRoot(), "-CheckOnly")!.Value.Code);
        Assert.NotEqual(0, Run("-Out", Path.Combine(StudioSession.FindAmpleRoot(), "src"), "-Replace", "-CheckOnly")!.Value.Code);   // not empty and no marker
        Assert.NotEqual(0, Run("-Out", Path.GetDirectoryName(StudioSession.FindAmpleRoot())!, "-CheckOnly")!.Value.Code);   // a folder around the repository
    }

    [Fact]
    public void A_link_is_never_an_output_folder_and_what_it_points_to_survives()
    {
        string target = Sentinel("target");
        string link = Path.Combine(root, "link");
        if (!FileKindsTests.MakeJunction(link, target)) return;   // no pwsh here: nothing to check
        try
        {
            File.WriteAllText(Path.Combine(link, ".stairway-staging"), "made by the script");   // even with the marker inside, a link is not replaced
            if (Run("-Out", link, "-Replace", "-CheckOnly") is not { } refused) return;
            Assert.NotEqual(0, refused.Code);
            Assert.Contains("is a link", refused.Text, StringComparison.Ordinal);
            StillThere(target);
        }
        finally
        {
            Directory.Delete(link, recursive: false);   // the link only: the clean-up of the test must not walk through it
        }
    }

    [Fact]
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
            for %%f in (Ample.Stairway.exe Ample.Stairway.dll libmp3lame.64.dll NAudio.Lame.dll) do echo x> "!dest!\%%f"
            echo precious> "%RACE_FILE%"
            exit /b 0
            """);
        string output = Path.Combine(root, "out-race");
        Directory.CreateDirectory(output);
        if (Run(
                [("PATH", fake + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH")), ("RACE_FILE", Path.Combine(output, "precious.txt"))],
                "-Out",
                output) is not { } raced)
        {
            return;
        }

        Assert.NotEqual(0, raced.Code);
        Assert.Contains("not empty", raced.Text, StringComparison.Ordinal);
        Assert.Equal("precious", File.ReadAllText(Path.Combine(output, "precious.txt")).Trim());
        Assert.DoesNotContain(Directory.GetDirectories(root), folder => Path.GetFileName(folder).StartsWith(".stairway-build-", StringComparison.Ordinal));   // the half-made build is gone
    }

    [Fact]
    public void A_link_inside_an_otherwise_valid_output_folder_is_refused_and_what_it_points_to_survives()
    {
        string target = Sentinel("target");
        string made = Sentinel("made-before");
        File.WriteAllText(Path.Combine(made, ".stairway-staging"), "made by the script");
        string link = Path.Combine(made, "inner-link");
        if (!FileKindsTests.MakeJunction(link, target)) return;   // no pwsh here: nothing to check
        try
        {
            if (Run("-Out", made, "-Replace", "-CheckOnly") is not { } refused) return;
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

    [Fact]
    public async Task A_relative_output_folder_is_taken_from_the_PowerShell_location_not_from_the_process_folder()
    {
        string script = Path.Combine(StudioSession.FindAmpleRoot(), "install", "msi", "build-studio.ps1");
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
        catch (Win32Exception)
        {
            return;   // no PowerShell 7 here
        }

        Assert.Equal(0, code);
        Assert.Contains(Path.Combine(where, "rel-out"), text, StringComparison.OrdinalIgnoreCase);
        Assert.False(Directory.Exists(Path.Combine(where, "rel-out")));   // -CheckOnly makes nothing
    }

    [Fact]
    public void The_script_demands_PowerShell_7()
    {
        string text = File.ReadAllText(Path.Combine(StudioSession.FindAmpleRoot(), "install", "msi", "build-studio.ps1"));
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
            for %%f in (Ample.Stairway.exe Ample.Stairway.dll libmp3lame.64.dll NAudio.Lame.dll) do echo x> "!dest!\%%f"
            exit /b 0
            """);
        return fake;
    }

    private (string Name, string? Value)[] FakePath() => [("PATH", FakeDotnet() + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"))];

    private static bool LeftOver(string parent) => Directory.GetDirectories(parent).Any(folder =>
        Path.GetFileName(folder).StartsWith(".stairway-build-", StringComparison.Ordinal) || Path.GetFileName(folder).StartsWith(".stairway-old-", StringComparison.Ordinal));

    [Fact]
    public void A_failed_replace_leaves_the_old_folder_complete_and_no_half_made_folder()
    {
        string output = Path.Combine(root, "out-locked");
        Directory.CreateDirectory(Path.Combine(output, "sub"));
        File.WriteAllText(Path.Combine(output, ".stairway-staging"), "made by the script");
        File.WriteAllText(Path.Combine(output, "first.txt"), "one");
        File.WriteAllText(Path.Combine(output, "sub", "inner.txt"), "two");
        File.WriteAllText(Path.Combine(output, "z-locked.txt"), "three");   // sorts last: a removal that goes in order has deleted the rest before it reaches this file
        using FileStream held = new(Path.Combine(output, "z-locked.txt"), FileMode.Open, FileAccess.Read, FileShare.None);   // a program still running from the folder
        if (Run(FakePath(), "-Out", output, "-Replace") is not { } failed) return;
        Assert.NotEqual(0, failed.Code);
        Assert.Equal("one", File.ReadAllText(Path.Combine(output, "first.txt")));
        Assert.True(File.Exists(Path.Combine(output, ".stairway-staging")));
        Assert.Equal("two", File.ReadAllText(Path.Combine(output, "sub", "inner.txt")));
        Assert.False(File.Exists(Path.Combine(output, "Ample.Stairway.exe")));   // the new build did not get in
        held.Dispose();
        Assert.Equal("two", File.ReadAllText(Path.Combine(output, "sub", "inner.txt")));
        Assert.Equal("three", File.ReadAllText(Path.Combine(output, "z-locked.txt")));
        Assert.False(LeftOver(root), "no .stairway-build-* or .stairway-old-* folder is left");
    }

    [Fact]
    public void A_replace_puts_the_new_build_in_place_and_leaves_nothing_behind()
    {
        string output = Path.Combine(root, "out-replace");
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, ".stairway-staging"), "made by the script");
        File.WriteAllText(Path.Combine(output, "old.txt"), "old");
        if (Run(FakePath(), "-Out", output, "-Replace") is not { } done) return;
        Assert.True(done.Code == 0, done.Text);
        Assert.True(File.Exists(Path.Combine(output, "Ample.Stairway.exe")));
        Assert.True(File.Exists(Path.Combine(output, ".stairway-staging")));
        Assert.False(File.Exists(Path.Combine(output, "old.txt")));
        Assert.False(LeftOver(root));
    }
}
