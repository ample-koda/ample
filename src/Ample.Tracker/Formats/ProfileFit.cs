namespace Ample.Tracker.Formats;

/// <summary>Works out what a file of a flavour says about the rules and the settings of a song. What it has no place for is what the
/// program of that name has.</summary>
internal static class ProfileFit
{
    /// <summary>The name that a MOD with a number of channels gets: it has no place for one, a reader goes by its mark.</summary>
    internal static string ModName(string name, int channels, int patterns)
    {
        if (name == "startrekker" && patterns <= 64 && channels is 4 or 8) return name;
        if (channels != 4 || name == "mod-pc") return "mod-pc";
        return "protracker-2.3";
    }

    /// <summary>The profile as it is read back from a file that is no MOD.</summary>
    internal static TrackerProfile Of(TrackerProfile p, FlavourRules rules)
    {
        TrackerProfile made = Profiles.Of(p.Name) ?? Profiles.Of(rules.Profile)!;
        switch (rules.Format)
        {
            case TrackerFormat.S3m:
                int gain = Math.Clamp(p.SamplePreAmp, 16, 127);
                return made with
                {
                    GlobalVolume = Math.Clamp(p.GlobalVolume / 4, 0, 64) * 4,
                    SamplePreAmp = gain == 18 && !p.Stereo ? 32 : gain,
                    Stereo = p.Stereo,
                    AmigaLimits = p.AmigaLimits,
                    FastVolumeSlides = p.FastVolumeSlides,
                };
            case TrackerFormat.Xm:
                made = made with
                {
                    Pitch = p.Pitch == PitchLaw.Ft2Amiga ? PitchLaw.Ft2Amiga : PitchLaw.Ft2Linear,
                    ExtendedFilterRange = p.ExtendedFilterRange,
                };
                return rules.Extended ? Extended(made, p) : made;
            default:
                made = made with
                {
                    Pitch = p.Pitch == PitchLaw.ItPeriods ? PitchLaw.ItPeriods : PitchLaw.ItLinear,
                    Stereo = p.Stereo,
                    InstrumentMode = p.InstrumentMode,
                    OldEffects = p.OldEffects,
                    CompatibleGxx = p.CompatibleGxx,
                    ExtendedFilterRange = p.ExtendedFilterRange,
                    GlobalVolume = Math.Clamp(p.GlobalVolume / 2, 0, 128) * 2,
                    SamplePreAmp = Math.Clamp(p.SamplePreAmp, 0, 128),
                    PanSeparation = Math.Clamp(p.PanSeparation, 0, 128),
                    PitchWheelDepth = Math.Clamp(p.PitchWheelDepth, 0, 255),
                    RowsPerBeat = Math.Clamp(p.RowsPerBeat, 0, 255),
                    RowsPerMeasure = Math.Clamp(p.RowsPerMeasure, 0, 255),
                };
                return rules.Extended ? Extended(made, p) : made;
        }
    }

    // What the list of OpenMPT behind the file adds. The pitch in Hz is one of the behaviours there.
    private static TrackerProfile Extended(TrackerProfile made, TrackerProfile p)
    {
        TrackerProfile hertz = p.Pitch == PitchLaw.HertzPeriods ? Profiles.With(p, Quirk.PeriodsAreHertz, true) : p;
        return made with
        {
            Quirks = Profiles.FromBits(Profiles.StoredBits(hertz.Quirks)),
            Tempo = p.Tempo,
            RowsPerBeat = Math.Clamp(p.RowsPerBeat, 0, ModelLimits.Rows),
            RowsPerMeasure = Math.Clamp(p.RowsPerMeasure, 0, ModelLimits.Rows),
            Swing = [.. SwingFor(p)],
            Mix = p.Mix,
            GlobalVolume = Math.Clamp(p.GlobalVolume, 0, 256),
            SamplePreAmp = Math.Clamp(p.SamplePreAmp, 0, 2000),
            SynthPreAmp = Math.Clamp(p.SynthPreAmp, 0, 2000),
            Resampling = p.Resampling,
        };
    }

    /// <summary>The weights as a file has them: one for each row of a beat, because a reader cuts or fills the list to that length.</summary>
    internal static uint[] SwingFor(TrackerProfile p)
    {
        uint[] swing = [.. p.Swing];
        int rows = Math.Clamp(p.RowsPerBeat, 1, ModelLimits.Rows);
        if (swing.Length == 0 || swing.Length == rows) return swing;
        uint[] fitted = new uint[rows];
        for (int i = 0; i < rows; i++) fitted[i] = swing[i % swing.Length];
        return OpenMptExtensions.Level(fitted);
    }

