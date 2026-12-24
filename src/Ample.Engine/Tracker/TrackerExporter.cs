using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Tracker;

namespace Ample.Engine.Tracker;

/// <summary>What an export would write and lose.</summary>
/// <param name="Target">original, ampletracker, mod, s3m, xm, it or mptm.</param>
/// <param name="FileName">The name of the main file.</param>
/// <param name="Losses">What the format cannot hold.</param>
/// <param name="Refusals">Why it cannot be written at all; empty when it can.</param>
/// <param name="Bytes">About how big it is.</param>
/// <param name="PlanId">What a person accepts: it belongs to this module, this target and these losses.</param>
public sealed record TrackerExportPlan(
    string Target, string FileName, IReadOnlyList<TrackerLoss> Losses, IReadOnlyList<string> Refusals, long Bytes, string PlanId);

/// <summary>
/// Writes a module to a file for other programs: the same for the Studio, the server, the command line and the assistant. Nothing is lost without a word: an export with losses
/// needs the plan that a person has seen.
/// </summary>
public static class TrackerExporter
{
    /// <summary>The targets, as a menu shows them.</summary>
    public static IReadOnlyList<(string Id, string Title, string Extension)> Targets { get; } =
    [
        ("original", "The original file", string.Empty),
        ("ampletracker", "AMPLE tracker text with its samples", ".ampletracker"),
        ("mod", "Amiga module (MOD)", ".mod"),
        ("s3m", "Scream Tracker 3 (S3M)", ".s3m"),
        ("xm", "FastTracker 2 (XM)", ".xm"),
        ("it", "Impulse Tracker (IT)", ".it"),
        ("mptm", "OpenMPT (MPTM)", ".mptm"),
    ];

    /// <summary>Works out an export.</summary>
    /// <param name="loaded">The music.</param>
    /// <param name="name">The name of the file, with or without an extension.</param>
    /// <param name="target">One of <see cref="Targets"/>.</param>
    /// <param name="subsong">The order list, from 1, for a format that holds only one.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The plan.</returns>
    /// <exception cref="AmpleException">AMP5810: there is no such target.</exception>
    public static TrackerExportPlan Plan(TrackerLoaded loaded, string name, string target, int subsong, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(loaded);
        string stem = TrackerNewFiles.SafeStem(Path.GetFileNameWithoutExtension(name));
        if (target == "original")
        {
            // the bytes of the file itself: a text, also one that was made of a module, has none
            ReadOnlyMemory<byte> bytes = loaded.IsText ? default : loaded.Module.Original;
            string extension = loaded.Files.Count > 0 ? Path.GetExtension(loaded.Files[0].Path).ToLowerInvariant() : "." + Word(loaded.Module.Profile.Format);
            IReadOnlyList<string> refused = bytes.IsEmpty ? ["This is a text, so there is no original file. The module it came from was not changed: it is still where it was."] : [];
            return new TrackerExportPlan(target, stem + extension, [], refused, bytes.Length, Id(target, loaded.Module, string.Empty));
        }

        if (target == "ampletracker") return new TrackerExportPlan(target, stem + ".ampletracker", [], [], loaded.Text?.Length ?? 0, Id(target, loaded.Module, string.Empty));
        TrackerWritePlan plan = TrackerFormats.PlanWrite(loaded.Module, Options(target, subsong), token);
        IReadOnlyList<string> missing = [.. loaded.Missing.Select(m => m.Sentence)];
        return new TrackerExportPlan(target, stem + "." + target, plan.Losses, [.. missing, .. plan.Refusals.Select(r => r.Message)], plan.Bytes, plan.PlanId);
    }

    /// <summary>Makes the files of an export.</summary>
    /// <param name="loaded">The music.</param>
    /// <param name="plan">The plan, just made from the same music.</param>
    /// <param name="acceptedPlanId">The plan that a person accepted, or null when nobody was asked: then a plan with losses is refused.</param>
    /// <param name="subsong">The order list, as in the plan.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The files, the main one first; paths are relative to its folder.</returns>
    /// <exception cref="AmpleException">AMP5810: it cannot be written, or the losses are not accepted (AMP7122).</exception>
    public static IReadOnlyList<(string Path, byte[] Bytes)> Write(
        TrackerLoaded loaded, TrackerExportPlan plan, string? acceptedPlanId, int subsong, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(loaded);
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Refusals.Count > 0) throw new AmpleException("AMP5810", plan.Refusals[0]);
        if (acceptedPlanId is null ? plan.Losses.Count > 0 : acceptedPlanId != plan.PlanId)
        {
            throw new AmpleException("AMP5810", acceptedPlanId is null
                ? $"This export loses {Count(plan)}. Look at the list and accept it first (AMP7122)."
                : "The module changed after the losses were accepted. Look at the new list first (AMP7122).");
        }

        if (plan.Target == "original") return [(plan.FileName, loaded.Module.Original.ToArray())];
        if (plan.Target == "ampletracker")
        {
            string folder = Path.GetFileNameWithoutExtension(plan.FileName);
            TrackerExtract made = TrackerImport.ToText(loaded.Module, folder, token);
            return [(plan.FileName, Encoding.UTF8.GetBytes(made.Text)), .. made.Files];
        }

        try
        {
            return [(plan.FileName, TrackerFormats.Write(loaded.Module, Options(plan.Target, subsong), plan.PlanId, token))];
        }
        catch (ArgumentException ex)
        {
            throw new AmpleException("AMP5810", ex.Message);
        }
    }

    /// <summary>The losses in one line: how many kinds, and how many of them are heard.</summary>
    /// <param name="plan">The plan.</param>
    /// <returns>The words.</returns>
    public static string Count(TrackerExportPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        int heard = plan.Losses.Count(l => l.ChangesSound);
        return $"{N(plan.Losses.Count)} kind{(plan.Losses.Count == 1 ? string.Empty : "s")} of information, {N(heard)} of them can be heard";
    }

    /// <summary>One loss as a line.</summary>
    /// <param name="loss">The loss.</param>
    /// <returns>What, how often, and where first.</returns>
    public static string Line(TrackerLoss loss)
    {
        ArgumentNullException.ThrowIfNull(loss);
        TrackerPlace p = loss.First;
        List<string> at = [];
        if (p.Pattern >= 0) at.Add("pattern " + N(p.Pattern));
        if (p.Row >= 0) at.Add("row " + N(p.Row));
        if (p.Channel > 0) at.Add("channel " + N(p.Channel));
        if (at.Count == 0 && !string.IsNullOrEmpty(p.Field)) at.Add(p.Field);
        string first = at.Count > 0 ? ", first at " + string.Join(", ", at) : string.Empty;
        return $"{loss.What.TrimEnd('.')}: {N(loss.Count)} time{(loss.Count == 1 ? string.Empty : "s")}{first}{(loss.ChangesSound ? " (can be heard)" : string.Empty)}";
    }

    private static TrackerWriteOptions Options(string target, int subsong) => new(target switch
    {
        "mod" => TrackerFormat.Mod,
        "s3m" => TrackerFormat.S3m,
        "xm" => TrackerFormat.Xm,
        "it" => TrackerFormat.It,
        "mptm" => TrackerFormat.Mptm,
        _ => throw new AmpleException("AMP5810", $"There is no export \"{target}\". Choose from: {string.Join(", ", Targets.Select(t => t.Id))}."),
    }, "auto", Math.Max(1, subsong) - 1);

    private static string Id(string target, TrackerModule module, string more) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{target}\n{module.ContentHash}\n{more}")));

    private static string Word(TrackerFormat format) => format.ToString().ToLowerInvariant();

    private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);
}
