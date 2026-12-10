using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// "Save selection as template" (plan/native-studio-gaps.md B11), in the format the web Studio writes and reads (web/lib/template-model.mjs, web/app/project-templates.js): a JSON
/// file in the folder <c>templates</c> of the project with <c>format</c> 1, an <c>id</c> made from the name, the <c>name</c>, a note (<c>say</c>), <c>tags</c>, the <c>source</c> (the
/// chosen blocks as written, without the links from blocks that were not chosen) and <c>settings</c> (none from the native Studio yet: choosing values as settings is a later step).
/// </summary>
public static class ProjectTemplates
{
    /// <summary>The folder of the templates in a project.</summary>
    public const string Folder = "templates";

    /// <summary>Makes the id of a template from its name, as the web does: lower case letters and digits joined by "-", or "template".</summary>
    /// <param name="name">The name.</param>
    /// <returns>The id.</returns>
    public static string IdOf(string name)
    {
        StringBuilder id = new();
        bool dash = false;
        foreach (char c in (name ?? string.Empty).ToLowerInvariant())
        {
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                if (dash && id.Length > 0) id.Append('-');
                id.Append(c);
                dash = false;
            }
            else
            {
                dash = true;
            }
        }

        return id.Length == 0 ? "template" : id.ToString();
    }

    /// <summary>The source of a template: the chosen blocks as written, in the order of the song, a blank line between, without the links from blocks that were not chosen.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="blocks">The chosen blocks.</param>
    /// <returns>The source and the links that were left out (block, the block it read from).</returns>
    public static (string Source, IReadOnlyList<(string Block, string From)> LeftOut) SourceOf(AmpleDocument doc, IEnumerable<string> blocks)
    {
        ArgumentNullException.ThrowIfNull(doc);
        HashSet<string> wanted = new(blocks ?? [], StringComparer.Ordinal);
        List<string> parts = [];
        List<(string, string)> leftOut = [];
        foreach (BlockNode b in doc.Blocks.Where(b => wanted.Contains(b.Name) && b.CloseLine >= 0).OrderBy(b => b.Line))
        {
            Dictionary<int, FromLine> froms = b.Froms.ToDictionary(f => f.Line);
            List<string> kept = [];
            for (int i = b.Line; i <= b.CloseLine; i++)
            {
                if (froms.TryGetValue(i, out FromLine? from) && !wanted.Contains(from.Block))
                {
                    leftOut.Add((b.Name, from.Block));
                    continue;
                }

                kept.Add(doc.Lines[i].TrimEnd());
            }

            parts.Add(string.Join("\n", kept));
        }

        return (string.Join("\n\n", parts), leftOut);
    }

    /// <summary>Makes the text of a template file.</summary>
    /// <param name="name">The name people read.</param>
    /// <param name="say">A note about it.</param>
    /// <param name="tags">Tags.</param>
    /// <param name="source">The source (from <see cref="SourceOf"/>).</param>
    /// <returns>The id and the JSON text (indented, with a line end at the end, as the web writes it), or the reason it cannot be made.</returns>
    public static (string? Id, string? Json, string? Error) Make(string name, string say, IEnumerable<string> tags, string source)
    {
        if (string.IsNullOrWhiteSpace(name)) return (null, null, "Give the template a name.");
        if (string.IsNullOrWhiteSpace(source)) return (null, null, "Choose the blocks first: a template is made from the chosen blocks.");
        string id = IdOf(name);
        JsonObject template = new()
        {
            ["format"] = 1,
            ["id"] = id,
            ["name"] = name.Trim(),
            ["say"] = (say ?? string.Empty).Trim(),
            ["tags"] = new JsonArray([.. (tags ?? []).Select(t => t.Trim()).Where(t => t.Length > 0).Select(t => (JsonNode)t)]),
            ["source"] = source,
            ["settings"] = new JsonArray(),
        };
        string json = template.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        return (id, json.Replace("\r\n", "\n", StringComparison.Ordinal) + "\n", null);
    }

    /// <summary>The project-relative path of a template file.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The path ("templates/id.json").</returns>
    public static string PathOf(string id) => Folder + "/" + id + ".json";
}
