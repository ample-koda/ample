using System.Collections.Immutable;
using Ample.Tracker.Editing;

namespace Ample.Tracker;

// The twin of this file (web/lib/tracker/edit/facade.mjs) is written by hand: there a command is a plain object with its op.
public static partial class TrackerEdit
{
    public static partial TrackerEditResult Apply(string text, TrackerEditCommand command, TrackerSampleSource samples)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(samples);
        EditState state;
        List<TextPatch> patches = [];
        if (command is TrackerEditCommand.Fix fix)
        {
            state = EditRun.Open(text, samples);
            RepairEdits.Fix(state, patches, samples, fix.Code, fix.Line);
        }
        else
        {
            state = EditRun.Begin(text, samples);
            if (!state.Refused) Do(state, command);
            if (!state.Refused) patches = EditRun.Finish(state);
        }

        if (state.Refused) return new TrackerEditResult([], [], state.Issues, null);
        return new TrackerEditResult(patches, [.. state.Files.Select(f => (f.Path, f.Bytes))], state.Issues, state.Selection);
    }

    public static partial string Patched(string text, IReadOnlyList<TextPatch> patches)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(patches);
        return PatchList.Patched(text, patches);
    }

    // A list that the JSON does not have is an empty one.
    private static int[] Ints(ImmutableArray<int> list) => list.IsDefaultOrEmpty ? [] : [.. list];

    private static void Do(EditState state, TrackerEditCommand command)
    {
        if (Cells(state, command) || Songs(state, command) || Patterns(state, command) || Instruments(state, command)) return;
        if (Samples(state, command) || Sounds(state, command)) return;
        throw new ArgumentException($"{command.GetType().Name} is no operation of a tracker text.", nameof(command));
    }

    private static bool Cells(EditState s, TrackerEditCommand command)
    {
        switch (command)
        {
            case TrackerEditCommand.SetCell c:
                CellEdits.Set(s, c.Pattern, c.Row, c.Channel, c.Note, c.Instrument, c.Volume, c.Effect);
                return true;
            case TrackerEditCommand.SetMany c:
                CellEdits.SetMany(s, c.Cells.AsSpan());
                return true;
            case TrackerEditCommand.TypeNote c:
                CellEdits.Type(s, c.Pattern, c.Row, c.Channel, c.Note, c.Instrument, c.Volume, c.Jump);
                return true;
            case TrackerEditCommand.Clear c:
                BlockEdits.Clear(s, c.Sel);
                return true;
            case TrackerEditCommand.Paste c:
                CellEdits.Paste(s, c.Pattern, c.Row, c.Channel, c.Block, c.Mode, c.Fields);
                return true;
            case TrackerEditCommand.Transpose c:
                BlockEdits.Transpose(s, c.Sel, c.Steps);
                return true;
            case TrackerEditCommand.ChangeInstrument c:
                BlockEdits.Instrument(s, c.Sel, c.To, c.Delta);
                return true;
            case TrackerEditCommand.Interpolate c:
                BlockEdits.Interpolate(s, c.Sel, c.Column);
                return true;
            case TrackerEditCommand.Amplify c:
                BlockEdits.Amplify(s, c.Sel, c.Percent, c.FadeIn, c.FadeOut, c.Shape, c.Keep);
                return true;
            case TrackerEditCommand.Randomize c:
                BlockEdits.Randomize(s, c.Sel, c.Column, c.Amount, c.Seed);
                return true;
            case TrackerEditCommand.ReverseRows c:
                BlockEdits.Reverse(s, c.Sel);
                return true;
            case TrackerEditCommand.SwapChannels c:
                BlockEdits.Swap(s, c.Sel, c.A, c.B);
                return true;
            case TrackerEditCommand.Grow c:
                BlockEdits.Spread(s, c.Sel, 2);
                return true;
            case TrackerEditCommand.Shrink c:
                BlockEdits.Shrink(s, c.Sel);
                return true;
            case TrackerEditCommand.Spread c:
                BlockEdits.Spread(s, c.Sel, c.Factor);
                return true;
            case TrackerEditCommand.Rotate c:
                BlockEdits.Rotate(s, c.Sel, c.Rows);
                return true;
            case TrackerEditCommand.FindReplace c:
                FindEdits.Replace(s, c.Find, c.Replace, c.Sel, c.Pattern);
                return true;
            default:
                return false;
        }
    }

    private static bool Patterns(EditState s, TrackerEditCommand command)
    {
        switch (command)
        {
            case TrackerEditCommand.InsertRow c:
                PatternEdits.InsertRows(s, c.Pattern, c.Row, Ints(c.Channels), c.Mode, c.Count);
                return true;
            case TrackerEditCommand.DeleteRow c:
                PatternEdits.DeleteRows(s, c.Pattern, c.Row, Ints(c.Channels), c.Mode, c.Count);
                return true;
            case TrackerEditCommand.PatternAdd c:
                PatternEdits.AddEmpty(s, c.Rows, c.Name, c.At);
                return true;
            case TrackerEditCommand.PatternDelete c:
                PatternEdits.Delete(s, c.Pattern);
                return true;
            case TrackerEditCommand.PatternDuplicate c:
                PatternEdits.Duplicate(s, c.Pattern);
                return true;
            case TrackerEditCommand.PatternSplit c:
                PatternEdits.Split(s, c.Pattern, c.Row);
                return true;
            case TrackerEditCommand.PatternJoin c:
                PatternEdits.Join(s, c.Pattern, c.With);
                return true;
            case TrackerEditCommand.PatternResize c:
                PatternEdits.Resize(s, c.Pattern, c.Rows, c.Where);
                return true;
            case TrackerEditCommand.PatternSet c:
                PatternEdits.Set(s, c.Pattern, c.Name, c.Color, c.RowsPerBeat, c.RowsPerMeasure, c.Swing is null ? null : c.Swing.Value.AsSpan().ToArray());
                return true;
            case TrackerEditCommand.PatternsRenumber:
                PatternEdits.Renumber(s, false);
                return true;
            case TrackerEditCommand.PatternsRemoveUnused:
                PatternEdits.Renumber(s, true);
                return true;
            case TrackerEditCommand.ChannelAdd c:
                ChannelEdits.Add(s, c.At, c.Name);
                return true;
            case TrackerEditCommand.ChannelDelete c:
                ChannelEdits.Delete(s, c.Channel);
                return true;
            case TrackerEditCommand.ChannelMove c:
                ChannelEdits.Move(s, c.Channel, c.To);
                return true;
            case TrackerEditCommand.ChannelDuplicate c:
                ChannelEdits.Duplicate(s, c.Channel);
                return true;
            case TrackerEditCommand.ChannelSet c:
                ChannelEdits.Set(s, c.Channel, c.Name, c.Pan, c.Volume, c.Surround, c.Muted, c.Plugin, c.Color);
                return true;
            default:
                return false;
        }
    }

    private static bool Songs(EditState s, TrackerEditCommand command)
    {
        switch (command)
        {
            case TrackerEditCommand.OrderSet c:
                OrderEdits.Set(s, c.Sequence, c.Order, c.Pattern);
                return true;
            case TrackerEditCommand.OrderInsert c:
                OrderEdits.Insert(s, c.Sequence, c.Order, c.Pattern);
                return true;
            case TrackerEditCommand.OrderDelete c:
                OrderEdits.Delete(s, c.Sequence, c.Order, c.Count);
                return true;
            case TrackerEditCommand.OrderMove c:
                OrderEdits.Move(s, c.Sequence, c.Order, c.To, c.Count);
                return true;
            case TrackerEditCommand.OrderDuplicate c:
                OrderEdits.Duplicate(s, c.Sequence, c.Order, c.Count);
                return true;
            case TrackerEditCommand.MakeUnique c:
                OrderEdits.MakeUnique(s, c.Sequence, c.Order);
                return true;
            case TrackerEditCommand.SequenceAdd c:
                OrderEdits.Add(s, c.Name, c.CopyOf);
                return true;
            case TrackerEditCommand.SequenceDelete c:
                OrderEdits.DeleteList(s, c.Sequence);
                return true;
            case TrackerEditCommand.SequenceSet c:
                OrderEdits.SetList(s, c.Sequence, c.Name, c.Restart, c.Tempo, c.Speed);
                return true;
            case TrackerEditCommand.SongSet c:
                SettingEdits.Set(s, c.Key, c.Value);
                return true;
            case TrackerEditCommand.ProfileSet c:
                SettingEdits.SetProfile(s, c.Profile);
                return true;
            case TrackerEditCommand.QuirkSet c:
                SettingEdits.SetQuirk(s, c.Quirk, c.On);
                return true;
            case TrackerEditCommand.MessageSet c:
                SettingEdits.SetMessage(s, c.Text);
                return true;
            case TrackerEditCommand.MacroSet c:
                SettingEdits.SetMacro(s, c.Macro, c.Value);
                return true;
            case TrackerEditCommand.ConvertFormat c:
                SettingEdits.Convert(s, c.To);
                return true;
            case TrackerEditCommand.CleanUp c:
                RepairEdits.CleanUp(s, c.Samples, c.Instruments, c.Patterns, c.Orders);
                return true;
            default:
                return false;
        }
    }

    private static bool Instruments(EditState s, TrackerEditCommand command)
    {
        switch (command)
        {
            case TrackerEditCommand.InstrumentAdd c:
                InstrumentEdits.Add(s, c.Name, c.Sample, c.At);
                return true;
            case TrackerEditCommand.InstrumentDelete c:
                InstrumentEdits.Delete(s, c.Instrument, c.WithSamples);
                return true;
            case TrackerEditCommand.InstrumentDuplicate c:
                InstrumentEdits.Duplicate(s, c.Instrument);
                return true;
            case TrackerEditCommand.InstrumentMove c:
                InstrumentEdits.Move(s, c.Instrument, c.To);
                return true;
            case TrackerEditCommand.InstrumentSet c:
                InstrumentEdits.Set(s, c.Instrument, c.Field, c.Value);
                return true;
            case TrackerEditCommand.MapSet c:
                InstrumentEdits.SetMap(s, c.Instrument, c.From, c.To, c.Sample, c.Note);
                return true;
            case TrackerEditCommand.MapTranspose c:
                InstrumentEdits.TransposeMap(s, c.Instrument, c.Steps, c.From, c.To);
                return true;
            case TrackerEditCommand.EnvelopeSet c:
                EnvelopeEdits.Set(s, c.Instrument, c.Envelope, c.Value);
                return true;
            case TrackerEditCommand.EnvelopePointEdit c:
                EnvelopeEdits.Point(s, c.Instrument, c.Envelope, c.Action, c.Point, c.Tick, c.Value);
                return true;
            case TrackerEditCommand.EnvelopeShape c:
                EnvelopeEdits.Shape(s, c.Instrument, c.Envelope, c.Attack, c.Decay, c.Sustain, c.Release);
                return true;
            case TrackerEditCommand.ToInstruments:
                InstrumentEdits.OfSamples(s);
                return true;
            case TrackerEditCommand.InstrumentTuning c:
                InstrumentEdits.Tuning(s, c.Instrument, c.Tuning);
                return true;
            case TrackerEditCommand.TuningAdd c:
                TuningEdits.Add(s, c.Name, c.Type, c.Value, c.Notes, c.Ratio);
                return true;
            case TrackerEditCommand.TuningSet c:
                TuningEdits.Set(s, c.Tuning, c.Name, c.FirstNote, c.FineSteps, c.Ratios);
                return true;
            case TrackerEditCommand.TuningDelete c:
                TuningEdits.Delete(s, c.Tuning);
                return true;
            case TrackerEditCommand.PluginSet c:
                PluginEdits.Set(s, c.Slot, c.Id, c.Name, c.Library, c.Mix, c.Gain, c.Dry, c.To, c.Routing, c.Program);
                return true;
            case TrackerEditCommand.PluginParameter c:
                PluginEdits.Parameter(s, c.Slot, c.Index, c.Value);
                return true;
            case TrackerEditCommand.PluginStateSet c:
                PluginEdits.SetState(s, c.Slot, c.Base64);
                return true;
            case TrackerEditCommand.PluginDelete c:
                PluginEdits.Delete(s, c.Slot);
                return true;
            case TrackerEditCommand.PluginMove c:
                PluginEdits.Move(s, c.Slot, c.To);
                return true;
            default:
                return false;
        }
    }

    private static bool Samples(EditState s, TrackerEditCommand command)
    {
        switch (command)
        {
            case TrackerEditCommand.SampleAdd c:
                SampleEdits.Add(s, c.Path, c.Name, c.At);
                return true;
            case TrackerEditCommand.SampleReplace c:
                SampleEdits.Replace(s, c.Sample, c.Path);
                return true;
            case TrackerEditCommand.SampleDelete c:
                SampleEdits.Delete(s, c.Sample);
                return true;
            case TrackerEditCommand.SampleDuplicate c:
                SampleEdits.Duplicate(s, c.Sample);
                return true;
            case TrackerEditCommand.SampleMove c:
                SampleEdits.Move(s, c.Sample, c.To);
                return true;
            case TrackerEditCommand.SampleSet c:
                SampleEdits.Set(s, c.Sample, c.Field, c.Value);
                return true;
            case TrackerEditCommand.LoopSet c:
                SampleEdits.SetLoop(s, c.Sample, c.Start, c.End, c.PingPong, c.Sustain, c.FirstWhole);
                return true;
            case TrackerEditCommand.LoopFind c:
                SampleEdits.FindLoop(s, c.Sample, c.Within, c.Method, c.Sustain);
                return true;
            case TrackerEditCommand.CuesSet c:
                SampleEdits.SetCues(s, c.Sample, Ints(c.Cues));
                return true;
            case TrackerEditCommand.Slice c:
                SampleEdits.Slice(s, c.Sample, Ints(c.At), c.Parts, c.To);
                return true;
            case TrackerEditCommand.OplSet c:
                SampleEdits.SetOpl(s, c.Sample, c.Field, c.Value);
                return true;
            default:
                return false;
        }
    }

    private static bool Sounds(EditState s, TrackerEditCommand command)
    {
        switch (command)
        {
            case TrackerEditCommand.Crop c:
                SoundEdits.Crop(s, c.Sample, c.From, c.To);
                return true;
            case TrackerEditCommand.CutRange c:
                SoundEdits.Cut(s, c.Sample, c.From, c.To);
                return true;
            case TrackerEditCommand.Silence c:
                SoundEdits.Scale(s, c.Sample, c.From, c.To, 0, 0);
                return true;
            case TrackerEditCommand.Fade c:
                SoundEdits.Scale(s, c.Sample, c.From, c.To, c.Start, c.End);
                return true;
            case TrackerEditCommand.AmplifySample c:
                SoundEdits.Scale(s, c.Sample, c.From, c.To, c.Percent, c.Percent);
                return true;
            case TrackerEditCommand.NormalizeSample c:
                SoundEdits.Normalize(s, c.Sample, c.From, c.To);
                return true;
            case TrackerEditCommand.ReverseSample c:
                SoundEdits.Reverse(s, c.Sample, c.From, c.To);
                return true;
            case TrackerEditCommand.Invert c:
                SoundEdits.Scale(s, c.Sample, c.From, c.To, -100, -100);
                return true;
            case TrackerEditCommand.RemoveDc c:
                SoundEdits.RemoveDc(s, c.Sample, c.From, c.To);
                return true;
            case TrackerEditCommand.MixPaste c:
                SoundEdits.Mix(s, c.Sample, c.At, c.Path, c.Percent);
                return true;
            case TrackerEditCommand.InsertSound c:
                SoundEdits.Insert(s, c.Sample, c.At, c.Path);
                return true;
            case TrackerEditCommand.ToMono c:
                SoundEdits.ToMono(s, c.Sample, c.Use);
                return true;
            case TrackerEditCommand.ToStereo c:
                SoundEdits.ToStereo(s, c.Sample);
                return true;
            case TrackerEditCommand.To8Bit c:
                SoundEdits.To8Bit(s, c.Sample, c.Dither, c.Seed);
                return true;
            case TrackerEditCommand.To16Bit c:
                SoundEdits.To16Bit(s, c.Sample);
                return true;
            case TrackerEditCommand.Resample c:
                SoundEdits.Resample(s, c.Sample, c.Rate);
                return true;
            case TrackerEditCommand.CrossfadeLoop c:
                SoundEdits.Crossfade(s, c.Sample, c.Frames, c.EqualPower, c.Sustain);
                return true;
            case TrackerEditCommand.UnrollPingPong c:
                SoundEdits.Unroll(s, c.Sample, c.Sustain);
                return true;
            case TrackerEditCommand.Draw c:
                SoundEdits.Draw(s, c.Sample, c.At, Ints(c.Values), c.Side);
                return true;
            default:
                return false;
        }
    }
}
