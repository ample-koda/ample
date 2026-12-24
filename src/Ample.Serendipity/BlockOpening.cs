using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What opens when a block is opened: the window that belongs to its kind, or its values in Properties.</summary>
public enum BlockEditor
{
    /// <summary>Its values in Properties: a block without a window of its own.</summary>
    Properties,

    /// <summary>The knobs of a synth.</summary>
    Synth,

    /// <summary>The knobs of a sampler.</summary>
    Sampler,

    /// <summary>The OPL sound.</summary>
    Opl,

    /// <summary>The voices of a drum-voice block.</summary>
    DrumVoice,

    /// <summary>The steps of a drums or guitar block.</summary>
    Patterns,

    /// <summary>The piano roll with its notes.</summary>
    Roll,

    /// <summary>The melody or chord editor of a clip that is written that way.</summary>
    Melody,

    /// <summary>The tab Mixer.</summary>
    Mixer,

    /// <summary>The channel rack.</summary>
    Rack,

    /// <summary>The tracker.</summary>
    Tracker,

    /// <summary>The words of a lyrics block.</summary>
    Lyrics,

    /// <summary>The Delay Llama window.</summary>
    Llama,

    /// <summary>The own window of a plugin.</summary>
    Plugin,

    /// <summary>All its controls in a window: an effect.</summary>
    Controls,
}

/// <summary>Which editor a block has. Pure: SongDocument.OpenBlock opens it.</summary>
public static class BlockOpening
{
    /// <summary>The editor of a block.</summary>
    /// <param name="block">The block.</param>
    /// <param name="template">Its template, or null.</param>
    /// <param name="pluginWindow">Whether a plugin with a window of its own plays it.</param>
    /// <returns>The editor; every block has one, at least Properties.</returns>
    public static BlockEditor Of(BlockNode block, TemplateSpec? template, bool pluginWindow = false)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (pluginWindow) return BlockEditor.Plugin;
        return block.Type switch
        {
            "synth" => BlockEditor.Synth,
            "sampler" => BlockEditor.Sampler,
            "opl" => BlockEditor.Opl,
            "drum-voice" => BlockEditor.DrumVoice,
            "drums" or "guitar" => BlockEditor.Patterns,
            "midi-clip" => block.Parameters.Any(p => p.Name is "melody" or "chords") && block.Parameters.All(p => p.Name != "notes") ? BlockEditor.Melody : BlockEditor.Roll,
            "midi" => BlockEditor.Roll,
            "mixer" or "bus" or "master" => BlockEditor.Mixer,
            "sequencer" => BlockEditor.Rack,
            "tracker" => BlockEditor.Tracker,
            "lyrics" => BlockEditor.Lyrics,
            "delay-llama" => BlockEditor.Llama,
            _ => EffectBlocks.IsEffect(template) && template!.ParameterSpecs.Count > 0 ? BlockEditor.Controls : BlockEditor.Properties,
        };
    }
}
