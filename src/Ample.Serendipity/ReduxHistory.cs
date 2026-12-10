using System.Text.Json;

namespace Ample.Serendipity;

/// <summary>What one Redux step of a file says about its text: the hashes before and after, the small change, or the whole text (a build marker).</summary>
/// <param name="Seq">The sequence number.</param>
/// <param name="BeforeHash">The hash of the text before, or null.</param>
/// <param name="AfterHash">The hash of the text after, or null.</param>
/// <param name="Patch">The change, or null (too large, or a marker).</param>
/// <param name="FullText">The whole text after (a build marker), or null.</param>
public sealed record ReduxTextStep(long Seq, string? BeforeHash, string? AfterHash, ReduxPatch? Patch, string? FullText)
{
    /// <summary>Reads the text facts from the payload of a Studio step (anything else gives a step that knows nothing).</summary>
    /// <param name="seq">The sequence number.</param>
    /// <param name="payload">The payload as stored.</param>
    /// <returns>The step.</returns>
    public static ReduxTextStep From(long seq, string payload)
    {
        try
        {
            using JsonDocument json = JsonDocument.Parse(payload ?? "{}");
            JsonElement root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return new ReduxTextStep(seq, null, null, null, null);
            ReduxPatch? patch = null;
            if (root.TryGetProperty("patch", out JsonElement p) && p.ValueKind == JsonValueKind.Object
                && p.TryGetProperty("start", out JsonElement start) && start.TryGetInt32(out int at) && at >= 0)
            {
                patch = new ReduxPatch(at, Str(p, "removed") ?? string.Empty, Str(p, "inserted") ?? string.Empty);
            }

            return new ReduxTextStep(seq, Str(root, "beforeHash"), Str(root, "afterHash"), patch, Str(root, "text"));
        }
        catch (JsonException)
        {
            return new ReduxTextStep(seq, null, null, null, null);
        }
    }

    private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}

/// <summary>The text of a file before and after one step, rebuilt from the text now.</summary>
/// <param name="Before">The text before the step (null when it cannot be known).</param>
/// <param name="After">The text after the step.</param>
public sealed record ReduxVersion(string? Before, string After);

/// <summary>
/// Rebuilds the text of a file at an older Redux step (plan/native-studio-redux.md, R-07). It walks from the text now back through the steps of that file, newest first, undoing each small change,
/// and checks every text against the hash the step wrote, so a rebuilt text is either exactly right or not given at all. A build marker with the whole text is a fresh starting point; a step
/// whose change did not stay in the file (closed without saving, a discarded draft) is read forward from the text it started from.
/// </summary>
public static class ReduxHistory
{
    /// <summary>Rebuilds the text before and after a step.</summary>
    /// <param name="textNow">The text of the file now (the open editor's text when it is open).</param>
    /// <param name="newestFirst">The steps of that file, newest first, down to the target (others are ignored).</param>
    /// <param name="target">The sequence number of the step.</param>
    /// <param name="problem">Why it could not be rebuilt, or null.</param>
    /// <returns>The texts, or null.</returns>
    public static ReduxVersion? At(string textNow, IEnumerable<ReduxTextStep> newestFirst, long target, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(textNow);
        ArgumentNullException.ThrowIfNull(newestFirst);
        string text = textNow;
        foreach (ReduxTextStep step in newestFirst)
        {
            if (step.Seq < target) break;
            if (step.AfterHash is null)
            {
                if (step.Seq == target) { problem = "This record does not say what the text was."; return null; }
                continue;   // a record about the project, not about the text
            }

            string hash = ReduxPatch.Hash(text);
            if (step.AfterHash != hash)
            {
                if (step.FullText is { } whole && ReduxPatch.Hash(whole) == step.AfterHash) text = whole;   // a build marker: start again from its text
                else if (step.BeforeHash == hash && step.Patch is { } kept && Forward(text, kept) is { } after && ReduxPatch.Hash(after) == step.AfterHash)
                {
                    // the change of this step did not stay in the file (closed without saving, a discarded draft): the file went on from its text before
                    if (step.Seq == target) { problem = null; return new ReduxVersion(text, after); }
                    continue;
                }
                else
                {
                    problem = $"The history of the file is not complete before AR-{step.Seq.ToString(System.Globalization.CultureInfo.InvariantCulture)} "
                        + "(a change that Redux did not keep, or the file changed outside the Studio).";
                    return null;
                }
            }

            // text is now exactly the text after this step
            string? before = text;
            if (step.Patch is { } patch)
            {
                before = Backward(text, patch);
                if (before is null || (step.BeforeHash is { } b && ReduxPatch.Hash(before) != b))
                {
                    if (step.Seq == target) { problem = null; return new ReduxVersion(null, text); }
                    problem = "A change of this file could not be undone exactly, so older texts cannot be rebuilt.";
                    return null;
                }
            }
            else if (step.BeforeHash is { } bh && bh != step.AfterHash)
            {
                before = null;   // a change too large to keep inline: its after text is known, the one before is not
            }

            if (step.Seq == target) { problem = null; return new ReduxVersion(before, text); }
            if (before is null) { problem = "A change of this file was too large to keep, so older texts cannot be rebuilt."; return null; }
            text = before;
        }

        problem = "The record was not found among the steps of this file.";
        return null;
    }

    // the text before a step, from the text after it
    private static string? Backward(string after, ReduxPatch patch)
    {
        if (patch.Start > after.Length || patch.Start + patch.Inserted.Length > after.Length) return null;
        if (!after.AsSpan(patch.Start, patch.Inserted.Length).SequenceEqual(patch.Inserted)) return null;
        return string.Concat(after.AsSpan(0, patch.Start), patch.Removed, after.AsSpan(patch.Start + patch.Inserted.Length));
    }

    // the text after a step, from the text before it
    private static string? Forward(string before, ReduxPatch patch)
    {
        if (patch.Start > before.Length || patch.Start + patch.Removed.Length > before.Length) return null;
        if (!before.AsSpan(patch.Start, patch.Removed.Length).SequenceEqual(patch.Removed)) return null;
        return string.Concat(before.AsSpan(0, patch.Start), patch.Inserted, before.AsSpan(patch.Start + patch.Removed.Length));
    }
}
