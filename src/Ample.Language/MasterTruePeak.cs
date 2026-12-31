using System.Globalization;

namespace Ample.Language;

/// <summary>
/// <c>true-peak on</c> of the <c>master</c>: its ceiling holds the peaks between the samples too, as a true-peak meter reads them. Off unless a song writes it, in every version, so it needs
/// no word for an older reading. Also what a report says about the true peak of a master, with and without the setting.
/// </summary>
public static class MasterTruePeak
{
    /// <summary>The parameter.</summary>
    public const string Parameter = "true-peak";

    /// <summary>How far over the ceiling a true peak may read without a warning: two true-peak meters differ by this much.</summary>
    public const double ToleranceDb = 0.1;

    /// <summary>The same for a master that says it: its limiter and the meter of the report are two filters, which differ by up to this much on bright sound.</summary>
    public const double HeldToleranceDb = 0.3;

    /// <summary>Whether a master says it.</summary>
    /// <param name="master">The master.</param>
    /// <returns>True when it does.</returns>
    public static bool IsOn(BlockNode master) => Said(master, Parameter) == "on";

    /// <summary>The ceiling of a master in hundredths of a decibel, as the build reads it.</summary>
    /// <param name="master">The master.</param>
    /// <returns>-1200 to 0.</returns>
    public static int CeilingCentiDb(BlockNode master) => Math.Clamp(Decibels.Hundredths(Said(master, "limiter") is { Length: > 0 } said ? said : "-1 dB", -100), -1200, 0);

    /// <summary>The warning about the true peak of a master, or null when it is under the ceiling. A peak over full scale always warns.</summary>
    /// <param name="master">The master.</param>
    /// <param name="truePeakDb">Its true peak in dBTP.</param>
    /// <returns>One sentence that follows the name of the block, or null.</returns>
    public static string? Warning(BlockNode master, double truePeakDb)
    {
        double ceiling = CeilingCentiDb(master) / 100.0;
        if (!(truePeakDb > ceiling + (IsOn(master) ? HeldToleranceDb : ToleranceDb)) && !(truePeakDb >= 0.05)) return null;   // 0.05 reads as 0.1
        string over = truePeakDb > 0 ? "; it is over full scale, so a player or an MP3 can clip" : string.Empty;
        string hint = IsOn(master) ? "lower its limiter" : "write true-peak on in the master to hold it";
        return $"the true peak is {truePeakDb.ToString("0.0", CultureInfo.InvariantCulture)} dBTP, over the ceiling of {ceiling.ToString("0.##", CultureInfo.InvariantCulture)} dB{over}; {hint}";
    }

    private static string Said(BlockNode block, string name)
    {
        ArgumentNullException.ThrowIfNull(block);
        return Comments.WithoutTrailing(block.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? string.Empty).Trim().Trim('"').Trim();
    }
}
