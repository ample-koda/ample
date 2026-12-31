using System.Globalization;

namespace Ample.Serendipity.MidiLive;

/// <summary>A block after the instrument that is not heard while the instrument is played live.</summary>
/// <param name="Block">Its name in the song.</param>
/// <param name="Type">Its type.</param>
/// <param name="Ms">The delay it would add, or 0 when it is left out for another reason.</param>
/// <param name="Why">The reason in a few words.</param>
public sealed record LiveLeftOut(string Block, string Type, double Ms, string Why)
{
    /// <summary>Gets the block for a sentence: its name, with its type when the name does not say it.</summary>
    public string Shown => Block == Type ? Block : $"{Block} ({Type})";
}

/// <summary>The reasons a window gives for a block that is not heard, all in one place.</summary>
public static class LiveReasons
{
    /// <summary>The live graph has no form of it: it plays from a take that was built.</summary>
    public const string OnlyInSong = "is only heard in the song";

    /// <summary>It is worked out over the whole sound (a normalize, a vocoder).</summary>
    public const string NeedsSong = "waits for a build of the song";

    /// <summary>That measurement gave nothing.</summary>
    public const string NotMeasured = "could not be measured: see the Build Log";

    /// <summary>Its measurement is of the instrument before the last change.</summary>
    public const string Older = "measured on the sound before the change";

    /// <summary>An effect was changed, and a block with it is measured first.</summary>
    public const string Before = "The effects of before the change play until the new ones are measured.";

    /// <summary>A plugin effect runs once and belongs to the song.</summary>
    public const string PluginOfSong = "a plugin effect plays for the song only";

    /// <summary>The effects did not start.</summary>
    public const string NotStarted = "The effects could not be started. The keys play without them.";

    /// <summary>Other effects did not start; the ones before are heard.</summary>
    public const string NotRenewed = "The effects could not be made again. The ones before play on.";

    /// <summary>The delay an effect adds.</summary>
    /// <param name="ms">The milliseconds.</param>
    /// <returns>The reason.</returns>
    public static string Adds(double ms) => FormattableString.Invariant($"adds {ms:0.0} ms");
}

/// <summary>What was left out of the way of a live note, and the delay that saves.</summary>
/// <param name="Blocks">The blocks.</param>
/// <param name="SavesMs">The delay in milliseconds; effects side by side count once.</param>
/// <param name="Failed">Whether the effects could not be started.</param>
/// <param name="Kept">Whether the effects of before are heard then.</param>
internal sealed record LiveLeftOutList(IReadOnlyList<LiveLeftOut> Blocks, double SavesMs, bool Failed = false, bool Kept = false)
{
    /// <summary>Gets the blocks that are heard with a measurement of before the last change.</summary>
    public IReadOnlyList<string> Older { get; init; } = [];

    /// <summary>Gets a value indicating whether the effects of before a change of theirs are heard, until the new ones are measured.</summary>
    public bool Before { get; init; }

    /// <summary>Gets the list of a way with every effect in it.</summary>
    public static LiveLeftOutList None { get; } = new([], 0);
}

/// <summary>What of the effects after a block is heard while it is played: the list for a window, and the words every window uses.</summary>
/// <param name="Block">The block that plays, or an empty text.</param>
/// <param name="Choice">One of <see cref="LiveEffectChoices"/>.</param>
/// <param name="LeftOut">The blocks that are not heard, each with its reason.</param>
/// <param name="SavesMs">The delay the choice saves, calculated.</param>
/// <param name="AddsMs">The delay that is left, calculated.</param>
/// <param name="InSong">Whether the song plays the same plugin now: the keys then go through the effects of the song, all of them.</param>
/// <param name="Failed">Whether the effects could not be started.</param>
/// <param name="Kept">Whether the effects of before are heard then.</param>
public sealed record LiveEffectsReport(
    string Block, string Choice, IReadOnlyList<LiveLeftOut> LeftOut, double SavesMs, double AddsMs, bool InSong = false, bool Failed = false, bool Kept = false)
{
    /// <summary>Gets the blocks that are heard with a measurement of before the last change.</summary>
    public IReadOnlyList<string> Older { get; init; } = [];

    /// <summary>Gets a value indicating whether the effects of before a change of theirs are heard, until the new ones are measured.</summary>
    public bool Before { get; init; }

    private string WhyFailed => Kept ? LiveReasons.NotRenewed : LiveReasons.NotStarted;

    /// <summary>Gets the label under the instrument: "2 effects not heard", or an empty text when there is nothing to say.</summary>
    public string Summary => (Block.Length, Failed, LeftOut.Count) switch
    {
        (0, _, _) => string.Empty,
        (_, true, _) => Kept ? "Effects not renewed" : "Effects not heard",
        _ when Before => "Effects of before the change",
        (_, _, 0) => Older.Count == 0 ? string.Empty : "Level of before the change",
        (_, _, 1) => "1 effect not heard",
        _ => $"{LeftOut.Count} effects not heard",
    };

    /// <summary>Gets a line for each block that is not heard, with its reason.</summary>
    public IReadOnlyList<string> Lines =>
    [
        .. Failed ? (IEnumerable<string>)[WhyFailed] : LeftOut.Select(b => $"{b.Shown}: {b.Why}"),
        .. Older.Select(b => $"{b}: {LiveReasons.Older}"),
        .. Before && !Failed ? (IEnumerable<string>)[LiveReasons.Before] : [],
    ];

    /// <summary>Gets the tooltip of "Effects while playing": what is left out for the block and what that saves.</summary>
    public string Tip
    {
        get
        {
            if (Block.Length == 0) return "The effects after the instrument that is played";
            if (InSong) return $"While the song plays, {Block} goes through the effects of the song: about {Ms(AddsMs)} (calculated).";
            if (Failed) return WhyFailed + string.Concat(Older.Select(b => $" {b}: {LiveReasons.Older}."));
            if (Choice == LiveEffectChoices.Off) return $"The effects after {Block} are not heard.";
            LiveLeftOut[] slow = [.. LeftOut.Where(b => b.Ms > 0)], others = [.. LeftOut.Where(b => b.Ms <= 0)];
            string rest = (others.Length == 0 ? string.Empty : $" Not heard live: {string.Join(", ", others.Select(b => b.Shown))}.")
                + string.Concat(Older.Select(b => $" {b}: {LiveReasons.Older}.")) + (Before ? " " + LiveReasons.Before : string.Empty);
            if (slow.Length > 0) return $"Left out for {Block}: {string.Join(", ", slow.Select(b => b.Shown))}. Saves {Ms(SavesMs)} (calculated)." + rest;
            // with others left out "every effect is fast" would not be true; what the rest adds still counts
            if (others.Length > 0 && Choice == LiveEffectChoices.Fast) return rest.TrimStart();
            string all = Choice == LiveEffectChoices.All ? $"The effects of {Block} add {Ms(AddsMs)} (calculated)." : $"Every effect of {Block} is fast.";
            return all + rest;
        }
    }

    private static string Ms(double ms) => ms.ToString(ms < 10 ? "0.0" : "0", CultureInfo.InvariantCulture) + " ms";
}