    /// <summary>Tells what the file does not keep of the rules and the settings. The tempo mode and the swing are told with the
    /// tempo.</summary>
    /// <param name="p">The profile that was wanted.</param>
    /// <param name="next">The one that a reader finds.</param>
    /// <param name="dialect">The format and its flavour.</param>
    /// <param name="m">The song, for the rules that it leans on.</param>
    /// <param name="losses">The list that grows.</param>
    internal static void Tell(TrackerProfile p, TrackerProfile next, string dialect, TrackerModule m, LossList losses)
    {
        Rules(p, next, dialect, m, losses);
        bool hertz = p.Pitch == PitchLaw.HertzPeriods && next.Pitch == PitchLaw.ItLinear && next.Quirks.Has(Quirk.PeriodsAreHertz);
        One(p.Pitch == next.Pitch || hertz, "way to count pitch", dialect, true, losses);
        One(p.Mix == next.Mix, "mix law", dialect, true, losses);
        One(p.GlobalVolume == next.GlobalVolume, "exact global volume", dialect, true, losses);
        One(p.SamplePreAmp == next.SamplePreAmp, "exact gain of the samples", dialect, true, losses);
        // a MOD has none of the two: that they are silent is told already
        One(p.SynthPreAmp == next.SynthPreAmp || next.Format == TrackerFormat.Mod || (m.Plugins.Length == 0 && !HasFm(m)), "gain of the plugins and the FM chip", dialect, true, losses);
        One(p.PanSeparation == next.PanSeparation, "width of the pan", dialect, true, losses);
        One(p.Stereo == next.Stereo, "choice between stereo and mono", dialect, true, losses);
        One(p.AmigaLimits == next.AmigaLimits || !HasSlides(m), "limits of the Amiga for the pitch", dialect, true, losses);
        One(p.FastVolumeSlides == next.FastVolumeSlides, "fast volume slides", dialect, true, losses);
        One(p.OldEffects == next.OldEffects, "old effects", dialect, true, losses);
        One(p.CompatibleGxx == next.CompatibleGxx, "separate memory of the glide", dialect, true, losses);
        One(p.VBlank == next.VBlank, "timing by the screen", dialect, true, losses);
        One(p.InstrumentMode == next.InstrumentMode, "choice between instruments and samples", dialect, true, losses);
        One(p.PlayZeroVolume == next.PlayZeroVolume, "rule for silent notes", dialect, true, losses);
        One(p.Resampling == next.Resampling, "resampling", dialect, true, losses);
        One(p.Ramp == next.Ramp, "ramp of the volume", dialect, true, losses);
        One(p.ExtendedFilterRange == next.ExtendedFilterRange, "wide range of the filters", dialect, HasFilters(m), losses);
        One(p.PitchWheelDepth == next.PitchWheelDepth, "depth of the pitch wheel", dialect, false, losses);
        One(p.RowsPerBeat == next.RowsPerBeat && p.RowsPerMeasure == next.RowsPerMeasure, "rows of a beat and a measure", dialect, false, losses);
    }

    private static bool HasFm(TrackerModule m)
    {
        foreach (TrackerSample s in m.Samples)
        {
            if (s.Opl is not null) return true;
        }

        return false;
    }

    private static void One(bool same, string what, string dialect, bool sound, LossList losses)
    {
        if (!same) losses.Song($"The {what} of the song: {dialect} does not have it.", sound);
    }

    private static bool HasFilters(TrackerModule m)
    {
        foreach (TrackerInstrument i in m.Instruments)
        {
            if (i.Cutoff is not null || i.Resonance is not null || i.PitchEnvelope.IsFilter) return true;
        }

        return ExtensionWriter.HasMacros(m) || HasMacroEffects(m);
    }

    // The limits hold for notes that slide: the notes themselves are inside them, or were left out.
    private static bool HasSlides(TrackerModule m)
    {
        foreach (TrackerPattern p in m.Patterns)
        {
            foreach (TrackerCell c in p.Cells)
            {
                if (c.Effect is TrackerEffect.PortamentoUp or TrackerEffect.PortamentoDown) return true;
                if (c.Effect == TrackerEffect.ModExtended && (c.Param >> 4) is 1 or 2) return true;
            }
        }

        return false;
    }

    /// <summary>Whether a cell sends a macro.</summary>
    internal static bool HasMacroEffects(TrackerModule m)
    {
        foreach (TrackerPattern p in m.Patterns)
        {
            foreach (TrackerCell c in p.Cells)
            {
                if (c.Effect is TrackerEffect.Macro or TrackerEffect.MacroSmooth) return true;
            }
        }

        return false;
    }

    // One line for the behaviours that the song leans on, and one for the others.
    private static void Rules(TrackerProfile p, TrackerProfile next, string dialect, TrackerModule m, LossList losses)
    {
        List<int> used = RulesInUse.Of(m), other = [];
        string words = "";
        int count = 0;
        for (int q = 0; q < Quirk.Count; q++)
        {
            if (p.Quirks.Has(q) == next.Quirks.Has(q) || (q == Quirk.PeriodsAreHertz && p.Pitch == PitchLaw.HertzPeriods && next.Quirks.Has(q))) continue;
            if (used.IndexOf(q) < 0)
            {
                other.Add(q);
                continue;
            }

            count++;
            if (count <= 8) words += (count == 1 ? "" : ", ") + Quirk.Names[q];
        }

        string more = count > 8 ? $" and {count - 8} more" : "", rename = p.Name == next.Name ? "" : $" The song is played by the rules of {next.Name} and no longer by those of {p.Name}.";
        if (count > 0) losses.Song($"Rules of the old program that the song uses and {dialect} does not say: {words}{more}.{rename}", true);
        else if (other.Count > 0 || rename.Length > 0) losses.Song($"Rules of the old program that the song does not use: {dialect} does not say them.{rename}", false);
    }
}
