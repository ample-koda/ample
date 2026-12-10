using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>One version of a name of a kit: its value and the <c>ample N</c> it belongs to (null for a later revision that no ample N plays by default).</summary>
/// <param name="Version">The value written after <c>version</c>.</param>
/// <param name="Ample">The ample N, or null.</param>
public sealed record KitVersion(string Version, int? Ample);

/// <summary>The names a built-in kit takes (<c>kit 808 classic</c>) with their versions, and the name a song of each <c>ample N</c> plays when none is written.</summary>
/// <param name="Voices">The voices of the kit, in table order.</param>
/// <param name="ByAmple">Per ample N, the name it plays (ascending N).</param>
/// <param name="Names">The names, each with its versions in order.</param>
public sealed record KitNameTable(IReadOnlyList<string> Voices, IReadOnlyList<(int Ample, string Name)> ByAmple, IReadOnlyList<(string Name, IReadOnlyList<KitVersion> Versions)> Names)
{
    /// <summary>The name a song of ample N plays when the kit line writes none: the entry of the highest N not above it, else the first.</summary>
    public string DefaultName(int ample) => ByAmple.LastOrDefault(e => e.Ample <= ample) is { Name: { } name } ? name : ByAmple[0].Name;

    /// <summary>The versions of a name, or null when the kit has no such name.</summary>
    public IReadOnlyList<KitVersion>? VersionsOf(string name) => Names.FirstOrDefault(n => n.Name == name).Versions;

    /// <summary>The version of a name a song of ample N plays when none is written: the last that belongs to an N not above it, else the first.</summary>
    public string DefaultVersion(string name, int ample)
    {
        IReadOnlyList<KitVersion> versions = VersionsOf(name) ?? throw new ArgumentException($"no name {name}", nameof(name));
        return versions.LastOrDefault(v => v.Ample is { } n && n <= ample)?.Version ?? versions[0].Version;
    }
}

/// <summary>A choice of name and version, for the whole kit or one voice.</summary>
/// <param name="Name">The name.</param>
/// <param name="Version">The version.</param>
public readonly record struct KitChoice(string Name, string Version);

/// <summary>
/// A built-in kit with the name and version of its sounds as a song writes it: <c>808</c>, <c>808 classic</c>, <c>808 modern { version 2 }</c>,
/// <c>808 modern { crash classic  ride modern { version 2 } }</c> (one voice), <c>808 { version 1 }</c>. The same text works in kit, fallback and the folders of map.
/// </summary>
/// <param name="Kit">The kit.</param>
/// <param name="Choice">The name and version of the kit.</param>
/// <param name="Voices">The voices with a choice of their own, in the order of the kit's voices.</param>
/// <param name="Warnings">What could not be read or is not known (AMP1149), each with what plays instead.</param>
public sealed record KitReference(string Kit, KitChoice Choice, IReadOnlyList<(string Voice, KitChoice Choice)> Voices, IReadOnlyList<string> Warnings)
{
    /// <summary>One text per sound: the same kit, names and versions give the same key.</summary>
    public string Key => Kit + " " + Choice.Name + " " + Choice.Version + string.Concat(Voices.Select(v => $"|{v.Voice} {v.Choice.Name} {v.Choice.Version}"));
}

public static partial class DrumKitCatalog
{
    /// <summary>The code of the warning for a name, a version or a voice a kit does not know.</summary>
    public const string UnknownChoiceCode = "AMP1149";

