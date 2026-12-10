using System.IO;
using System.Security.Cryptography;
using System.Text;
using Ample.Audio.Engine;
using Ample.Engine.Segments;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What the person chose for the sample check of a project; kept on this computer only.</summary>
internal enum SampleChoice
{
    /// <summary>Every file is checked by content.</summary>
    Wait,

    /// <summary>Only files with another size or date are read again.</summary>
    SizeAndDate,
}

/// <summary>The local files of the sample check: outside the project, so they are never committed, exported or brought along by a project from someone else.</summary>
internal static class SampleCheckStore
{
    private static string? folder;

    /// <summary>Gets or sets the folder (a test sets its own).</summary>
    internal static string Folder
    {
        get => folder ?? Path.Combine(Path.GetDirectoryName(StudioSettings.DefaultPath)!, "sample-check");
        set => folder = value;
    }

    internal static string HashesFile(string projectRoot) => Path.Combine(Folder, Name(projectRoot) + ".hashes.json");

    private static string ChoiceFile(string projectRoot) => Path.Combine(Folder, Name(projectRoot) + ".choice");

    internal static SampleChoice Choice(string projectRoot)
    {
        try
        {
            FileInfo file = new(ChoiceFile(projectRoot));
            // anything else, also a choice an earlier build offered, means the default
            return file.Exists && file.Length <= 32 && File.ReadAllText(file.FullName).Trim() == "size-and-date" ? SampleChoice.SizeAndDate : SampleChoice.Wait;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return SampleChoice.Wait;
        }
    }

    internal static void Remember(string projectRoot, SampleChoice choice)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(ChoiceFile(projectRoot), choice == SampleChoice.SizeAndDate ? "size-and-date" : "wait");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // asked again next time
        }
    }

    internal static SampleCheckMode Mode(SampleChoice choice) =>
        choice == SampleChoice.SizeAndDate ? SampleCheckMode.SizeAndDate : SampleCheckMode.Content;

    private static string Name(string projectRoot)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectRoot));
        if (OperatingSystem.IsWindows()) full = full.ToUpperInvariant();
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(full)))[..32];
    }
}

/// <summary>
/// The check of the sample files of the songs the person has open, off the UI thread: of those that play through the segment engine (<c>pulse.mode</c> exact,
/// dynamic or quick; jam needs no check) it lists the sample files and has the project's memory read them as the choice says. A song that was not opened is
/// neither read nor parsed.
/// </summary>
internal sealed class SampleCheckRun : IDisposable
{
    private readonly StudioSession session;
    private readonly Dictionary<string, OpenSong> songs = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private CancellationTokenSource cancel = new();
    private int done;
    private int total = -1;
    private volatile bool needed;

    internal SampleCheckRun(StudioSession session, SampleChoice choice)
    {
        this.session = session;
        Choice = choice;
        Completion = Task.CompletedTask;
    }

    internal SampleChoice Choice { get; private set; }

    /// <summary>Gets whether an opened song plays through the segment engine (known once it is read).</summary>
    internal bool Needed => needed;

    /// <summary>Gets whether "check now" went through after a choice that checks less.</summary>
    internal bool CheckedNow { get; private set; }

    internal int Done => Volatile.Read(ref done);

    /// <summary>Gets the number of files, or -1 while they are looked for.</summary>
    internal int Total => Volatile.Read(ref total);

    internal Task Completion { get; private set; }

    internal bool IsDone => Completion.IsCompleted;

    /// <summary>Takes a song the person went to into the check; false when it is in it already.</summary>
    /// <param name="path">The song file.</param>
    /// <param name="text">Its text as the editor has it.</param>
    internal bool Open(string path, string text)
    {
        if (!songs.TryAdd(path, new OpenSong(text))) return false;
        Run(SampleCheckStore.Mode(Choice));
        return true;
    }

    /// <summary>The project settings were saved: the opened songs are read again (their Pulse mode may be another), with the choice made there.</summary>
    internal void Reload(SampleChoice choice)
    {
        Choice = choice;
        CheckedNow = false;
        needed = false;
        foreach (string path in songs.Keys.ToArray()) songs[path] = new OpenSong(songs[path].Text);
        Run(SampleCheckStore.Mode(choice));
    }

    /// <summary>Takes another choice: what runs is stopped, and the check goes on as the choice says.</summary>
    internal void Choose(SampleChoice choice)
    {
        bool same = choice == Choice;
        Choice = choice;
        CheckedNow = false;
        if (!same) Run(SampleCheckStore.Mode(choice));
    }

    /// <summary>Reads every file again by content, whatever was chosen.</summary>
    internal void CheckNow()
    {
        session.Fingerprints.Distrust();
        Run(SampleCheckMode.Content, now: true);
    }

    public void Dispose() => cancel.Cancel();

    private void Run(SampleCheckMode mode, bool now = false)
    {
        cancel.Cancel();   // not disposed: the pass it stops may still look at its token
        cancel = new CancellationTokenSource();
        CancellationToken token = cancel.Token;
        Volatile.Write(ref done, 0);
        Volatile.Write(ref total, -1);
        SampleFingerprints memory = session.Fingerprints;
        memory.Mode = mode;
        OpenSong[] opened = [.. songs.Values];
        Completion = Task.Run(async () =>
        {
            try
            {
                string[] files = await FilesAsync(opened, token).ConfigureAwait(false);
                Volatile.Write(ref total, files.Length);
                memory.Check(files, (n, _) => Interlocked.Exchange(ref done, n), token);
                memory.Mode = SampleCheckStore.Mode(Choice);
                memory.Save();
                if (now) CheckedNow = true;
            }
            catch (OperationCanceledException)
            {
                // another choice, or the project closed
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or AggregateException)
            {
                RenderTrace.Line("sample check: " + e.Message);   // a file not checked here is checked when it is played
            }
        });
    }

    // the sample files of the opened songs that play through the segment engine; a song is read once
    private async Task<string[]> FilesAsync(OpenSong[] opened, CancellationToken token)
    {
        StringComparer paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        HashSet<string> all = new(paths);
        foreach (OpenSong song in opened)
        {
            token.ThrowIfCancellationRequested();
            if (song.Files is not { } files)
            {
                HashSet<string> found = new(paths);
                try
                {
                    PulseOptions options = await session.PulseOptionsAsync(song.Text, token).ConfigureAwait(false);
                    if (options.Mode != PulseMode.Jam)
                    {
                        needed = true;
                        SampleFileList.Add(session.ParseForPlay(song.Text), session.Spec, session.ProjectRoot, found, token);
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    RenderTrace.Line("sample check: a song could not be read: " + e.Message);   // it says why when it is played
                }

                song.Files = files = [.. found];
            }

            all.UnionWith(files);
        }

        return [.. all.Take(SampleFileList.MaxFiles)];
    }

    private sealed class OpenSong(string text)
    {
        private volatile string[]? files;

        public string Text { get; } = text;

        /// <summary>Gets or sets the sample files, or null while they are not listed.</summary>
        public string[]? Files
        {
            get => files;
            set => files = value;
        }
    }
}
