using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Ample.Tracker;

public abstract partial record TrackerEditCommand
{
    private static readonly JsonSerializerOptions Json = Options();

    public partial string ToJson() => JsonSerializer.Serialize<TrackerEditCommand>(this, Json);

    public static partial TrackerEditCommand FromJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        try
        {
            return JsonSerializer.Deserialize<TrackerEditCommand>(json, Json) ?? throw new JsonException("A command is an object with its op.");
        }
        catch (NotSupportedException wrong)
        {
            // An object without an op: there is no command to make.
            throw new JsonException("A command is an object with its op.", wrong);
        }
    }

    // A field that is not there has the default of its command, a list is empty; everything else has to be there. A field that no
    // command has is a mistake of whoever wrote it, and is said.
    private static JsonSerializerOptions Options()
    {
        JsonSerializerOptions options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            AllowOutOfOrderMetadataProperties = true,
            MaxDepth = 8,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { Lists } },
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, false));
        options.MakeReadOnly();
        return options;
    }

    private static void Lists(JsonTypeInfo type)
    {
        foreach (JsonPropertyInfo property in type.Properties)
        {
            if (property.PropertyType != typeof(ImmutableArray<int>) && property.PropertyType != typeof(ImmutableArray<TrackerCellText>)) continue;
            property.IsRequired = false;
            property.ShouldSerialize = static (_, value) => value is not ImmutableArray<int> { IsDefault: true } and not ImmutableArray<TrackerCellText> { IsDefault: true };
        }
    }
}
