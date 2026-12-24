namespace Ample.Tracker;

/// <summary>The note byte of a cell. 1 is C-0, 61 is C-5 (a sample at its own rate), 120 is B-9; the rest are not notes.</summary>
public static class TrackerNote
{
    /// <summary>No note.</summary>
    public const byte None = 0;
    /// <summary>C-0.</summary>
    public const byte Min = 1;
    /// <summary>C-5: a sample plays at its own rate.</summary>
    public const byte Middle = 61;
    /// <summary>B-9.</summary>
    public const byte Max = 120;
    /// <summary>The note fades out.</summary>
    public const byte Fade = 251;
    /// <summary>A plugin parameter that glides over the row.</summary>
    public const byte ParameterSmooth = 252;
    /// <summary>A plugin parameter.</summary>
    public const byte Parameter = 253;
    /// <summary>The note stops at once.</summary>
    public const byte Cut = 254;
    /// <summary>The key is released.</summary>
    public const byte Off = 255;

    /// <summary>Whether a byte is a real note.</summary>
    /// <param name="note">The byte.</param>
    /// <returns>True for 1 to 120.</returns>
    public static bool IsNote(byte note) => note >= Min && note <= Max;

    //js: export const emptyCell = Object.freeze(trackerCell(0, 0, 0, 0, 0, 0));
    /// <summary>Whether a cell sets a plugin parameter.</summary>
    /// <param name="note">The byte.</param>
    /// <returns>True for the two parameter notes.</returns>
    public static bool IsParameter(byte note) => note is Parameter or ParameterSmooth;
}

/// <summary>The commands of the volume column.</summary>
public enum VolumeCommand : byte
{
    /// <summary>Empty.</summary>
    None,
    /// <summary>v: sets the volume, 0 to 64.</summary>
    Volume,
    /// <summary>p: sets the pan, 0 to 64.</summary>
    Panning,
    /// <summary>c: volume up on every tick but the first.</summary>
    SlideUp,
    /// <summary>d: volume down on every tick but the first.</summary>
    SlideDown,
    /// <summary>a: volume up on the first tick.</summary>
    FineUp,
    /// <summary>b: volume down on the first tick.</summary>
    FineDown,
    /// <summary>u: sets the vibrato speed.</summary>
    VibratoSpeed,
    /// <summary>h: vibrato with this depth.</summary>
    VibratoDepth,
    /// <summary>l: pan to the left.</summary>
    PanLeft,
    /// <summary>r: pan to the right.</summary>
    PanRight,
    /// <summary>g: glide to the note.</summary>
    TonePortamento,
    /// <summary>f: pitch up.</summary>
    PortamentoUp,
    /// <summary>e: pitch down.</summary>
    PortamentoDown,
    /// <summary>o: starts at a cue point of the sample.</summary>
    Cue,
    /// <summary>?: a value that the format does not define; kept.</summary>
    Raw,
}

/// <summary>The effects, by meaning. The letters per format are in <see cref="TrackerEffects"/>.</summary>
public enum TrackerEffect : byte
{
    /// <summary>No effect; a parameter alone fills the memory of an S3M channel.</summary>
    None,
    /// <summary>Three pitches in turn.</summary>
    Arpeggio,
    /// <summary>Pitch up.</summary>
    PortamentoUp,
    /// <summary>Pitch down.</summary>
    PortamentoDown,
    /// <summary>Glide to the note.</summary>
    TonePortamento,
    /// <summary>Pitch swings.</summary>
    Vibrato,
    /// <summary>Glide on, and slide the volume.</summary>
    TonePortamentoVolumeSlide,
    /// <summary>Vibrato on, and slide the volume.</summary>
    VibratoVolumeSlide,
    /// <summary>Volume swings.</summary>
    Tremolo,
    /// <summary>Sets the pan.</summary>
    Panning8,
    /// <summary>Starts further in the sample.</summary>
    Offset,
    /// <summary>Slides the volume.</summary>
    VolumeSlide,
    /// <summary>Goes to an order.</summary>
    PositionJump,
    /// <summary>Sets the volume.</summary>
    Volume,
    /// <summary>Goes to a row of the next order.</summary>
    PatternBreak,
    /// <summary>Strikes the note again.</summary>
    Retrigger,
    /// <summary>Ticks per row.</summary>
    Speed,
    /// <summary>Beats per minute.</summary>
    Tempo,
    /// <summary>On and off in turn.</summary>
    Tremor,
    /// <summary>E and a sub-command (MOD, XM).</summary>
    ModExtended,
    /// <summary>S and a sub-command (S3M, IT, MPTM).</summary>
    S3mExtended,
    /// <summary>Sets the channel volume.</summary>
    ChannelVolume,
    /// <summary>Slides the channel volume.</summary>
    ChannelVolumeSlide,
    /// <summary>Sets the global volume.</summary>
    GlobalVolume,
    /// <summary>Slides the global volume.</summary>
    GlobalVolumeSlide,
    /// <summary>Releases the key at a tick.</summary>
    KeyOff,
    /// <summary>Vibrato of a quarter of the depth.</summary>
    FineVibrato,
    /// <summary>Pan swings.</summary>
    Panbrello,
    /// <summary>X1 and X2 of FT2.</summary>
    ExtraFinePortamento,
    /// <summary>Slides the pan.</summary>
    PanningSlide,
    /// <summary>Sets the place in the envelopes.</summary>
    EnvelopePosition,
    /// <summary>Plays a MIDI macro.</summary>
    Macro,
    /// <summary>Glides a MIDI macro over the row.</summary>
    MacroSmooth,
    /// <summary>Delay and cut in one.</summary>
    DelayCut,
    /// <summary>More digits for the effect above.</summary>
    ParameterExtension,
    /// <summary>Sets the fine tune.</summary>
    Finetune,
    /// <summary>Glides the fine tune over the row.</summary>
    FinetuneSmooth,
    /// <summary>A command that the format does not define; kept.</summary>
    Raw,
}

/// <summary>One cell of a pattern, as written: memory is never filled in. For the two parameter notes Instrument is the plugin slot,
/// Volume the parameter (0 to 999) and Param the value (0 to 999).</summary>
public readonly record struct TrackerCell(
    byte Note, byte Instrument, VolumeCommand VolumeCommand, ushort Volume, TrackerEffect Effect, ushort Param)
{
    /// <summary>Whether nothing is written.</summary>
    public bool IsEmpty => Note == 0 && Instrument == 0 && VolumeCommand == VolumeCommand.None && Effect == TrackerEffect.None && Param == 0;
}
