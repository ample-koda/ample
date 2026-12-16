using System.Text.Json;

namespace Ample.Audio.Engine;

/// <summary>The tip of one set of a downloadable audio pack: how to use it (the value to write, the voices or the range, what to watch).</summary>
/// <param name="Tier">The tier folder of the pack (free or licensed).</param>
/// <param name="Pack">The pack id.</param>
/// <param name="Set">The set (the folder inside the pack).</param>
/// <param name="Text">The tip. It suggests; it never changes how the set sounds.</param>
public sealed record PackSetTip(string Tier, string Pack, string Set, string Text)
{
    /// <summary>Gets the value a song writes for the set (<c>kit</c> or <c>set</c>): <c>pack:&lt;tier&gt;/&lt;pack&gt;/&lt;set&gt;</c>.</summary>
    public string Value => $"pack:{Tier}/{Pack}/{Set}";
}

/// <summary>
/// The catalog of AMPLE's downloadable audio packs that ships inside the program (<c>audio-packs/packs-index.json</c>, written by
/// <c>tools/build-sample-pack-zips.mjs</c> from <c>audio-packs/packs.json</c>): the pinned zips and the tip of every set. The one reader of it for
/// <c>ample packs</c>, <c>/api/sampleset/list</c> and the assistant's <c>ample_project</c>. A tip lives in the catalog and not in the set's
/// <c>set.json</c>: installed packs get it without new zips, and the plan of a set (which pins the hash of its <c>set.json</c>) does not change.
/// </summary>
public static class PackCatalog
{
    /// <summary>The name of the embedded catalog.</summary>
    public const string ResourceName = "audio-packs-index.json";

    /// <summary>
    /// The licence kinds of a pack (<c>licenseKind</c> in the catalog): a real CC0 dedication, "free to use" (the author only says it is free,
    /// with no licence text), a credit is needed (CC BY).
    /// </summary>
    public static readonly IReadOnlyList<string> LicenseKinds = ["cc0", "free", "credit"];

    /// <summary>The short label of a licence kind, the one place that words it (AMPLE Tune-up, <c>ample packs</c>, the health check).</summary>
    /// <param name="kind">The kind: cc0, free or credit.</param>
    /// <returns>"CC0", "Free to use" or "Credit needed"; "Free to use" for a kind that is not known (never claims more than free).</returns>
    public static string LicenseLabel(string? kind) => kind switch
    {
        "cc0" => "CC0",
        "credit" => "Credit needed",
        _ => "Free to use",
    };

    /// <summary>The kind of a catalog entry: its <c>licenseKind</c> when valid, else credit for the tier licensed and free for the rest.</summary>
    /// <param name="kind">The <c>licenseKind</c> of the entry (may be empty).</param>
    /// <param name="tier">The tier of the pack.</param>
    /// <returns>One of <see cref="LicenseKinds"/>.</returns>
    public static string LicenseKindOf(string? kind, string tier) => kind is not null && LicenseKinds.Contains(kind) ? kind : tier == "licensed" ? "credit" : "free";

    /// <summary>The longest tip that is read; a longer one is left out.</summary>
    public const int MaxTipLength = 600;

    private static readonly Lazy<string> Embedded = new(ReadEmbedded);
    private static readonly Lazy<IReadOnlyList<PackSetTip>> EmbeddedTips = new(() => TipsOf(Embedded.Value));

    /// <summary>Gets the text of the catalog that ships with this program (empty when it is missing).</summary>
    public static string IndexJson => Embedded.Value;

    /// <summary>Gets the tips of the catalog that ships with this program, in the order of the catalog.</summary>
    public static IReadOnlyList<PackSetTip> Tips => EmbeddedTips.Value;

    /// <summary>Reads the tips of a catalog (an array of packs, each with <c>tips</c>: set name to text). Anything that is not valid is left out.</summary>
    /// <param name="json">The catalog.</param>
    /// <returns>The tips.</returns>
    public static IReadOnlyList<PackSetTip> TipsOf(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        List<PackSetTip> tips = [];
        using JsonDocument document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array) return [];
        foreach (JsonElement pack in document.RootElement.EnumerateArray())
        {
            if (pack.ValueKind != JsonValueKind.Object) continue;
            string id = Text(pack, "id"), tier = Text(pack, "tier");
            if (!ValidName(id) || tier is not ("free" or "licensed")) continue;
            if (!pack.TryGetProperty("tips", out JsonElement map) || map.ValueKind != JsonValueKind.Object) continue;
            foreach (JsonProperty tip in map.EnumerateObject())
            {
                string? text = tip.Value.ValueKind == JsonValueKind.String ? tip.Value.GetString() : null;
                if (ValidName(tip.Name) && text is { Length: > 0 and <= MaxTipLength }) tips.Add(new PackSetTip(tier, id, tip.Name, text));
            }
        }

        return tips;
    }

    /// <summary>The tip of the set a <c>kit</c> or <c>set</c> value names (<c>pack:free/unruly-drums/kit</c>, or the alias <c>pack:big-rusty</c>), or null.</summary>
    /// <param name="folder">The value as the song writes it.</param>
    /// <param name="tips">The tips to search (the embedded ones when null).</param>
    /// <returns>The tip, or null when the value is not a set of the catalog or the set has no tip.</returns>
    public static string? TipOf(string? folder, IReadOnlyList<PackSetTip>? tips = null)
    {
        if (string.IsNullOrEmpty(folder)) return null;
        string value = folder == DrumKits.Rusty ? DrumKits.RustyFolder : folder.TrimEnd('/');
        return (tips ?? Tips).FirstOrDefault(t => string.Equals(t.Value, value, StringComparison.Ordinal))?.Text;
    }

    /// <summary>The tips of the sets that are installed (found in one of the pack folders AMPLE searches), in the order of the catalog.</summary>
    /// <param name="ampleRoot">The AMPLE folder, or null.</param>
    /// <param name="projectRoot">The project folder, or null.</param>
    /// <returns>The tips of the installed sets.</returns>
    public static IReadOnlyList<PackSetTip> Installed(string? ampleRoot, string? projectRoot)
    {
        IReadOnlyList<string> roots = IO.AmpleHome.PackFolders(IO.AmpleHome.DefaultPath(), ampleRoot, projectRoot);
        return [.. Tips.Where(t => roots.Any(root => Directory.Exists(Path.Combine(root, t.Tier, t.Pack, t.Set))))];
    }

    private static string Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;

    private static bool ValidName(string name) => name.Length is > 0 and <= 64 && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    private static string ReadEmbedded()
    {
        using Stream? stream = typeof(PackCatalog).Assembly.GetManifestResourceStream(ResourceName);
        if (stream is null) return string.Empty;
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }
}
