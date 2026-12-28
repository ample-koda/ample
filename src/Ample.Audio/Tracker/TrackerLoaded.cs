using Ample.Language;
using Ample.Tracker;

namespace Ample.Audio.Tracker;

/// <summary>A sample that is not in the project.</summary>
/// <param name="Sample">Its number in the module, from 1; 0 for a path of a text that no longer has a number.</param>
/// <param name="Name">The file name, or the path of the text.</param>
/// <param name="Folder">The folder where it was looked for, with <c>/</c>; empty is the project itself.</param>
/// <param name="Why">Why it cannot be read when it is there, or null.</param>
/// <param name="Code">AMP5811 (not there) or AMP5816 (a FLAC that cannot be decoded).</param>
public sealed record TrackerMissingSample(int Sample, string Name, string Folder, string? Why = null, string Code = "AMP5811")
{
    /// <summary>Gets what to tell a person: which file is wanted, and where.</summary>
    public string Sentence
    {
        get
        {
            string where = Folder.Length == 0 ? "the project" : $"\"{Folder}\"";
            string who = Sample > 0 ? FormattableString.Invariant($"Sample {Sample} of the module") : "A sample of the text";
            return Why is null ? $"{who} is a file of its own, \"{Name}\", and it is not in {where}." : $"{who}, \"{Name}\" in {where}, cannot be read: {Why}";
        }
    }
}

/// <summary>A module, ready to play, with everything that was read for it.</summary>
/// <param name="Module">The module, its outside samples in it.</param>
/// <param name="Sniff">What the file is, for a module file; null for a text.</param>
/// <param name="Text">The text as it was written, or null for a module file.</param>
/// <param name="Parse">What was read from the text after its fill lines were worked out, or null for a module file.</param>
/// <param name="Fill">What the fill lines gave, or null when the text has none.</param>
/// <param name="Issues">What the reader has to say (no errors: those stop the load).</param>
/// <param name="Files">The files it was made from, the main file first.</param>
/// <param name="Identity">The music itself: the content of the module and of its outside samples, without a path, so a renamed file is the same music.</param>
/// <param name="Missing">The samples that are not there; they are silent in <paramref name="Module"/>.</param>
public sealed record TrackerLoaded(
    TrackerModule Module,
    TrackerSniff? Sniff,
    string? Text,
    TrackerParse? Parse,
    TrackerFillResult? Fill,
    IReadOnlyList<TrackerIssue> Issues,
    IReadOnlyList<TrackerFile> Files,
    string Identity,
    IReadOnlyList<TrackerMissingSample> Missing)
{
    /// <summary>Gets the names a song may use for the channels and instruments.</summary>
    public TrackerNames Names { get; } = NamesOf(Module);

    /// <summary>Gets whether it was made from files that a page sent, in place of a project of this machine.</summary>
    internal bool Sent { get; init; }

    /// <summary>Gets the places where a sample was looked for and none could be read, with <c>/</c>. One that comes there later is heard in place of what was found
    /// behind it, or of the silence.</summary>
    internal IReadOnlyList<string> Passed { get; init; } = [];

    /// <summary>Gets whether the music was read from a text.</summary>
    public bool IsText => Parse is not null;

    private static TrackerNames NamesOf(TrackerModule module) => new(
        [.. module.Channels.Select(c => c.Name)],
        module.ByInstruments ? [.. module.Instruments.Select(i => i.Name)] : [.. module.Samples.Select(s => s.Name)]);
}

/// <summary>What came of a load: the music, or the reason there is none, with the issues for the editor in both cases.</summary>
/// <param name="Loaded">The music, or null.</param>
/// <param name="Code">The code of the refusal (AMP5810, or one of a path), or null.</param>
/// <param name="Message">The refusal as a sentence, or null.</param>
/// <param name="Issues">Every issue of the reader.</param>
/// <param name="Fill">What the fill lines gave, or null.</param>
/// <param name="Files">The files that were read before it stopped.</param>
public sealed record TrackerLoadResult(
    TrackerLoaded? Loaded, string? Code, string? Message, IReadOnlyList<TrackerIssue> Issues, TrackerFillResult? Fill, IReadOnlyList<TrackerFile> Files);
