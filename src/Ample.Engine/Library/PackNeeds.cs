using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ample.Audio.Engine;
using Ample.Audio.Instruments;
using Ample.Audio.IO;
using Ample.Engine.Doctor;
using Ample.Language;

namespace Ample.Engine.Library;

/// <summary>A sound pack that a song plays and that is not on this computer.</summary>
/// <param name="Id">The name of the pack, from the song (<c>unruly-drums</c>, or <see cref="PackNeeds.SoundFont"/>).</param>
/// <param name="Title">The name people read.</param>
/// <param name="Bytes">The size of the download, or 0 when it is not known.</param>
/// <param name="Known">Whether the pack is on AMPLE's own list: only then it can be fetched.</param>
/// <param name="Blocks">The blocks that play it, in the order of the song.</param>
/// <param name="License">The short label of its licence, shown before it is fetched; empty when the pack is not on the list.</param>
public sealed record PackNeed(string Id, string Title, long Bytes, bool Known, IReadOnlyList<string> Blocks, string License = "");

/// <summary>
/// Which sound packs a song needs and this computer does not have. The names come out of the text of the song; whether a pack may be fetched, and from where, is decided by the list that
/// is part of this program (<see cref="PackCatalog"/> and the pinned SoundFont), never by the song.
/// </summary>
public static partial class PackNeeds
{
    /// <summary>The name of the General MIDI SoundFont pack.</summary>
    public const string SoundFont = "musescore-general";

    // pack:<tier>/<pack>/<set>, or one of the short names pack:<name>
    [GeneratedRegex("""pack:([A-Za-z0-9][A-Za-z0-9_-]*)(?:/([A-Za-z0-9][A-Za-z0-9_-]*))?""", RegexOptions.CultureInvariant)]
    private static partial Regex Named();

    /// <summary>Lists the packs AMPLE can fetch: the pinned SoundFont and the catalog of this program.</summary>
    /// <returns>Name, title, size (0 when it is not known) and the short label of the licence.</returns>
    public static IReadOnlyList<(string Id, string Title, long Bytes, string License)> Known()
    {
        List<(string, string, long, string)> known = [(SoundFont, "General MIDI sounds", 0, "MIT")];
        if (PackCatalog.IndexJson.Length == 0) return known;
        using JsonDocument index = JsonDocument.Parse(PackCatalog.IndexJson);
        foreach (JsonElement pack in index.RootElement.EnumerateArray())
        {
            string? id = pack.TryGetProperty("id", out JsonElement i) ? i.GetString() : null;
            if (string.IsNullOrEmpty(id)) continue;
            string title = pack.TryGetProperty("title", out JsonElement t) && t.GetString() is { Length: > 0 } text ? text : id;
            string? kind = pack.TryGetProperty("licenseKind", out JsonElement l) ? l.GetString() : null, tier = pack.TryGetProperty("tier", out JsonElement r) ? r.GetString() : null;
            string license = PackCatalog.LicenseLabel(PackCatalog.LicenseKindOf(kind, tier ?? string.Empty));
            known.Add((id, title, pack.TryGetProperty("bytes", out JsonElement b) && b.TryGetInt64(out long bytes) ? bytes : 0, license));
        }

        return known;
    }

    /// <summary>Finds the packs that blocks of the song play and that no pack folder holds. Blocks that are switched off do not count.</summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="ampleRoot">The AMPLE folder, or null.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The packs, in the order the song names them.</returns>
    public static IReadOnlyList<PackNeed> Missing(AmpleDocument doc, SpecData spec, string? ampleRoot, string projectRoot)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(spec);
        IReadOnlyList<string> folders = AmpleHome.PackFolders(AmpleHome.DefaultPath(), ampleRoot, projectRoot);
        List<(string Id, List<string> Blocks)> found = [];
        foreach (BlockNode block in doc.Blocks)
        {
            if (block.Skipped || block.Flags.Contains("disabled")) continue;
            foreach (string id in PacksOf(doc, block, spec, projectRoot).Distinct(StringComparer.Ordinal))
            {
                if (IsHere(id, folders)) continue;
                if (found.FirstOrDefault(f => f.Id == id).Blocks is { } blocks) blocks.Add(block.Name);
                else found.Add((id, [block.Name]));
            }
        }

