using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Ample.Serendipity;

/// <summary>The waiting window of <c>pulse.mode exact</c>: it comes up when a Play or a jump has no sound after three seconds.</summary>
public partial class MainWindow
{
    private static readonly TimeSpan ExactGrace = TimeSpan.FromSeconds(3);
    private ExactWaitWindow? exactWindow;

    private async Task ShowExactWaitAsync(ExactWait wait)
    {
        await Task.Delay(ExactGrace);
        if (FuseChainHost.Shared is not { } host || PictureRun) return;
        // another window of this kind closes first (going back after a jump is a wait of its own)
        while (exactWindow is not null && !host.ExactWaitOver(wait)) await Task.Delay(200);
        if (windowClosed || host.ExactWaitOver(wait)) return;

        string file = ExactWaitTimes.FileFor(wait.Song.Path, wait.Jump);
        ExactWaitWindow window = exactWindow = new ExactWaitWindow(wait.Jump, ExactWaitTimes.Read(file), () =>
        {
            if (host.ExactWaitOver(wait)) return (true, wait.Waited, null, null);
            (long? remaining, string? failure) = host.ExactWaitState(wait);
            return (false, wait.Waited, remaining, failure);
        })
        { Owner = this };
        try
        {
            window.ShowDialog();
        }
        finally
        {
            exactWindow = null;
        }

        switch (window.Result)
        {
            case ExactWaitAnswer.Done when host.Playing:   // not when the song could not be opened
                ExactWaitTimes.Write(file, wait.Waited);
                break;
            case ExactWaitAnswer.Live:
                await host.PlayExactWaitLiveAsync(wait);
                break;
            case ExactWaitAnswer.Cancel:
                if (!host.ExactWaitOver(wait) && !host.CancelExactJump(wait)) StopAll();
                break;
        }
    }
}

/// <summary>How long the last wait of a song took, on this computer, outside the project.</summary>
internal static class ExactWaitTimes
{
    private static string? folder;

    /// <summary>Gets or sets the folder (a test sets its own).</summary>
    internal static string Folder
    {
        get => folder ?? Path.Combine(Path.GetDirectoryName(StudioSettings.DefaultPath)!, "exact-wait");
        set => folder = value;
    }

    // the name is a hash: nothing of the song's path is used as a path
    internal static string FileFor(string songPath, bool jump) => Path.Combine(
        Folder, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(songPath.ToUpperInvariant())))[..32] + (jump ? ".jump" : ".start"));

    internal static TimeSpan? Read(string file)
    {
        try
        {
            FileInfo info = new(file);
            return info.Exists && info.Length <= 32 && double.TryParse(File.ReadAllText(file), CultureInfo.InvariantCulture, out double seconds) && seconds is > 0 and < 86_400
                ? TimeSpan.FromSeconds(seconds)
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static void Write(string file, TimeSpan took)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, took.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // the next wait shows the usual bar
        }
    }
}
