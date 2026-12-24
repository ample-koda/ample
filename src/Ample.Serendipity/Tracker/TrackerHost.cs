using System.IO;
using Ample.Audio.IO;
using Ample.Engine.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>The songs of the project as a place to take a sound from.</summary>
/// <param name="Names">Gives the songs by their path in the project, on any thread. For a block there is one: its own song.</param>
/// <param name="Text">Reads one; UI thread, because the song can be open.</param>
/// <param name="Parse">Reads a text as a build does, on any thread.</param>
/// <param name="Sound">Makes the sound.</param>
public sealed record TrackerSongs(
    Func<IReadOnlyList<string>> Names, Func<string, Task<string>> Text, Func<string, Ample.Language.AmpleDocument> Parse, TrackerSoundOfSong Sound);

/// <summary>Where the module that an editor shows comes from, and how a change gets back there: a tracker file that is open, a block of a song, or a module file.</summary>
public sealed class TrackerHost
{
    /// <summary>Gets the name a person knows it by: the file, or the block.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the folder of the project.</summary>
    public required string ProjectRoot { get; init; }

    /// <summary>Gets the path of the file in the project; for a block, the song.</summary>
    public required string Path { get; init; }

    /// <summary>Gets the name of the block in the song, or null for a file.</summary>
    public string? Block { get; init; }

    /// <summary>Gets the text that is open now (UI thread).</summary>
    public required Func<string> Text { get; init; }

    /// <summary>Gets what reads a text, on any thread; null when there is no module in it any more.</summary>
    public required Func<string, CancellationToken, TrackerDocument?> Read { get; init; }

    /// <summary>Gets what puts a new text in as one step of Undo (UI thread): the text before, the text after, what was done. False when the text is another one by now.</summary>
    public Func<string, string, string, bool>? Write { get; init; }

    /// <summary>Gets what says why nothing can be written now (a project that is only looked at), or null.</summary>
    public Func<string?>? Refused { get; init; }

    /// <summary>Gets what takes the last step back; the keys of the window do it too.</summary>
    public Action? Undo { get; init; }

    /// <summary>Gets what does the last step again.</summary>
    public Action? Redo { get; init; }

    /// <summary>Gets what makes a file that can be edited of a module file, or null.</summary>
    public Func<Task>? MakeEditable { get; init; }

    /// <summary>Gets what gives the block whose settings hold (any thread): the block of the song, or for a file a plain tracker block that plays it. Every call gives a new one.</summary>
    public required Func<string, Ample.Language.BlockNode?> Node { get; init; }

    /// <summary>Gets what plays the block in its song, or null.</summary>
    public Action? PlayInSong { get; init; }

    /// <summary>Gets what changes parameters of the block itself (its lanes, its first order), or null for a file.</summary>
    public Action<IReadOnlyList<(string Name, string Value)>, string>? SetBlock { get; init; }

    /// <summary>Gets what shows the text behind it at a line (0-based), or null.</summary>
    public Action<int>? ShowSource { get; init; }

    /// <summary>Gets the block types, for the words of a choice.</summary>
    public required Ample.Language.SpecData Spec { get; init; }

    /// <summary>Gets what makes other blocks of the song from an instrument, or null for a file.</summary>
    public TrackerSongActions? Song { get; init; }

    /// <summary>Gets what asks Koda about a place in the module: the place, the question, whether the answer is a change. Null when there is no Koda.</summary>
    public Action<KodaSubject, string, bool>? Koda { get; init; }

    /// <summary>Gets the songs that a sample can be made of, or null when none can be.</summary>
    public TrackerSongs? Songs { get; init; }

    /// <summary>A value of the module or of its block, for MIDI Learn. A block is known by its name in the song, a file by its path in the project.</summary>
    /// <param name="name">The value: an option of the block ("channel3.gain"), or words with a number ("channel 3 volume").</param>
    /// <returns>The target.</returns>
    public LearnTarget LearnOf(string name) => new(Block ?? Path, name);

    /// <summary>A path for a new file that no file of the project has.</summary>
    /// <param name="wanted">The wanted path.</param>
    /// <returns>The path, or null when there are too many.</returns>
    public string? FreePath(string wanted) => NewProjectFile.FreeName(wanted, p => File.Exists(System.IO.Path.Combine(ProjectRoot, p.Replace('/', System.IO.Path.DirectorySeparatorChar))));

    /// <summary>The folder that new samples of the module go to, from the place of its text.</summary>
    /// <returns>A path in the project.</returns>
    public string SampleFolder() => Block is { } block
        ? "trackers/" + FileKinds.SafeStem(block)
        : Path[..(Path.LastIndexOf('/') + 1)] + FileKinds.SafeStem(System.IO.Path.GetFileNameWithoutExtension(Path));

    /// <summary>A file of the project as the text of the module names it: from the folder of the text when it is in there, else from the project (a text knows no <c>..</c>).</summary>
    /// <param name="path">The path in the project.</param>
    /// <returns>The path as it is written.</returns>
    public string AsWritten(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string folder = Block is null ? Path[..(Path.LastIndexOf('/') + 1)] : string.Empty;
        return folder.Length > 0 && path.StartsWith(folder, StringComparison.Ordinal) ? path[folder.Length..] : path;
    }
}

/// <summary>A sound of a person that becomes a sample of the module.</summary>
public static class TrackerTakenFile
{
    /// <summary>A file of a person copied into the folder of the samples, under a name that is free.</summary>
    /// <param name="root">The project folder.</param>
    /// <param name="folder">The folder in the project.</param>
    /// <param name="source">The file, anywhere on the machine.</param>
    /// <returns>The path in the project; the file itself when it is in the project already.</returns>
    /// <exception cref="IOException">It cannot be read or written.</exception>
    public static string Take(string root, string folder, string source)
    {
        if (FileKinds.ProjectPath(root, source) is { } inside && !ProjectPath.IsPrivate(inside)) return inside;
        string name = FileKinds.SafeStem(System.IO.Path.GetFileNameWithoutExtension(source)) + ".wav";
        return TrackerNewFiles.Put(root, folder, name, Ample.Audio.Tracker.TrackerFiles.SoundOf(source));
    }
}
