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

    private AfterBuildRelief? relief;
    private DispatcherTimer? reliefTimer;
    private DateTime lastInput;

    private void WireMemoryRelief()
    {
        if (PictureRun) return;
        relief = new AfterBuildRelief(WhatGoesOn, TimeProvider.System);
        reliefTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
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

    private string? WhatGoesOn() =>
        StudioActivity.Shared.Now(AfterBuildRelief.Quiet)
        ?? (Mouse.LeftButton == MouseButtonState.Pressed || DateTime.UtcNow - lastInput < AfterBuildRelief.Quiet ? "input" : null);

    private void LookAtMemory()
    {
        if (relief is not { } waiting) return;
        bool now = waiting.Look();
        if (!waiting.Waiting) reliefTimer?.Stop();
        if (!now) return;
        // fire-and-forget-ok: a clean-up nobody waits for; what it did is a line in memory.log, and without it the memory stays as it was
        _ = Task.Run(() =>
        {
            if (StudioActivity.Shared.Now(TimeSpan.Zero) is not null)
            {
                Dispatcher.BeginInvoke(MemoryMayBeFreed);   // something started since the look: later
                return;
            }

            if (MemoryRelief.Shared.CollectWhenLarge(ReliefRule.StudioAfterBuild) is { } done) LogRelief(done);
        });
    }

    private static void LogRelief(ReliefReport done)
    {
        static long Mb(long bytes) => bytes / (1024 * 1024);
        string line = string.Create(
            CultureInfo.InvariantCulture,
            $"{DateTime.Now:s} after a build: private {Mb(done.PrivateBefore)} -> {Mb(done.PrivateAfter)} MB, managed {Mb(done.HeapBefore)} -> {Mb(done.HeapAfter)} MB, "
            + $"scratch pool {Mb(done.ScratchFreed)} MB, inputs of builds {Mb(done.InputsFreed)} MB, pause {done.Pause.TotalMilliseconds:0} ms{Environment.NewLine}");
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
