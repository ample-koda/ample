using System.Text.Json.Nodes;
using Ample.Language;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>Which editor a block has, twin of web/lib/block-editor.mjs. The Studio has a window of its own for more blocks; to the web they are all the window with the controls.</summary>
public sealed class BlockOpeningTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "block-opening";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["editor"] = a =>
        {
            BlockNode block = new() { Name = "b", Type = a.Word("type") };
            block.Parameters.AddRange((a["writes"]?.AsArray() ?? []).Select(n => new Parameter(n!.GetValue<string>(), "1", 0)));
            return BlockOpening.Of(block, TwinSong.Spec.Templates[block.Type]) switch
            {
                BlockEditor.Patterns => "steps",
                BlockEditor.Rack or BlockEditor.Tracker or BlockEditor.Roll or BlockEditor.Melody or BlockEditor.Lyrics or BlockEditor.Mixer or BlockEditor.Properties
                    => BlockOpening.Of(block, TwinSong.Spec.Templates[block.Type]).ToString().ToLowerInvariant(),
                _ => "window",
            };
        },
    };
}
