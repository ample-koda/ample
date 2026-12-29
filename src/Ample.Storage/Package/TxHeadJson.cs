using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Core.Abstractions;

namespace Ample.Storage.Package;

/// <summary>
/// Reads the JSON of the head lines of one package. A package can come from anyone, and a limit on the bytes is none on the memory: every value of a JSON tree costs a hundred
/// bytes or more, so 60 MB of <c>[],[],</c> filled some gigabytes. The text is therefore gone through once as a stream, which counts the values of the whole package and finds
/// a name that is there twice and text that is no text; only then the tree is made, and its values only where they are asked for.
/// </summary>
internal sealed class TxHeadJson
{
    /// <summary>The most names and values in all head lines together: a package of 20,000 files with everything AMPLE writes about them has a quarter of it.</summary>
    public const int MaxValues = 2_000_000;

    private int left = MaxValues;

    /// <summary>Reads the object of a head line.</summary>
    /// <param name="text">The JSON.</param>
    /// <returns>The object, or null: no JSON, no object, a name twice, or half of a surrogate pair is a damaged package and no error of the program (SA-14).</returns>
    /// <exception cref="AmpleException">AMP5421: the package holds too many values.</exception>
    public JsonObject? Read(string text)
    {
        try
        {
            Check(text);
            return JsonNode.Parse(text) as JsonObject;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    // the depth is bounded: the reader refuses more than 64 levels
    private void Check(string text)
    {
        Utf8JsonReader reader = new(Encoding.UTF8.GetBytes(text));
        Stack<HashSet<string>?> names = [];   // one for every object and array around this place
        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.StartObject:
                    names.Push([]);
                    break;
                case JsonTokenType.StartArray:
                    names.Push(null);
                    break;
                case JsonTokenType.EndObject or JsonTokenType.EndArray:
                    names.Pop();
                    continue;
                case JsonTokenType.PropertyName:
                    // GetString throws an InvalidOperationException for half of a surrogate pair
                    if (!names.Peek()!.Add(reader.GetString()!)) throw new JsonException("A name is there twice.");
                    break;
                case JsonTokenType.String when reader.ValueIsEscaped:
                    _ = reader.GetString();
                    break;
            }

            if (--left < 0) throw new AmpleException("AMP5421", $"The package says more than {MaxValues} things about its files: it is not a package AMPLE made.");
        }
    }
}