    [GeneratedRegex(@"[{}]|[^\s{};]+", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Token();

    /// <summary>Whether a value names a built-in kit made of voices (its first word is one, whatever names and versions follow).</summary>
    /// <param name="value">The value, without quotes.</param>
    public static bool IsTableKit(string? value) => KitOf(value) is not null;

    /// <summary>The built-in kit a value starts with, or null.</summary>
    /// <param name="value">The value, without quotes.</param>
    public static string? KitOf(string? value)
    {
        string text = (value ?? string.Empty).Trim();
        int end = 0;
        while (end < text.Length && !char.IsWhiteSpace(text[end]) && text[end] != '{') end++;
        string kit = text[..end];
        return Names.ContainsKey(kit) && (end == text.Length || char.IsWhiteSpace(text[end]) || text[end] == '{') ? kit : null;
    }

    /// <summary>
    /// Reads a kit reference for a song of ample N: no name is the name of that N, no version the version of the name for that N; a version without a name picks the
    /// name that has it. A name, version or voice the kit does not know is a warning and plays the default.
    /// </summary>
    /// <param name="value">The value, without quotes.</param>
    /// <param name="ample">The ample N the block is read as (the build reads every block as the current one: an older song is carried by its steps).</param>
    /// <returns>The reference, or null when the value is not a built-in kit made of voices.</returns>
    public static KitReference? Reference(string? value, int ample = AmpleVersions.Current)
    {
        if (KitOf(value) is not { } kit) return null;
        KitNameTable table = Names[kit];
        List<string> warnings = [];
        List<string> tokens = [.. Token().Matches(value!.Trim()).Select(m => m.Value).Skip(1)];
        int at = 0;
        string? Next() => at < tokens.Count ? tokens[at] : null;
        bool IsWord(string? t) => t is not null and not "{" and not "}";

        string? name = IsWord(Next()) ? tokens[at++] : null;
        string? version = null;
        List<(string Voice, string? Name, string? Version)> voices = [];
        bool bad = false;

        // { version V } of a voice; null when there is none, "" when it cannot be read
        string? Braced()
        {
            if (Next() != "{") return null;
            at++;
            string? found = null;
            if (Next() == "version" && at + 1 < tokens.Count && IsWord(tokens[at + 1]))
            {
                found = tokens[at + 1];
                at += 2;
            }

            if (Next() != "}" || found is null) return string.Empty;
            at++;
            return found;
        }

        if (Next() == "{")
        {
            at++;
            while (!bad && Next() is { } t && t != "}")
            {
                if (!IsWord(t))
                {
                    bad = true;
                    break;
                }

                at++;
                if (t == "version")
                {
                    if (!IsWord(Next())) bad = true;
                    else version = tokens[at++];
                    continue;
                }

                string? voiceName = IsWord(Next()) && Next() != "version" && !table.Voices.Contains(Next()!) ? tokens[at++] : null;
                string? voiceVersion = Braced();
                if (voiceVersion == string.Empty) bad = true;
                voices.Add((t, voiceName, voiceVersion));
            }

            if (Next() != "}") bad = true;
            else at++;
        }

        if (at < tokens.Count) bad = true;
        if (bad)
        {
            warnings.Add($"{UnknownChoiceCode}: kit {kit}: \"{value!.Trim()}\" cannot be read (write {kit} <name> {{ version <value>  <voice> <name> }}); plays {kit} {table.DefaultName(ample)}.");
            name = null;
            version = null;
            voices.Clear();
        }

        KitChoice kitChoice = Choose(kit, table, name, version, ample, null, warnings);
        List<(string Voice, KitChoice Choice)> chosen = [];
        foreach ((string voice, string? voiceName, string? voiceVersion) in voices)
        {
            if (!table.Voices.Contains(voice))
            {
                warnings.Add($"{UnknownChoiceCode}: kit {kit} has no voice \"{voice}\" (known: {string.Join(", ", table.Voices)}).");
                continue;
            }

            chosen.RemoveAll(c => c.Voice == voice);
            chosen.Add((voice, Choose(kit + " " + voice, table, voiceName, voiceVersion, ample, kitChoice, warnings)));
        }

        chosen.Sort((a, b) => IndexOf(table.Voices, a.Voice).CompareTo(IndexOf(table.Voices, b.Voice)));
        return new KitReference(kit, kitChoice, chosen, warnings);
    }

    private static int IndexOf(IReadOnlyList<string> list, string item)
    {
        for (int i = 0; i < list.Count; i++)
            if (list[i] == item) return i;
        return -1;
    }

    // the name and version of the kit (inherit null) or of one voice (inherit: the kit's choice, which a voice without its own name and version keeps)
    private static KitChoice Choose(string what, KitNameTable table, string? name, string? version, int ample, KitChoice? inherit, List<string> warnings)
    {
        string known = string.Join(", ", table.Names.Select(n => n.Name));
        string fallbackName = inherit?.Name ?? table.DefaultName(ample);
        if (name is not null && table.VersionsOf(name) is null)
        {
            warnings.Add($"{UnknownChoiceCode}: kit {what}: no name \"{name}\" (known: {known}); plays {fallbackName}.");
            name = null;
        }

        if (name is null && version is not null)
        {
            // a version alone: the name that has it, when one does
            string[] having = [.. table.Names.Where(n => n.Versions.Any(v => v.Version == version)).Select(n => n.Name)];
            if (having.Length == 1) name = having[0];
        }

        if (name is null && version is null && inherit is { } same) return same;
        name ??= fallbackName;
        string defaultVersion = inherit is { } kitChoice && kitChoice.Name == name ? kitChoice.Version : table.DefaultVersion(name, ample);
        if (version is not null && table.VersionsOf(name)!.All(v => v.Version != version))
        {
            string versions = string.Join(", ", table.VersionsOf(name)!.Select(v => v.Version));
            warnings.Add($"{UnknownChoiceCode}: kit {what}: {name} has no version \"{version}\" (known: {versions}); plays version {defaultVersion}.");
            version = null;
        }

        return new KitChoice(name, version ?? defaultVersion);
    }

    /// <summary>
    /// The value an <c>ample N</c> block meant, written out for the current version: the name (and the version, when it differs) that N played where the value writes
    /// none, so the sound stays the same. Any other value comes back as it is.
    /// </summary>
    /// <param name="value">The value as written (quotes kept).</param>
    /// <param name="ample">The ample N of the block.</param>
    public static string Explicit(string value, int ample)
    {
        ArgumentNullException.ThrowIfNull(value);
        string bare = value.Trim().Trim('"').Trim();
        if (KitOf(bare) is not { } kit || Reference(bare, ample) is not { Warnings.Count: 0 } then || Reference(bare) is not { } now || then.Key == now.Key) return value;
        KitNameTable table = Names[kit];
        string rest = bare[kit.Length..].TrimStart();
        if (rest.Length > 0 && rest[0] != '{') return value;   // a written name with no version: its default version is the same in every N today
        string written = kit + " " + then.Choice.Name;
        if (then.Choice.Version != table.DefaultVersion(then.Choice.Name, AmpleVersions.Current) && !rest.Contains("version", StringComparison.Ordinal))
        {
            written += " { version " + then.Choice.Version + " }";
        }

        string replaced = written + (rest.Length > 0 ? " " + rest : string.Empty);
        return value.Replace(bare, replaced, StringComparison.Ordinal);
    }
}
