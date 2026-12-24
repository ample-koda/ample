using System.IO;
using System.Windows.Threading;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>The listening parts of the main window (plan/native-studio-fuse.md): the preview of a sound file (J4) and its picture.</summary>
public partial class MainWindow
{
    private bool previewShotTaken;

    // a click on a sound file in the Solution Explorer: it plays in the strip there, and no window opens (issue 63)
    private bool AuditionSound(string full)
    {
        // the value "window" is the AMPLE workflow: a click opens the preview window, as before
        if (StudioBehaviour.Of("sound.play") == "window" || !SoundFiles.IsSound(full) || session is not { } current) return false;
        if (current.InProject(full) is { } inside && !PictureRun) Explorer.Audition.Choose(inside);
        return true;
    }

    /// <summary>Opens a sound file of the project in its preview window (J4). A file outside the project is never opened.</summary>
    /// <param name="full">The full path.</param>
    /// <returns>True when it was a sound file (opened, or refused with a notice).</returns>
    private bool OpenSoundPreview(string full)
    {
        if (!SoundFiles.IsSound(full) || session is not { } current) return false;
        if (current.InProject(full) is not { } inside)
        {
            Say(Path.GetFileName(full) + " is not inside the project.", ToastKind.Error);
            return true;
        }

        Explorer.Audition.Stop();   // the first click of a double click played it in the strip
        FilePreviewWindow.Open(this, inside, current.RelativePath(inside), () => StopAudio(keepPosition: true), autoPlay: !PictureRun);
        Status.Text = "Previewing " + Path.GetFileName(inside) + " (Esc closes the preview).";
        return true;
    }

    /// <summary>
    /// Listens to one output port of a block (J3, the twin of web/app/port-preview.js): builds the block and what feeds it (from the cache when nothing changed),
    /// takes the data of that port from its take and plays it in a preview window: the first 20 seconds repeated, or the whole output of a loop's joins.
    /// </summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    /// <param name="port">The output port.</param>
    /// <param name="main">Whether it is the block's main audio output.</param>
    private async Task ListenToPortAsync(SongDocument doc, string block, string port, bool main)
    {
        if (RefusedInLook("Listen to a block")) return;
        if (session is not { } current) return;
        string text = doc.Text, title = block + "." + port;
        bool region = !main && doc.Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is { } node
            && current.Spec.Templates.TryGetValue(node.Type, out Ample.Language.TemplateSpec? template)
            && template.Outputs.Any(o => o.Name == port && o.Type == "region");
        Status.Text = $"Building {block} to listen to {port}…";
        BuildRun run = BeginBuildLog(doc, block, "Listen to " + port);
        (WaveSource? Sound, string Message) built;
        try
        {
            built = await Task.Run(() => current.BuildBlockAsync(doc.Path, text, block, CancellationToken.None, run, port: port));
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            run.Fail("Not built: " + ex.Message);
            built = (null, "Not built: " + ex.Message);
        }

        if (!ReferenceEquals(session, current)) return;
        if (built.Sound is not { } sound)
        {
            Say(built.Message.Contains("no sound", StringComparison.Ordinal) ? $"{block} has nothing on {port} to listen to." : built.Message, ToastKind.Error);
            return;
        }

        SeamPreview? seams = region ? await SeamsOfAsync(current, doc, text, block, sound) : null;   // J3.1: one join at a time, alone or with the sound around it
        PreviewSource source = new(
            doc.Path + "\n" + block + "\n" + port + "\n" + sound.DataId,
            title,
            () => new NAudio.Wave.WaveFileReader(current.OpenBlockSound(sound, CancellationToken.None)),
            Repeat: true,
            LoopSeconds: region ? null : 20,
            Note: region ? "One join of the loop at a time, repeated." : "The first 20 seconds, repeated.",
            Seams: seams);
        FilePreviewWindow.Open(this, source, () => StopAudio(keepPosition: true), autoPlay: !PictureRun);
        Status.Text = built.Message;
    }

    // the region and, when the block that gives it can be built, its body plus the region: the sound around each join (the web's regionChain and sumChannels)
    private static async Task<SeamPreview?> SeamsOfAsync(StudioSession current, SongDocument doc, string text, string block, WaveSource sound)
    {
        try
        {
            return await Task.Run(async () =>
            {
                (float[][] own, int rate) = ReadSound(current, sound);
                float[][]? around = null;
                if (doc.Parsed is { } song && SeamPreview.RegionSource(song, block) is { } giver)
                {
                    (WaveSource? body, string _) = await current.BuildBlockAsync(doc.Path, text, giver, CancellationToken.None, null, port: "body");
                    if (body is not null) around = SeamPreview.Sum(ReadSound(current, body).Channels, own);
                }

                return new SeamPreview(own, around, rate);
            });
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException)
        {
            return null;   // the plain preview of the whole region still plays
        }
    }

    private static (float[][] Channels, int Rate) ReadSound(StudioSession current, WaveSource sound)
    {
        using NAudio.Wave.WaveFileReader reader = new(current.OpenBlockSound(sound, CancellationToken.None));
        return SeamPreview.Read(reader);
    }

    private async Task ShotPortAsync(SongDocument doc, string block, string port)
    {
        bool main = doc.Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is { } node && session is { } s
            && s.Spec.Templates.TryGetValue(node.Type, out Ample.Language.TemplateSpec? t) && t.Outputs.FirstOrDefault(o => o.Type == "audio")?.Name == port;
        await ListenToPortAsync(doc, block, port, main);
        await Task.Delay(1500);   // the waveform is read off the UI thread
        if (OwnedWindows.OfType<FilePreviewWindow>().FirstOrDefault() is { } window && shotPath is not null)
        {
            window.UpdateLayout();
            ShotWindow(window, shotPath + ".port.png");
            window.Close();
        }

        TakeShot();
    }

    /// <summary>A picture of the preview window: AMPLE_STUDIO_SHOT_PREVIEW=path in the project of a sound file.</summary>
    /// <returns>True when a picture is being taken (the main picture waits for it).</returns>
    private bool ShotSoundPreview()
    {
        // AMPLE_STUDIO_SHOT_PORT=block:port: a picture of listening to one port (J3); the block is built first
        if (!previewShotTaken && Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_PORT")?.Split(':') is [var shotBlock, var shotPort]
            && ActiveSong is { } portSong && shotPath is not null)
        {
            previewShotTaken = true;
            _ = ShotPortAsync(portSong, shotBlock, shotPort);
            return true;
        }

        if (previewShotTaken || Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_PREVIEW") is not { Length: > 0 } relative || session is not { } current || shotPath is null) return false;
        string full;
        try
        {
            full = Ample.Audio.IO.ProjectPath.Resolve(new Ample.Audio.IO.PhysicalFileSystem(), current.ProjectRoot, relative);
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return false;   // a path that leaves the project (or a bad name) is never opened
        }

        if (!SoundFiles.IsSound(full) || !File.Exists(full)) return false;
        previewShotTaken = true;
        FilePreviewWindow window = FilePreviewWindow.Open(this, full, current.RelativePath(full), null, autoPlay: false);
        DispatcherTimer wait = new() { Interval = TimeSpan.FromSeconds(1.5) };   // the waveform is read off the UI thread
        wait.Tick += (_, _) =>
        {
            wait.Stop();
            window.UpdateLayout();
            ShotWindow(window, shotPath + ".preview.png");
            window.Close();
            TakeShot();   // then the picture of the main window, as always
        };
        wait.Start();
        return true;
    }
}