        IReadOnlyList<(string Id, string Title, long Bytes, string License)> known = Known();
        return
        [
            .. found.Select(f =>
            {
                (string Id, string Title, long Bytes, string License) k = known.FirstOrDefault(p => p.Id == f.Id);
                return k.Id is null ? new PackNeed(f.Id, f.Id, 0, false, f.Blocks) : new PackNeed(f.Id, k.Title, k.Bytes, true, f.Blocks, k.License);
            }),
        ];
    }

    /// <summary>
    /// What the installed sample packs of a song are, as text: another pack, another version of it, or a file of it that was replaced gives
    /// another text. Blocks that are switched off do not count.
    /// </summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="ampleRoot">The AMPLE folder, or null.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>A line per pack with the hash it was installed from, and a line per file of it with its size and time.</returns>
    public static string Stamp(AmpleDocument doc, SpecData spec, string? ampleRoot, string projectRoot)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(spec);
        IReadOnlyList<string> folders = AmpleHome.PackFolders(AmpleHome.DefaultPath(), ampleRoot, projectRoot);
        IEnumerable<string> packs = doc.Blocks.Where(b => !b.Skipped && !b.Flags.Contains("disabled"))
            .SelectMany(b => PacksOf(doc, b, spec, projectRoot)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        List<string> lines = [];
        foreach (string id in packs)
        {
            lines.Add("pack " + id);
            foreach (string place in folders.SelectMany(f => new[] { Path.Combine(f, "free", id), Path.Combine(f, "licensed", id) }))
            {
                if (!Directory.Exists(place)) continue;
                string marker = place + ".sha256";
                lines.Add(place + "|" + (File.Exists(marker) ? File.ReadAllText(marker).Trim() : "no marker"));
                lines.AddRange(new DirectoryInfo(place).EnumerateFiles("*", SearchOption.AllDirectories)
                    .Select(f => string.Create(CultureInfo.InvariantCulture, $"{Path.GetRelativePath(place, f.FullName)}|{f.Length}|{f.LastWriteTimeUtc.Ticks}"))
                    .Order(StringComparer.Ordinal));
            }
        }

        return string.Join('\n', lines);
    }

    /// <summary>Gives the text of the song with these blocks switched off, to hear the rest. It is played as a draft and never written.</summary>
    /// <param name="text">The song.</param>
    /// <param name="parse">Parses a text of it.</param>
    /// <param name="blocks">The blocks to leave out.</param>
    /// <returns>The text.</returns>
    public static string Without(string text, Func<string, AmpleDocument> parse, IEnumerable<string> blocks)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(blocks);
        foreach (string block in blocks)
        {
            EditResult off = Edits.AddFlag(parse(text), block, "disabled");
            if (off.Ok) text = Edits.Apply(text, off.Edits);
        }

        return text;
    }

    // the packs a block names on its lines (its settings and its sections, not its comments), and the SoundFont a gm block plays when it names no file of the project
    private static IEnumerable<string> PacksOf(AmpleDocument doc, BlockNode block, SpecData spec, string projectRoot)
    {
        int last = block.CloseLine >= block.Line ? block.CloseLine : block.Line;
        for (int i = block.Line; i <= last && i < doc.Lines.Count; i++)
        {
            foreach (Match match in Named().Matches(Comments.WithoutTrailing(doc.Lines[i]))) yield return NameOf(match.Groups[1].Value, match.Groups[2].Value);
        }

        bool names = block.Parameters.Any(p => p.Name == "file");
        bool plays = spec.Templates.TryGetValue(block.Type, out TemplateSpec? template)
            && template.ParameterSpecs.TryGetValue("file", out TemplateParameterSpec? file) && file.Default == SoundFontAsset.TemplateDefault;
        if (plays && !names && !File.Exists(Path.Combine(projectRoot, "samples", SoundFont, "MuseScore_General.sf2"))) yield return SoundFont;
    }

    private static string NameOf(string first, string second) => first switch
    {
        "free" or "licensed" when second.Length > 0 => second,
        "big-rusty" => "big-rusty-drums",   // the short name of the kit (DrumKitCatalog.Rusty)
        _ => first,
    };

    internal static bool IsHere(string id, IReadOnlyList<string> folders) => id == SoundFont
        ? folders.Any(f => File.Exists(Path.Combine(f, PackReport.SoundFont.Replace('/', Path.DirectorySeparatorChar))))
        : folders.Any(f => Directory.Exists(Path.Combine(f, "free", id)) || Directory.Exists(Path.Combine(f, "licensed", id)));
}
