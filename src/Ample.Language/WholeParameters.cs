namespace Ample.Language;

/// <summary>Parameters that count something or move in fixed steps: a decimal part is not used, and the check says so (AMP2100).</summary>
public static class WholeParameters
{
    /// <summary>True when the parameter of the block type takes whole numbers only.</summary>
    /// <param name="blockType">The type of the block.</param>
    /// <param name="name">The name of the parameter.</param>
    public static bool Is(string blockType, string name) => (blockType, name) is ("arpeggiator", "octaves") or ("bitcrusher", "bits" or "downsample")
        or ("import-audio", "tail-bars") or ("phaser", "stages") or ("chord", "inversion") or ("transpose", "semitones") or ("midi-humanize", "velocity" or "timing") or ("strum", "spread")
        or ("delay-llama", "unison") or ("drums", "steps") or ("gm", "bank" or "program" or "channel") or ("chop", "repeat")
        or ("marbles", "t-bias" or "jitter" or "deja-vu" or "length" or "spread" or "x-bias" or "steps" or "root" or "gate" or "velocity")
        or ("sampler", "root") or ("vocoder", "bands") or ("follow", "baseline_window")
        or ("midi-clip", "ppq" or "bars" or "bend_range") or ("midi" or "drums", "bars") or ("click", "per_beat") or ("mixer" or "bus", "inputs")
        or ("ace-music" or "ai-voice", "steps" or "lm_top_k") or ("variants", "count") or ("choir", "voices") or ("master", "slice_from" or "slice_to");
}
