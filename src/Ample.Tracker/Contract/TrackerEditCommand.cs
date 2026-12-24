using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Ample.Tracker;

/// <summary>One operation on a tracker text. The same JSON (field <c>op</c>) comes from the web, the Studio, the command line and the
/// assistant. Channels, samples, instruments and tunings count from 1; patterns, rows, orders and frames from 0.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "op", UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization)]
[JsonDerivedType(typeof(TrackerEditCommand.SetCell), "set")]
[JsonDerivedType(typeof(TrackerEditCommand.SetMany), "set-many")]
[JsonDerivedType(typeof(TrackerEditCommand.TypeNote), "type-note")]
[JsonDerivedType(typeof(TrackerEditCommand.Clear), "clear")]
[JsonDerivedType(typeof(TrackerEditCommand.Paste), "paste")]
[JsonDerivedType(typeof(TrackerEditCommand.Transpose), "transpose")]
[JsonDerivedType(typeof(TrackerEditCommand.ChangeInstrument), "change-instrument")]
[JsonDerivedType(typeof(TrackerEditCommand.Interpolate), "interpolate")]
[JsonDerivedType(typeof(TrackerEditCommand.Amplify), "amplify")]
[JsonDerivedType(typeof(TrackerEditCommand.Randomize), "randomize")]
[JsonDerivedType(typeof(TrackerEditCommand.ReverseRows), "reverse-rows")]
[JsonDerivedType(typeof(TrackerEditCommand.SwapChannels), "swap-channels")]
[JsonDerivedType(typeof(TrackerEditCommand.Grow), "grow")]
[JsonDerivedType(typeof(TrackerEditCommand.Shrink), "shrink")]
[JsonDerivedType(typeof(TrackerEditCommand.Spread), "spread")]
[JsonDerivedType(typeof(TrackerEditCommand.FindReplace), "find-replace")]
[JsonDerivedType(typeof(TrackerEditCommand.InsertRow), "insert-row")]
[JsonDerivedType(typeof(TrackerEditCommand.DeleteRow), "delete-row")]
[JsonDerivedType(typeof(TrackerEditCommand.Rotate), "rotate")]
[JsonDerivedType(typeof(TrackerEditCommand.OrderSet), "order-set")]
[JsonDerivedType(typeof(TrackerEditCommand.OrderInsert), "order-insert")]
[JsonDerivedType(typeof(TrackerEditCommand.OrderDelete), "order-delete")]
[JsonDerivedType(typeof(TrackerEditCommand.OrderMove), "order-move")]
[JsonDerivedType(typeof(TrackerEditCommand.OrderDuplicate), "order-duplicate")]
[JsonDerivedType(typeof(TrackerEditCommand.MakeUnique), "make-unique")]
[JsonDerivedType(typeof(TrackerEditCommand.SequenceAdd), "sequence-add")]
[JsonDerivedType(typeof(TrackerEditCommand.SequenceDelete), "sequence-delete")]
[JsonDerivedType(typeof(TrackerEditCommand.SequenceSet), "sequence-set")]
[JsonDerivedType(typeof(TrackerEditCommand.PatternAdd), "pattern-add")]
[JsonDerivedType(typeof(TrackerEditCommand.PatternDelete), "pattern-delete")]
[JsonDerivedType(typeof(TrackerEditCommand.PatternDuplicate), "pattern-duplicate")]
[JsonDerivedType(typeof(TrackerEditCommand.PatternSplit), "pattern-split")]
[JsonDerivedType(typeof(TrackerEditCommand.PatternJoin), "pattern-join")]
[JsonDerivedType(typeof(TrackerEditCommand.PatternResize), "pattern-resize")]
[JsonDerivedType(typeof(TrackerEditCommand.PatternSet), "pattern-set")]
[JsonDerivedType(typeof(TrackerEditCommand.PatternsRenumber), "patterns-renumber")]
[JsonDerivedType(typeof(TrackerEditCommand.PatternsRemoveUnused), "patterns-remove-unused")]
[JsonDerivedType(typeof(TrackerEditCommand.ChannelAdd), "channel-add")]
[JsonDerivedType(typeof(TrackerEditCommand.ChannelDelete), "channel-delete")]
[JsonDerivedType(typeof(TrackerEditCommand.ChannelMove), "channel-move")]
[JsonDerivedType(typeof(TrackerEditCommand.ChannelDuplicate), "channel-duplicate")]
[JsonDerivedType(typeof(TrackerEditCommand.ChannelSet), "channel-set")]
[JsonDerivedType(typeof(TrackerEditCommand.InstrumentAdd), "instrument-add")]
[JsonDerivedType(typeof(TrackerEditCommand.InstrumentDelete), "instrument-delete")]
[JsonDerivedType(typeof(TrackerEditCommand.InstrumentDuplicate), "instrument-duplicate")]
[JsonDerivedType(typeof(TrackerEditCommand.InstrumentMove), "instrument-move")]
[JsonDerivedType(typeof(TrackerEditCommand.InstrumentSet), "instrument-set")]
[JsonDerivedType(typeof(TrackerEditCommand.MapSet), "map-set")]
[JsonDerivedType(typeof(TrackerEditCommand.MapTranspose), "map-transpose")]
[JsonDerivedType(typeof(TrackerEditCommand.EnvelopeSet), "envelope-set")]
[JsonDerivedType(typeof(TrackerEditCommand.EnvelopePointEdit), "envelope-point")]
[JsonDerivedType(typeof(TrackerEditCommand.EnvelopeShape), "envelope-shape")]
[JsonDerivedType(typeof(TrackerEditCommand.ToInstruments), "modulate-to-instruments")]
[JsonDerivedType(typeof(TrackerEditCommand.InstrumentTuning), "instrument-tuning")]
[JsonDerivedType(typeof(TrackerEditCommand.SampleAdd), "sample-add")]
[JsonDerivedType(typeof(TrackerEditCommand.SampleReplace), "sample-replace")]
[JsonDerivedType(typeof(TrackerEditCommand.SampleDelete), "sample-delete")]
[JsonDerivedType(typeof(TrackerEditCommand.SampleDuplicate), "sample-duplicate")]
[JsonDerivedType(typeof(TrackerEditCommand.SampleMove), "sample-move")]
[JsonDerivedType(typeof(TrackerEditCommand.SampleSet), "sample-set")]
[JsonDerivedType(typeof(TrackerEditCommand.LoopSet), "loop-set")]
[JsonDerivedType(typeof(TrackerEditCommand.LoopFind), "loop-find")]
[JsonDerivedType(typeof(TrackerEditCommand.CuesSet), "cues-set")]
[JsonDerivedType(typeof(TrackerEditCommand.Slice), "slice")]
[JsonDerivedType(typeof(TrackerEditCommand.OplSet), "opl-set")]
[JsonDerivedType(typeof(TrackerEditCommand.Crop), "crop")]
[JsonDerivedType(typeof(TrackerEditCommand.CutRange), "cut-range")]
[JsonDerivedType(typeof(TrackerEditCommand.Silence), "silence")]
[JsonDerivedType(typeof(TrackerEditCommand.Fade), "fade")]
[JsonDerivedType(typeof(TrackerEditCommand.AmplifySample), "amplify-sample")]
[JsonDerivedType(typeof(TrackerEditCommand.NormalizeSample), "normalize-sample")]
[JsonDerivedType(typeof(TrackerEditCommand.ReverseSample), "reverse-sample")]
[JsonDerivedType(typeof(TrackerEditCommand.Invert), "invert")]
[JsonDerivedType(typeof(TrackerEditCommand.RemoveDc), "remove-dc")]
[JsonDerivedType(typeof(TrackerEditCommand.MixPaste), "mix-paste")]
[JsonDerivedType(typeof(TrackerEditCommand.InsertSound), "insert")]
[JsonDerivedType(typeof(TrackerEditCommand.ToMono), "to-mono")]
[JsonDerivedType(typeof(TrackerEditCommand.ToStereo), "to-stereo")]
[JsonDerivedType(typeof(TrackerEditCommand.To8Bit), "to-8-bit")]
[JsonDerivedType(typeof(TrackerEditCommand.To16Bit), "to-16-bit")]
[JsonDerivedType(typeof(TrackerEditCommand.Resample), "resample")]
[JsonDerivedType(typeof(TrackerEditCommand.CrossfadeLoop), "crossfade-loop")]
[JsonDerivedType(typeof(TrackerEditCommand.UnrollPingPong), "unroll-ping-pong")]
[JsonDerivedType(typeof(TrackerEditCommand.Draw), "draw")]
[JsonDerivedType(typeof(TrackerEditCommand.TuningAdd), "tuning-add")]
[JsonDerivedType(typeof(TrackerEditCommand.TuningSet), "tuning-set")]
[JsonDerivedType(typeof(TrackerEditCommand.TuningDelete), "tuning-delete")]
[JsonDerivedType(typeof(TrackerEditCommand.PluginSet), "plugin-set")]
[JsonDerivedType(typeof(TrackerEditCommand.PluginParameter), "plugin-parameter")]
[JsonDerivedType(typeof(TrackerEditCommand.PluginStateSet), "plugin-state")]
[JsonDerivedType(typeof(TrackerEditCommand.PluginDelete), "plugin-delete")]
[JsonDerivedType(typeof(TrackerEditCommand.PluginMove), "plugin-move")]
[JsonDerivedType(typeof(TrackerEditCommand.SongSet), "song-set")]
[JsonDerivedType(typeof(TrackerEditCommand.ProfileSet), "profile-set")]
[JsonDerivedType(typeof(TrackerEditCommand.QuirkSet), "quirk-set")]
[JsonDerivedType(typeof(TrackerEditCommand.MessageSet), "message-set")]
[JsonDerivedType(typeof(TrackerEditCommand.MacroSet), "macro-set")]
[JsonDerivedType(typeof(TrackerEditCommand.ConvertFormat), "convert-format")]
[JsonDerivedType(typeof(TrackerEditCommand.CleanUp), "clean-up")]
[JsonDerivedType(typeof(TrackerEditCommand.Fix), "fix")]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public abstract partial record TrackerEditCommand
{
    // Cells
    /// <summary>Sets columns of one cell, each as cell text (<c>C-5</c>, <c>01</c>, <c>v64</c>, <c>A05</c>); null leaves a column, an
    /// empty text clears it.</summary>
    public sealed record SetCell(
        int Pattern, int Row, int Channel, string? Note = null, string? Instrument = null, string? Volume = null,
        string? Effect = null) : TrackerEditCommand;

    /// <summary>Sets many cells in one step, each as the text of a whole cell.</summary>
    public sealed record SetMany(ImmutableArray<TrackerCellText> Cells) : TrackerEditCommand;

    /// <summary>Writes a note as a keyboard gives it (instrument 0 writes none) and moves the selection down by Jump rows.</summary>
    public sealed record TypeNote(
        int Pattern, int Row, int Channel, string Note, int Instrument = 0, string? Volume = null, int Jump = 1) : TrackerEditCommand;

    /// <summary>Empties the selected columns.</summary>
    public sealed record Clear(TrackerSelection Sel) : TrackerEditCommand;


    // Blocks
    /// <summary>Writes a block of cells (<see cref="CellCodec.WriteBlock"/>) with its top left corner at a cell. Mode: overwrite, mix
    /// (only empty columns), mix-it (a pasted note wins), flood (repeats to the end), insert (pushes rows down). Fields: which of n, i,
    /// v, e, p.</summary>
    public sealed record Paste(
        int Pattern, int Row, int Channel, string Block, string Mode = "overwrite", string Fields = "nivep") : TrackerEditCommand;

    /// <summary>Moves notes by semitones, or by the steps of the instrument's tuning.</summary>
    public sealed record Transpose(TrackerSelection Sel, int Steps) : TrackerEditCommand;

    /// <summary>Sets the instrument of cells that have one, or adds Delta to it.</summary>
    public sealed record ChangeInstrument(TrackerSelection Sel, int? To = null, int Delta = 0) : TrackerEditCommand;

    /// <summary>Fills a column (note, volume, effect) between the first and the last selected row in even steps.</summary>
    public sealed record Interpolate(TrackerSelection Sel, string Column) : TrackerEditCommand;

    /// <summary>Scales volumes. FadeIn is the percent at the first row, FadeOut at the last; Shape is linear or exponential; Keep
    /// leaves notes without a volume alone.</summary>
    public sealed record Amplify(
        TrackerSelection Sel, double Percent = 100, double? FadeIn = null, double? FadeOut = null, string Shape = "linear",
        bool Keep = false) : TrackerEditCommand;

    /// <summary>Adds a random number from -Amount to Amount to a column (note, instrument, volume, effect).</summary>
    public sealed record Randomize(TrackerSelection Sel, string Column, int Amount, uint Seed = 1) : TrackerEditCommand;

    /// <summary>Turns the selected rows around.</summary>
    public sealed record ReverseRows(TrackerSelection Sel) : TrackerEditCommand;

    /// <summary>Swaps two channels in the selected rows.</summary>
    public sealed record SwapChannels(TrackerSelection Sel, int A, int B) : TrackerEditCommand;

    /// <summary>Spreads the rows over twice the length; what passes the end of the selection's pattern is lost.</summary>
    public sealed record Grow(TrackerSelection Sel) : TrackerEditCommand;

    /// <summary>Keeps every second row.</summary>
    public sealed record Shrink(TrackerSelection Sel) : TrackerEditCommand;

    /// <summary>Puts Factor - 1 empty rows behind every row.</summary>
    public sealed record Spread(TrackerSelection Sel, int Factor) : TrackerEditCommand;

    /// <summary>Changes every cell that matches, in a selection, a pattern, or the whole song.</summary>
    public sealed record FindReplace(
        TrackerFind Find, TrackerReplace Replace, TrackerSelection? Sel = null, int? Pattern = null) : TrackerEditCommand;


    // Rows
    /// <summary>Puts empty rows in. Channels empty is all; Mode shift pushes the rest down, resize makes the pattern longer.</summary>
    public sealed record InsertRow(
        int Pattern, int Row, ImmutableArray<int> Channels, string Mode = "shift", int Count = 1) : TrackerEditCommand;

    /// <summary>Takes rows out. Mode shift pulls the rest up, resize makes the pattern shorter.</summary>
    public sealed record DeleteRow(
        int Pattern, int Row, ImmutableArray<int> Channels, string Mode = "shift", int Count = 1) : TrackerEditCommand;

    /// <summary>Turns the selected rows down by a number of rows; what leaves the end comes in at the start.</summary>
    public sealed record Rotate(TrackerSelection Sel, int Rows) : TrackerEditCommand;


    // Orders
    /// <summary>Sets an order; -1 is skip, -2 is end.</summary>
    public sealed record OrderSet(int Order, int Pattern, int Sequence = 0) : TrackerEditCommand;

    /// <summary>Puts an order in; -1 is skip, -2 is end.</summary>
    public sealed record OrderInsert(int Order, int Pattern, int Sequence = 0) : TrackerEditCommand;

    /// <summary>Takes orders out.</summary>
    public sealed record OrderDelete(int Order, int Count = 1, int Sequence = 0) : TrackerEditCommand;

    /// <summary>Moves orders; To is the place of the first one afterwards.</summary>
    public sealed record OrderMove(int Order, int To, int Count = 1, int Sequence = 0) : TrackerEditCommand;

    /// <summary>Repeats orders behind themselves.</summary>
    public sealed record OrderDuplicate(int Order, int Count = 1, int Sequence = 0) : TrackerEditCommand;

    /// <summary>Gives an order its own copy of its pattern.</summary>
    public sealed record MakeUnique(int Order, int Sequence = 0) : TrackerEditCommand;

    /// <summary>Adds an order list, empty or a copy.</summary>
    public sealed record SequenceAdd(string Name = "", int CopyOf = -1) : TrackerEditCommand;

    /// <summary>Deletes an order list.</summary>
    public sealed record SequenceDelete(int Sequence) : TrackerEditCommand;

    /// <summary>Sets the name, restart order (-1 is none), tempo or speed of an order list.</summary>
    public sealed record SequenceSet(
        int Sequence, string? Name = null, int? Restart = null, double? Tempo = null, int? Speed = null) : TrackerEditCommand;


    // Patterns
    /// <summary>Adds an empty pattern, at a number or behind the last.</summary>
    public sealed record PatternAdd(int Rows = 64, string Name = "", int? At = null) : TrackerEditCommand;

    /// <summary>Deletes a pattern; its number stays free.</summary>
    public sealed record PatternDelete(int Pattern) : TrackerEditCommand;

    /// <summary>Adds a copy of a pattern behind the last.</summary>
    public sealed record PatternDuplicate(int Pattern) : TrackerEditCommand;

    /// <summary>Cuts a pattern in two; every order of it is followed by the new one.</summary>
    public sealed record PatternSplit(int Pattern, int Row) : TrackerEditCommand;

    /// <summary>Puts a second pattern under the first, and takes its orders out where they follow each other.</summary>
    public sealed record PatternJoin(int Pattern, int With) : TrackerEditCommand;

    /// <summary>Changes the number of rows at the end or the start.</summary>
    public sealed record PatternResize(int Pattern, int Rows, string Where = "end") : TrackerEditCommand;

    /// <summary>Sets attributes of a pattern; an empty colour or swing takes it away.</summary>
    public sealed record PatternSet(
        int Pattern, string? Name = null, string? Color = null, int? RowsPerBeat = null, int? RowsPerMeasure = null,
        ImmutableArray<double>? Swing = null) : TrackerEditCommand;

    /// <summary>Numbers the patterns in the order in which the song first plays them.</summary>
    public sealed record PatternsRenumber() : TrackerEditCommand;

    /// <summary>Deletes the patterns that no order names, and numbers the rest again.</summary>
    public sealed record PatternsRemoveUnused() : TrackerEditCommand;


    // Channels
    /// <summary>Adds a channel, at a number or behind the last.</summary>
    public sealed record ChannelAdd(int? At = null, string Name = "") : TrackerEditCommand;

    /// <summary>Deletes a channel and its cells.</summary>
    public sealed record ChannelDelete(int Channel) : TrackerEditCommand;

    /// <summary>Moves a channel to another number.</summary>
    public sealed record ChannelMove(int Channel, int To) : TrackerEditCommand;

    /// <summary>Adds a copy of a channel right behind it.</summary>
    public sealed record ChannelDuplicate(int Channel) : TrackerEditCommand;

    /// <summary>Sets attributes of a channel; an empty colour takes it away.</summary>
    public sealed record ChannelSet(
        int Channel, string? Name = null, int? Pan = null, int? Volume = null, bool? Surround = null, bool? Muted = null,
        int? Plugin = null, string? Color = null) : TrackerEditCommand;


    // Instruments
    /// <summary>Adds an instrument that plays one sample on every key (0 is none).</summary>
    public sealed record InstrumentAdd(string Name = "", int Sample = 0, int? At = null) : TrackerEditCommand;

    /// <summary>Empties an instrument, with the samples that only it uses when wanted.</summary>
    public sealed record InstrumentDelete(int Instrument, bool WithSamples = false) : TrackerEditCommand;

    /// <summary>Adds a copy of an instrument behind the last.</summary>
    public sealed record InstrumentDuplicate(int Instrument) : TrackerEditCommand;

    /// <summary>Swaps two instrument numbers, in the cells too.</summary>
    public sealed record InstrumentMove(int Instrument, int To) : TrackerEditCommand;

    /// <summary>Sets one field, with the words of the tracker text (<c>fadeout</c>, <c>nna</c>, <c>cutoff</c>, <c>midi-channel</c>,
    /// <c>name</c>); an empty value puts the default back.</summary>
    public sealed record InstrumentSet(int Instrument, string Field, string Value) : TrackerEditCommand;

    /// <summary>Sets what a range of keys plays; Note is one note for all, or an empty text for the key itself.</summary>
    public sealed record MapSet(int Instrument, string From, string To, int? Sample = null, string? Note = null) : TrackerEditCommand;

    /// <summary>Moves the notes that a range of keys plays.</summary>
    public sealed record MapTranspose(int Instrument, int Steps, string From = "C-0", string To = "B-9") : TrackerEditCommand;

    /// <summary>Sets a whole envelope (volume, pan, pitch, filter) with the text behind its name: <c>on sustain 1..1 { 0:64 10:48
    /// }</c>.</summary>
    public sealed record EnvelopeSet(int Instrument, string Envelope, string Value) : TrackerEditCommand;

    /// <summary>Adds, moves or deletes (Action: add, move, delete) one point; loop and sustain points follow. A new point goes in at Point when its
    /// tick fits there, and otherwise where its tick belongs.</summary>
    public sealed record EnvelopePointEdit(
        int Instrument, string Envelope, string Action, int Point, int Tick = 0, int Value = 0) : TrackerEditCommand;

    /// <summary>Makes an envelope of a rise, a fall to a level, and a release, in ticks.</summary>
    public sealed record EnvelopeShape(
        int Instrument, string Envelope, int Attack, int Decay, int Sustain, int Release) : TrackerEditCommand;

    /// <summary>Turns a module that plays samples into one with an instrument per sample.</summary>
    public sealed record ToInstruments() : TrackerEditCommand;

    /// <summary>Gives an instrument a tuning; 0 takes it away.</summary>
    public sealed record InstrumentTuning(int Instrument, int Tuning) : TrackerEditCommand;


    // Samples
    /// <summary>Adds a sample file of the project.</summary>
    public sealed record SampleAdd(string Path, string Name = "", int? At = null) : TrackerEditCommand;

    /// <summary>Puts another file behind a sample and keeps its settings; loops are cut to the new length.</summary>
    public sealed record SampleReplace(int Sample, string Path) : TrackerEditCommand;

    /// <summary>Empties a sample number.</summary>
    public sealed record SampleDelete(int Sample) : TrackerEditCommand;

    /// <summary>Adds a copy of a sample behind the last; the file is shared.</summary>
    public sealed record SampleDuplicate(int Sample) : TrackerEditCommand;

    /// <summary>Swaps two sample numbers, in maps and cells too.</summary>
    public sealed record SampleMove(int Sample, int To) : TrackerEditCommand;

    /// <summary>Sets one field with the words of the tracker text (<c>rate</c>, <c>volume</c>, <c>pan</c>, <c>name</c>, <c>vibrato</c>,
    /// <c>stored</c>); an empty value puts the default back.</summary>
    public sealed record SampleSet(int Sample, string Field, string Value) : TrackerEditCommand;

    /// <summary>Sets the loop or the sustain loop; an End of 0 takes it away.</summary>
    public sealed record LoopSet(
        int Sample, int Start, int End, bool PingPong = false, bool Sustain = false, bool FirstWhole = false) : TrackerEditCommand;

    /// <summary>Moves both ends of a loop, at most Within frames, to the best match (match) or to the nearest zero crossings
    /// (zero).</summary>
    public sealed record LoopFind(int Sample, int Within = 512, string Method = "match", bool Sustain = false) : TrackerEditCommand;

    /// <summary>Sets the cue points, at most nine; none puts the default back.</summary>
    public sealed record CuesSet(int Sample, ImmutableArray<int> Cues) : TrackerEditCommand;

    /// <summary>Cuts a sample at frames, or in equal parts, into samples, instruments or cues.</summary>
    public sealed record Slice(int Sample, ImmutableArray<int> At, int Parts = 0, string To = "samples") : TrackerEditCommand;

    /// <summary>Sets the twelve bytes (field <c>bytes</c>) or one named value (<c>feedback</c>, <c>carrier-attack</c>) of an FM sound;
    /// makes one of an empty number.</summary>
    public sealed record OplSet(int Sample, string Field, string Value) : TrackerEditCommand;


    // Sample sound
    /// <summary>Keeps the frames From up to To.</summary>
    public sealed record Crop(int Sample, int From, int To) : TrackerEditCommand;

    /// <summary>Takes the frames From up to To out.</summary>
    public sealed record CutRange(int Sample, int From, int To) : TrackerEditCommand;

    /// <summary>Makes a range silent.</summary>
    public sealed record Silence(int Sample, int From, int To) : TrackerEditCommand;

    /// <summary>Scales a range from one percentage to another.</summary>
    public sealed record Fade(int Sample, int From, int To, double Start = 100, double End = 0) : TrackerEditCommand;

    /// <summary>Scales a range; -1 is the end.</summary>
    public sealed record AmplifySample(int Sample, double Percent, int From = 0, int To = -1) : TrackerEditCommand;

    /// <summary>Makes the loudest value of a range full scale.</summary>
    public sealed record NormalizeSample(int Sample, int From = 0, int To = -1) : TrackerEditCommand;

    /// <summary>Turns a range around.</summary>
    public sealed record ReverseSample(int Sample, int From = 0, int To = -1) : TrackerEditCommand;

    /// <summary>Turns the sign of a range.</summary>
    public sealed record Invert(int Sample, int From = 0, int To = -1) : TrackerEditCommand;

    /// <summary>Takes the mean of each channel out.</summary>
    public sealed record RemoveDc(int Sample, int From = 0, int To = -1) : TrackerEditCommand;

    /// <summary>Adds the sound of a file from a frame on.</summary>
    public sealed record MixPaste(int Sample, int At, string Path, double Percent = 100) : TrackerEditCommand;

    /// <summary>Puts the sound of a file in at a frame.</summary>
    public sealed record InsertSound(int Sample, int At, string Path) : TrackerEditCommand;

    /// <summary>Makes one channel: left, right or mix.</summary>
    public sealed record ToMono(int Sample, string Use = "mix") : TrackerEditCommand;

    /// <summary>Makes two equal channels.</summary>
    public sealed record ToStereo(int Sample) : TrackerEditCommand;

    /// <summary>Makes 8 bits of 16.</summary>
    public sealed record To8Bit(int Sample, bool Dither = false, uint Seed = 1) : TrackerEditCommand;

    /// <summary>Makes 16 bits of 8.</summary>
    public sealed record To16Bit(int Sample) : TrackerEditCommand;

    /// <summary>Gives a sample another rate and the same pitch.</summary>
    public sealed record Resample(int Sample, int Rate) : TrackerEditCommand;

    /// <summary>Blends the end of a loop into what stands before its start.</summary>
    public sealed record CrossfadeLoop(int Sample, int Frames, bool EqualPower = true, bool Sustain = false) : TrackerEditCommand;

    /// <summary>Writes the way back of a ping-pong loop out and makes the loop a forward one.</summary>
    public sealed record UnrollPingPong(int Sample, bool Sustain = false) : TrackerEditCommand;

    /// <summary>Writes values from a frame on; Side 0 is both channels, 1 left, 2 right.</summary>
    public sealed record Draw(int Sample, int At, ImmutableArray<int> Values, int Side = 0) : TrackerEditCommand;


    // Tuning
    /// <summary>Adds a tuning: Type equal (Notes steps in Ratio), scala (Value is the text of a .scl file) or ratios (Value has the
    /// numbers).</summary>
    public sealed record TuningAdd(string Name, string Type, string Value = "", int Notes = 12, double Ratio = 2) : TrackerEditCommand;

    /// <summary>Sets attributes or the ratios of a tuning.</summary>
    public sealed record TuningSet(
        int Tuning, string? Name = null, int? FirstNote = null, int? FineSteps = null, string? Ratios = null) : TrackerEditCommand;

    /// <summary>Deletes a tuning; instruments with a higher one follow.</summary>
    public sealed record TuningDelete(int Tuning) : TrackerEditCommand;


    // Plugins
    /// <summary>Sets a slot; Id is magic and number as in the text (<c>PtsV 0A1B2C3D</c>); To 0 is the master; Routing has
    /// words.</summary>
    public sealed record PluginSet(
        int Slot, string? Id = null, string? Name = null, string? Library = null, int? Mix = null, int? Gain = null,
        double? Dry = null, int? To = null, string? Routing = null, int? Program = null) : TrackerEditCommand;

    /// <summary>Sets a parameter of a slot whose state is a list of values.</summary>
    public sealed record PluginParameter(int Slot, int Index, double Value) : TrackerEditCommand;

    /// <summary>Sets the plugin's own data.</summary>
    public sealed record PluginStateSet(int Slot, string Base64) : TrackerEditCommand;

    /// <summary>Empties a slot; what names it lets go.</summary>
    public sealed record PluginDelete(int Slot) : TrackerEditCommand;

    /// <summary>Swaps two slots, and what names them.</summary>
    public sealed record PluginMove(int Slot, int To) : TrackerEditCommand;


    // Song
    /// <summary>Sets a value of the song with the words of the tracker text: title, artist, tempo, speed, volume, sample-gain,
    /// synth-gain, separation, rows-per-beat, rows-per-measure, tempo-mode, mix-levels, resampling, swing, pitch-wheel, or a flag with
    /// on or off.</summary>
    public sealed record SongSet(string Key, string Value) : TrackerEditCommand;

    /// <summary>Gives the module the rules of another program.</summary>
    public sealed record ProfileSet(string Profile) : TrackerEditCommand;

    /// <summary>Switches one behaviour on or off.</summary>
    public sealed record QuirkSet(string Quirk, bool On) : TrackerEditCommand;

    /// <summary>Sets the song message.</summary>
    public sealed record MessageSet(string Text) : TrackerEditCommand;

    /// <summary>Sets a MIDI macro: a global name, <c>sfx 0</c> or <c>zxx 80</c>; an empty value puts the default back.</summary>
    public sealed record MacroSet(string Macro, string Value) : TrackerEditCommand;

    /// <summary>Makes the module one of another format; what is lost comes back as issues.</summary>
    public sealed record ConvertFormat(string To) : TrackerEditCommand;


    // Repair
    /// <summary>Takes out what the song does not use.</summary>
    public sealed record CleanUp(
        bool Samples = true, bool Instruments = true, bool Patterns = true, bool Orders = true) : TrackerEditCommand;

    /// <summary>Repairs an issue in the way its Fix says.</summary>
    public sealed record Fix(string Code, int Line = -1) : TrackerEditCommand;
}
