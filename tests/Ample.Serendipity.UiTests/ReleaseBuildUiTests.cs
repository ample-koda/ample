using System.Diagnostics;
using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// The release build of the Studio (built without <c>-p:Experimental=true</c>, as the MSI does): Pulse is in it and can be chosen, Perform is not
/// (plan/native-studio-experimental.md). The other UI tests start the experimental build, so only this test sees what the release hides.
/// </summary>
[StudioCloses]
public sealed class ReleaseBuildUiTests(ReleaseBuild release) : IClassFixture<ReleaseBuild>
{
    [UiFact]
    public void The_release_build_shows_and_switches_to_Pulse_and_leaves_Perform_out()
    {
        // test-pattern-ok: a program file, which nobody writes
        string dll = File.ReadAllText(Path.Combine(release.Folder, "Ample.Serendipity.dll"), System.Text.Encoding.ASCII);
        Assert.DoesNotContain("PerformanceWindow", dll, StringComparison.Ordinal);

        using StudioApp studio = StudioApp.Start(exe: Path.Combine(release.Folder, "Ample.Serendipity.exe"));
        studio.WaitForTab("song.amplet");
        AutomationElement pulse = Retry.WhileNull(() => studio.Main.FindFirstDescendant(c => c.ByAutomationId("PulseModeButton")), TimeSpan.FromSeconds(10)).Result
            ?? throw new TimeoutException("no Pulse segment in the bar" + studio.Dump());
        UiAssert.True(!pulse.IsOffscreen && pulse.BoundingRectangle.Width > 0, "the Pulse segment is hidden" + studio.Dump());
        UiAssert.True(pulse.IsEnabled, "the Pulse segment is greyed");

        studio.Menu("Play", "Play mode", "Pulse");   // as a click on the segment (the Toggle pattern raises no Click)
        PulseIsOn(studio, pulse);

        studio.Menu("Play", "Play mode", "Build");
        studio.Menu("Play", "Play mode", "Next mode");
        studio.Menu("Play", "Play mode", "Next mode");   // Build, Fuse, Pulse
        PulseIsOn(studio, pulse);

        MenuItem play = studio.WaitFor("Play").AsMenuItem();
        play.Expand();
        Assert.DoesNotContain(play.Items, i => i.Name.StartsWith("Performance", StringComparison.Ordinal) && !i.IsOffscreen);
        play.Collapse();
    }

    private static readonly string[] ModeIds = ["BuildModeButton", "FuseModeButton", "PulseModeButton"];

    // the menu runs on the Studio's UI thread: the segment shows the new state a moment after Invoke returns
    private static void PulseIsOn(StudioApp studio, AutomationElement pulse)
    {
        bool on = Retry.WhileFalse(() => pulse.Patterns.Toggle.Pattern.ToggleState.Value == ToggleState.On, TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(100)).Result;
        UiAssert.True(on, "the Pulse segment is not on: " + string.Join(", ", ModeIds.Select(id => id + " " + StateOf(studio, id)))
            + ", status '" + studio.StatusText() + "'" + studio.Dump());
    }

    private static string StateOf(StudioApp studio, string id) =>
        studio.Main.FindFirstDescendant(c => c.ByAutomationId(id))?.Patterns.Toggle.PatternOrDefault?.ToggleState.Value.ToString() ?? "missing";
}

/// <summary>
/// The Studio built once per test run with <c>-c Release</c> and without the Experimental switch, into a temp folder. The build runs without MSBuild node reuse
/// and without the shared compiler, so no process outlives it; its output goes to a log file (no pipe that can fill or stay open); it has a hard limit of
/// 10 minutes, after which the process tree this build started is killed.
/// </summary>
public sealed class ReleaseBuild : IDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(10);
    private readonly string root = Path.Combine(Path.GetTempPath(), "ample-serendipity-release-" + Guid.NewGuid().ToString("N"));

    /// <summary>Initializes a new instance of the <see cref="ReleaseBuild"/> class; skipped (no build) when the UI tests do not run.</summary>
    public ReleaseBuild()
    {
        Folder = Path.Combine(root, "out");
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_UITESTS") != "1") return;
        Directory.CreateDirectory(root);
        string repository = StudioApp.FindRepositoryRoot();
        string log = Path.Combine(root, "build.log");
        ProcessStartInfo start = new("dotnet") { UseShellExecute = false, WorkingDirectory = repository };
        string[] arguments =
        [
            "build", Path.Combine(repository, "src", "Ample.Serendipity", "Ample.Serendipity.csproj"), "-c", "Release", "-o", Folder, "-nologo",
            "-nodeReuse:false", "-p:UseSharedCompilation=false", "-noConsoleLogger", "-fileLogger", "-fileLoggerParameters:LogFile=" + log + ";Verbosity=minimal",
        ];
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        using Process build = Process.Start(start) ?? throw new InvalidOperationException("dotnet did not start");
        if (!build.WaitForExit(Limit))
        {
            build.Kill(entireProcessTree: true);
            throw new TimeoutException($"the release build did not end in {Limit.TotalMinutes} minutes (killed): {Tail(log)}");
        }

        if (build.ExitCode != 0) throw new InvalidOperationException($"the release build failed (exit code {build.ExitCode}): {Tail(log)}");
    }

    /// <summary>Gets the folder with the built Studio.</summary>
    public string Folder { get; }

    /// <inheritdoc/>
    public void Dispose()
    {
        try
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a file still held by the closing Studio: the temp folder is left
        }
    }

    private static string Tail(string log) =>
        File.Exists(log) ? string.Join(Environment.NewLine, File.ReadLines(log).TakeLast(30)) : "no build log";
}
