namespace Ample.Tracker.Formats;

/// <summary>Which behaviours of old programs a module can show at all: those that belong to an effect, a kind of cell or a kind of
/// loop that is in it.</summary>
internal static class RulesInUse
{
    private static int[] OfEffect(TrackerEffect effect) => effect switch
    {
        TrackerEffect.Arpeggio => [Quirk.PtArpeggioWrap, Quirk.ItArpeggio, Quirk.Ft2Arpeggio, Quirk.St3PortaAfterArpeggio],
        TrackerEffect.PortamentoUp or TrackerEffect.PortamentoDown => [Quirk.SlidesAtSpeed1, Quirk.ItDoublePortamentoSlides, Quirk.ApplyUpperPeriodLimit, Quirk.Ft2PortaDirection,
            Quirk.S3mLowPeriods],
        TrackerEffect.TonePortamento or TrackerEffect.TonePortamentoVolumeSlide =>
        [
            Quirk.ItPortaTargetReached, Quirk.ItPortaInstrument, Quirk.ItPortaNoNote, Quirk.ItPortamentoSwapResetsPos, Quirk.Ft2PortaNoNote, Quirk.Ft2PortaIgnoreInstr,
            Quirk.Ft2PortaDelay, Quirk.Ft2KeepPortaTarget, Quirk.St3PortaSample, Quirk.ItClearPortaTarget, Quirk.Ft2PortaMemory,
        ],
        TrackerEffect.Vibrato or TrackerEffect.VibratoVolumeSlide or TrackerEffect.FineVibrato => [Quirk.PtNoTick0Vibrato, Quirk.ItWaves, Quirk.St3VibratoMemory, Quirk.St2Vibrato],
        TrackerEffect.Tremolo => [Quirk.Ft2ModTremoloRampWaveform, Quirk.ItWaves],
        TrackerEffect.Offset =>
        [
            Quirk.PtOffset, Quirk.ItOffset, Quirk.Ft2St3OffsetOutOfRange, Quirk.St3OffsetNoInstr, Quirk.ItOffsetWithInstrNumber, Quirk.Ft2OffsetMemoryRequiresNote,
            Quirk.ApplyOffsetWithoutNote,
        ],
        TrackerEffect.VolumeSlide => [Quirk.S3mIgnoreCombinedFineSlides],
        TrackerEffect.PositionJump => [Quirk.ModBreakCancel],
        TrackerEffect.PatternBreak => [Quirk.ModBreakCancel, Quirk.ModRowDelayBreak],
        TrackerEffect.Retrigger => [Quirk.ItRetrigger, Quirk.Ft2Retrigger, Quirk.ItRetrigShort, Quirk.Ft2RetrigWithNoteDelay, Quirk.St3RetrigAfterNoteCut],
        TrackerEffect.Tempo => [Quirk.ModTempoSecondTick, Quirk.ModVblank, Quirk.TempoClamp],
        TrackerEffect.Tremor => [Quirk.ItTremor, Quirk.Ft2Tremor],
        TrackerEffect.GlobalVolumeSlide => [Quirk.PerChannelGlobalVolSlide],
        TrackerEffect.KeyOff => [Quirk.Ft2KeyOff],
        TrackerEffect.Panbrello => [Quirk.ItSampleAndHoldPanbrello, Quirk.ItPanbrelloHold],
        TrackerEffect.PanningSlide => [Quirk.Ft2PanSlide],
        TrackerEffect.EnvelopePosition => [Quirk.Ft2SetPanPosition, Quirk.Ft2EnvelopeEscape],
        _ => [],
    };

    // E1x to EFx and the S effects that mean the same: 6 loop, 13 delay, 14 row delay, 12 cut, 9 again.
    private static int[] OfExtended(int kind) => kind switch
    {
        6 => [Quirk.ItPatternLoopBreak, Quirk.ItFt2PatternLoop, Quirk.ItLoopTarget, Quirk.Ft2E60Restart, Quirk.St3OneLoopState, Quirk.ItPatternLoopWithJumps, Quirk.Ft2PatternLoopWithJumps],
        9 => [Quirk.Ft2RetrigWithNoteDelay],
        12 => [Quirk.St3Cut0, Quirk.ItCutStops, Quirk.St3RetrigAfterNoteCut],
        13 => [Quirk.ModOutOfRangeNoteDelay, Quirk.ItOutOfRangeDelay, Quirk.Ft2OutOfRangeDelay, Quirk.Ft2NoteDelayWithoutInstr, Quirk.RowDelayWithNoteDelay],
        14 => [Quirk.RowDelayWithNoteDelay, Quirk.ModRowDelayBreak],
        _ => [],
    };

    private static void Put(bool[] seen, int[] quirks)
    {
        foreach (int q in quirks) seen[q] = true;
    }

    /// <summary>The numbers of the behaviours, the lowest first.</summary>
    internal static List<int> Of(TrackerModule m)
    {
        bool[] seen = new bool[Quirk.Count];
        foreach (TrackerPattern p in m.Patterns)
        {
            foreach (TrackerCell c in p.Cells)
            {
                Put(seen, OfEffect(c.Effect));
                if (c.Effect == TrackerEffect.ModExtended) Put(seen, OfExtended(c.Param >> 4));
                if (c.Effect == TrackerEffect.S3mExtended) Put(seen, OfExtended((c.Param >> 4) == 11 ? 6 : c.Param >> 4));
                if (c.Instrument != 0 && c.Note == TrackerNote.None) Put(seen, [Quirk.ModSampleSwap, Quirk.St3SampleSwap, Quirk.ItInstrWithoutNoteCut]);
                if (c.VolumeCommand == VolumeCommand.VibratoDepth) Put(seen, [Quirk.Ft2VolColVibrato]);
                if (c.VolumeCommand is VolumeCommand.PortamentoUp or VolumeCommand.PortamentoDown) Put(seen, [Quirk.ItVolColFinePortamento]);
                if (c.Note == TrackerNote.Off) Put(seen, [Quirk.Ft2NoteOffFlags, Quirk.ItInstrWithOff]);
            }
        }

        foreach (TrackerSample s in m.Samples)
        {
            if (s.Loop is not null && s.Loop.Value.OneShotFirst) Put(seen, [Quirk.ModOneShotLoops]);
            if (s.Loop is not null && s.Loop.Value.Kind == LoopKind.PingPong) Put(seen, [Quirk.ItPingpongMode, Quirk.ItPingpongKeep, Quirk.ImprecisePingPongLoops]);
        }

        List<int> found = [];
        for (int q = 0; q < seen.Length; q++)
        {
            if (seen[q]) found.Add(q);
        }

        return found;
    }
}
