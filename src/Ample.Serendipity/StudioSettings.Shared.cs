using System.IO;
using System.Text.Json.Nodes;

namespace Ample.Serendipity;

/// <summary>Two Studios on one settings file: each writes only what changed in it, over what the other wrote.</summary>
public sealed partial class StudioSettings
{
    private string? seenPath;    // the file these settings were read from
    private string? seenText;    // its text when it held these settings and nothing of another Studio; empty: there was no file
    private JsonObject? mine;    // these settings at that moment

    // remembers the file as it is now, so that the next save knows what changed here and what changed there
    private void Seen(string path, string text) => (seenPath, seenText, mine) = (Path.GetFullPath(path), text, Node());

    // writes the settings; null text of the file: it cannot be read now
    private bool Write(string path)
    {
        JsonObject own = Node();
        JsonObject all = own;
        string? there = null;
        if (File.Exists(path))
        {
            there = TextOf(path);
            if (there is null) return false;
            if (seenText is not null && there != seenText && Path.GetFullPath(path) == seenPath)
            {
                List<string> bad = [];
                StudioSettings? other = Parsed(there, bad);
                if (bad.Count > 0 && KeepBad(path, there) is null) return false;
                if (other is not null)
                {
                    other.Clean();
                    other.later = LaterOf(there);
                    all = other.Node();
                    TakeOver(all, mine!, own);
                }
            }
        }

        string text = all.ToJsonString(Json);
        if (text != there) SafeFile.Replace(path, text);
        if (seenPath is not null && Path.GetFullPath(path) == seenPath) (seenText, mine) = (own.ToJsonString(Json), own);   // not the text with the values of the other
        return true;
    }

    // puts what differs between before and now into the settings of the other Studio; a list is one value
    private static void TakeOver(JsonObject to, JsonObject before, JsonObject now)
    {
        foreach (string name in before.Select(b => b.Key).Union(now.Select(n => n.Key)).ToArray())
        {
            bool was = before.TryGetPropertyValue(name, out JsonNode? old), holds = now.TryGetPropertyValue(name, out JsonNode? value);
            if (was == holds && JsonNode.DeepEquals(old, value)) continue;
            if (old is JsonObject o && value is JsonObject v && to[name] is JsonObject group) TakeOver(group, o, v);
            else if (holds) to[name] = value?.DeepClone();
            else to.Remove(name);
        }
    }
}
