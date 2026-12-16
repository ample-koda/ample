namespace Ample.Serendipity.Plugins;

/// <summary>One plugin file in the approval list: waiting for approval, or approved.</summary>
/// <param name="Approved">True for an approved file.</param>
/// <param name="Format">The format (clap, vst3, legacy, standard).</param>
/// <param name="Hash">The SHA-256 of the file (of the folder for a Standard plugin), hex.</param>
/// <param name="Name">The file name, or id and version for a Standard plugin.</param>
public sealed record ApprovalRow(bool Approved, string Format, string Hash, string Name)
{
    /// <summary>Gets the title of the group the row is shown under.</summary>
    public string Group => Approved ? "Approved" : "Waiting for approval";

    /// <summary>Gets the word on the state mark of the row.</summary>
    public string State => Approved ? "Approved" : "Waiting";

    /// <summary>Gets the details after the name.</summary>
    public string Detail => Format + "  ·  sha256 " + Hash[..Math.Min(16, Hash.Length)] + "…";
}

/// <summary>The approval list as rows, and what the buttons do with the selected ones.</summary>
public static class ApprovalRows
{
    /// <summary>Makes the rows: the files that wait first, then the approved ones, each group by name.</summary>
    /// <param name="waiting">The files that wait (format, hash, name).</param>
    /// <param name="approved">The approvals of this machine.</param>
    /// <returns>The rows; a hash that is approved is never also shown as waiting.</returns>
    public static List<ApprovalRow> Build(IEnumerable<(string Format, string Hash, string Name)> waiting, IEnumerable<Ample.Plugins.Standard.PluginApproval> approved)
    {
        ArgumentNullException.ThrowIfNull(waiting);
        ArgumentNullException.ThrowIfNull(approved);
        List<Ample.Plugins.Standard.PluginApproval> done = [.. approved];
        HashSet<string> known = [.. done.Select(a => a.Format + ":" + a.Hash)];
        List<ApprovalRow> rows =
        [
            .. waiting.Where(w => !known.Contains(w.Format + ":" + w.Hash)).Select(w => new ApprovalRow(false, w.Format, w.Hash, w.Name))
                .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase),
            .. done.Select(a => new ApprovalRow(true, a.Format, a.Hash, a.Name)).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase),
        ];
        return rows;
    }

    /// <summary>Approves the selected rows that wait.</summary>
    /// <param name="approvals">The list of this machine.</param>
    /// <param name="selected">The selected rows.</param>
    /// <returns>How many were approved.</returns>
    public static int Approve(Ample.Plugins.Standard.PluginApprovals approvals, IEnumerable<ApprovalRow> selected)
    {
        ArgumentNullException.ThrowIfNull(approvals);
        int count = 0;
        foreach (ApprovalRow row in selected.Where(r => !r.Approved))
        {
            approvals.Approve(row.Format, row.Hash, row.Name);
            count++;
        }

        return count;
    }

    /// <summary>Takes the approval back of the selected rows that are approved.</summary>
    /// <param name="approvals">The list of this machine.</param>
    /// <param name="selected">The selected rows.</param>
    /// <returns>How many were taken back.</returns>
    public static int Revoke(Ample.Plugins.Standard.PluginApprovals approvals, IEnumerable<ApprovalRow> selected)
    {
        ArgumentNullException.ThrowIfNull(approvals);
        int count = 0;
        foreach (ApprovalRow row in selected.Where(r => r.Approved))
        {
            approvals.Revoke(row.Format, row.Hash);
            count++;
        }

        return count;
    }
}
