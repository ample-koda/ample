using System.Globalization;
using System.IO;
using System.Windows.Input;
using System.Windows.Threading;
using Ample.Engine.Engine;

namespace Ample.Serendipity;

/// <summary>The memory of a build goes back to Windows once the Studio is idle (<see cref="AfterBuildRelief"/> says when, <see cref="MemoryRelief"/> what).</summary>
public partial class MainWindow
{
    private const long LongestMemoryLog = 256 * 1024;
    // above this a short rest is enough for the clean-up: from the size at which it runs at all (a song of 87 blocks stood at 2.3 GB, 2026-12-25)
    private static readonly long LargeStudio = ReliefRule.StudioAfterBuild.Limit;

    private static readonly TimeSpan BetweenLooks = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan BetweenWaitLines = TimeSpan.FromMinutes(5);
    // the last looks before the pause count a note played in this time too, not only a key still held
    private static readonly TimeSpan JustPlayed = TimeSpan.FromSeconds(1);

    private AfterBuildRelief? relief;
    private DispatcherTimer? reliefTimer;
    private DateTime lastInput;
    private DateTime lastWaitLine;

    private void WireMemoryRelief()
    {
        if (PictureRun) return;
        relief = new AfterBuildRelief(WhatGoesOn, TimeProvider.System, () => PrivateBytes() >= LargeStudio);
        reliefTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = BetweenLooks };
        reliefTimer.Tick += (_, _) => LookAtMemory();
        Action ended = () => Dispatcher.BeginInvoke(MemoryMayBeFreed);
        PreProcessInputEventHandler input = (_, e) =>
        {
            if (e.StagingItem.Input is KeyEventArgs or MouseButtonEventArgs or MouseWheelEventArgs or StylusDownEventArgs or TouchEventArgs) lastInput = DateTime.UtcNow;
        };
        StudioActivity.Shared.BuildEnded += ended;
        InputManager.Current.PreProcessInput += input;
        Closed += (_, _) =>
        {
            StudioActivity.Shared.BuildEnded -= ended;
            InputManager.Current.PreProcessInput -= input;
            reliefTimer.Stop();
        };
    }

    private void MemoryMayBeFreed()
    {
        relief?.Ended();
        reliefTimer?.Start();
    }

    // a click or a key counts since the look before this one; the quiet time itself is counted by the relief (counted here too it took twice as long, 2026-12-25)
    private string? WhatGoesOn() =>
        StudioActivity.Shared.Now(AfterBuildRelief.Quiet)
        ?? (Mouse.LeftButton == MouseButtonState.Pressed || DateTime.UtcNow - lastInput < BetweenLooks * 1.5 ? "input" : null);

    private static long PrivateBytes()
    {
        using System.Diagnostics.Process self = System.Diagnostics.Process.GetCurrentProcess();
        return self.PrivateMemorySize64;
    }

    private void LookAtMemory()
    {
        if (relief is not { } waiting) return;
        bool now = waiting.Look();
        if (!waiting.Waiting) reliefTimer?.Stop();
        if (!now)
        {
            LogWait(waiting);
            return;
        }

        // fire-and-forget-ok: a clean-up nobody waits for; what it did is a line in memory.log, and without it the memory stays as it was
        _ = Task.Run(() =>
        {
            static bool Quiet() => StudioActivity.Shared.Now(JustPlayed) is null;
            if (!Quiet())
            {
                Dispatcher.BeginInvoke(MemoryMayBeFreed);   // something started since the look: later
                return;
            }

            if (MemoryRelief.Shared.CollectWhenLarge(ReliefRule.StudioAfterBuild, Quiet) is { } done) LogRelief(done);
            else if (!Quiet()) Dispatcher.BeginInvoke(MemoryMayBeFreed);   // it started while the caches were let go: later
        });
    }

    private static long Mb(long bytes) => bytes / (1024 * 1024);

    // a Studio that stays large says why: what the clean-up waits for, at most once in five minutes
    private void LogWait(AfterBuildRelief waiting)
    {
        if (waiting.HeldBy is not { } by || waiting.Waited < AfterBuildRelief.Patience || DateTime.UtcNow - lastWaitLine < BetweenWaitLines) return;
        lastWaitLine = DateTime.UtcNow;
        string line = string.Create(
            CultureInfo.InvariantCulture,
            $"{DateTime.Now:s} the clean-up waits {waiting.Waited.TotalMinutes:0} min, held by {by}: private {Mb(PrivateBytes())} MB{Environment.NewLine}");
        // fire-and-forget-ok: a line in a log, off the thread of the window
        _ = Task.Run(() => AppendMemoryLog(line));
    }

    private static void LogRelief(ReliefReport done)
    {
        string line = string.Create(
            CultureInfo.InvariantCulture,
            $"{DateTime.Now:s} after a build: private {Mb(done.PrivateBefore)} -> {Mb(done.PrivateAfter)} MB, managed {Mb(done.HeapBefore)} -> {Mb(done.HeapAfter)} MB, "
            + $"scratch pool {Mb(done.ScratchFreed)} MB, inputs of builds {Mb(done.InputsFreed)} MB, pause {done.Pause.TotalMilliseconds:0} ms{Environment.NewLine}");
        AppendMemoryLog(line);
    }

    private static void AppendMemoryLog(string line)
    {
        try
        {
            string file = Path.Combine(Path.GetDirectoryName(StudioSettings.DefaultPath)!, "memory.log");
            if (File.Exists(file) && new FileInfo(file).Length > LongestMemoryLog) File.Delete(file);
            File.AppendAllText(file, line);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // no log line; the memory is freed all the same
        }
    }
}
