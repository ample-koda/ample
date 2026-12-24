using System.Globalization;
using Ample.Core.Abstractions;
using Ample.Tracker;

namespace Ample.Engine.Tracker;

/// <summary>One order list of a module.</summary>
/// <param name="Number">Its number, from 1.</param>
/// <param name="Name">Its name, or an empty text.</param>
/// <param name="Orders">How many places it has.</param>
/// <param name="Seconds">How long it plays once.</param>
/// <param name="Bpm">The tempo it begins with, as a person counts it.</param>
/// <param name="Beats">The beats of a bar.</param>
/// <param name="TempoChanges">How often the tempo changes.</param>
public sealed record TrackerSubsong(int Number, string Name, int Orders, double Seconds, double Bpm, int Beats, int TempoChanges);

/// <summary>
/// What a person wants to know of a module before anything is done with it: the import dialog, <c>ample tracker info</c>, the server and the assistant say the same.
/// </summary>
/// <param name="Title">The title inside the module.</param>
/// <param name="Format">MOD, S3M, XM, IT or MPTM.</param>
/// <param name="MadeWith">The program that made it, as far as the file says.</param>
/// <param name="Certain">Whether the file says so for sure; else it is a guess.</param>
/// <param name="Profile">Whose rules play it.</param>
/// <param name="Summary">How many of everything there are.</param>
/// <param name="Subsongs">The order lists.</param>
/// <param name="ExternalSamples">The names of samples that are not in the file.</param>
/// <param name="Plugins">The plugins it wants from the computer.</param>
/// <param name="Warnings">What was wrong in the file, one sentence each.</param>
public sealed record TrackerFacts(
    string Title,
    string Format,
    string MadeWith,
    bool Certain,
    string Profile,
    TrackerSummary Summary,
    IReadOnlyList<TrackerSubsong> Subsongs,
    IReadOnlyList<string> ExternalSamples,
    IReadOnlyList<string> Plugins,
    IReadOnlyList<string> Warnings)
{
    /// <summary>Reads a module and what there is to know of it.</summary>
    /// <param name="fileName">Its file name.</param>
    /// <param name="inProject">Its path in the project, or null for a file from outside.</param>
    /// <param name="bytes">The file.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The module and the facts.</returns>
    /// <exception cref="AmpleException">AMP5810: it is no module or it is broken; AMP5814: it is too big.</exception>
    public static (TrackerImportSource Source, TrackerFacts Facts) Read(string fileName, string? inProject, byte[] bytes, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.LongLength > TrackerLimits.Default.MaxFileBytes) throw new AmpleException("AMP5814", $"{fileName} is bigger than a module may be ({TrackerLimits.Default.MaxFileBytes >> 20} MiB).");
        if (TrackerFormats.Sniff(bytes) is not { } sniff) throw new AmpleException("AMP5810", $"{fileName} is not a module AMPLE knows: it reads MOD, S3M, XM, IT and MPTM (AMP7120).");
        TrackerReadResult read = TrackerFormats.Read(bytes, TrackerLimits.Default, token);
        if (read.Module is not { } module)
        {
            TrackerIssue? why = read.Issues.FirstOrDefault(i => i.Severity == TrackerSeverity.Error);
            throw new AmpleException("AMP5810", $"{fileName} cannot be read: {why?.Message ?? "the file is damaged."} ({why?.Code ?? "AMP7101"})");
        }

        return (new TrackerImportSource(fileName, inProject, bytes, module), Of(module, sniff, read.Issues, token));
    }

    /// <summary>What there is to know of a module that was read already.</summary>
    /// <param name="module">The module.</param>
    /// <param name="sniff">What the first bytes said, or null for a text.</param>
    /// <param name="issues">What the reader said.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The facts.</returns>
    public static TrackerFacts Of(TrackerModule module, TrackerSniff? sniff, IReadOnlyList<TrackerIssue> issues, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(issues);
        List<TrackerSubsong> songs = [];
        for (int i = 0; i < Math.Max(1, module.Sequences.Length); i++)
        {
            token.ThrowIfCancellationRequested();
            TrackerSequence? list = i < module.Sequences.Length ? module.Sequences[i] : null;
            TrackerPlan plan = TrackerPlayer.Prepare(module, new TrackerPlayOptions { Sequence = i, Tail = TrackerTail.Cut }, TrackerLimits.Default, token);
            (double Bpm, int Beats, int Changes)? tempo = TrackerImporter.Tempo(module, i + 1, token);
            songs.Add(new TrackerSubsong(i + 1, list?.Name ?? string.Empty, list?.Orders.Length ?? 0, plan.LengthFrames / (double)plan.Options.SampleRate,
                tempo?.Bpm ?? 0, tempo?.Beats ?? 4, tempo?.Changes ?? 0));
        }

        string[] outside = [.. TrackerDependencies.Samples(module).Select(s => s.SafeName).Distinct(StringComparer.OrdinalIgnoreCase)];
        string[] plugins = [.. TrackerDependencies.Plugins(module).Where(p => p.Uses > 0 && p.Format is not ("dmo" or "builtin")).Select(p => p.Name.Length > 0 ? p.Name : p.Library)];
        return new TrackerFacts(
            module.Title,
            module.Profile.Format.ToString().ToUpperInvariant(),
            sniff?.MadeWith ?? string.Empty,
            sniff?.Certain ?? true,
            module.Profile.Name,
            module.Summary,
            songs,
            outside,
            plugins,
            [.. issues.Where(i => i.Severity == TrackerSeverity.Warning).Select(i => $"{i.Message} ({i.Code})")]);
    }

    /// <summary>A length as minutes and seconds.</summary>
    /// <param name="seconds">The seconds.</param>
    /// <returns>Such as <c>3:07</c>.</returns>
    public static string Time(double seconds)
    {
        long whole = (long)Math.Round(seconds);
        return string.Create(CultureInfo.InvariantCulture, $"{whole / 60}:{whole % 60:00}");
    }
}
