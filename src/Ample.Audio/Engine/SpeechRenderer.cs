using System.Globalization;
using System.Text.Json;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Speech;
using Ample.Speech.Flite.Data;
using Ample.Speech.Flite.Lexicon;

namespace Ample.Audio.Engine;

/// <summary>Renders the local speech block in ordinary text or Notes-driven word mode.</summary>
internal sealed class SpeechRenderer : IBlockRenderer, IConfigurableRenderer, IBlockDurationPlanner
{
    private const int WordsMixVoiceHeadroom = 4;
    private const int WordsMaximumVoices = 4;
    public string BlockType => "speech";

    public string Id => "builtin.speech";

    public string Version => "1.10";

    public string Determinism => "machine-exact";

    public string SettingsKey => "speech";

    private static readonly string[] ToolprintEngines = ["retro/formant-2", HumanicoSpeechEngine.HumanicoIdentity, FliteSpeechEngine.Identity];

    public string ToolprintJson => JsonSerializer.Serialize(new
    {
        engines = ToolprintEngines,
        algorithm = "splitmix64-formant-glottal-linear-resample",
        algorithmVersion = 9,
        speechLevels = SpeechLevels.Table,
        humanicoCalibrationSha256 = HumanicoCalibratedSegments.CalibrationSha256,
        humanicoPcmScale = HumanicoCalibratedVoice.PcmScale,
        fliteDataSha256 = FliteDataIdentity.DataSha256,
        fliteSourceCommit = FliteDataIdentity.SourceCommit,
        fliteVoices = FliteSpeechEngine.Voices,
        fliteCgDataSha256 = Ample.Speech.Flite.Cg.FliteCgDataIdentity.Sha256.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key + ":" + pair.Value).ToArray(),
        seedAlgorithm = SpeechSeed.AlgorithmIdentity,
        wordsMixVoiceHeadroom = 4,
        gateFadeMilliseconds = 8,
        internalSampleRate = 10_000,
        dictionarySha256 = HumanicoReferenceManifest.PinnedFixture.DictionarySha256,
        upstreamRevision = HumanicoReferenceManifest.PinnedFixture.UpstreamRevision,
        outputSampleRate = "request",
        floatingPoint = true
    });

    /// <summary>
    /// An unplaced text-mode block lasts as long as its speech: the same plan that the render uses (so the two cannot differ), counted in samples; the build
    /// rounds only the bar count up. Words mode has no length of its own yet (the Notes decide), and a block that cannot be planned says nothing: the render reports it.
    /// </summary>
    public long? PlannedSamples(BlockNode block, TemplateSpec blockTemplate, int sampleRate, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        string Written(string name) => Decode(block.Parameters.FirstOrDefault(p => p.Name == name)?.Value ?? string.Empty);
        string Unitless(string name) => UnitValues.Bare(Written(name), blockTemplate.ParameterSpecs.GetValueOrDefault(name)?.Unit);
        double Number(string name, double fallback) =>
            double.TryParse(Unitless(name), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? value : fallback;
        if (Written("mode").Equals("words", StringComparison.OrdinalIgnoreCase)) return null;
        string text = Written("text"), phonemes = Written("phonemes");
        if (string.IsNullOrWhiteSpace(text) && string.IsNullOrWhiteSpace(phonemes)) return null;
        string engine = Written("engine").ToLowerInvariant() is { Length: > 0 } named ? named : "humanico";
        // the flite settings are read with engine flite only; next to another engine they are ignored (AMP2103 warns), in the plan as in the render
        bool flitePlan = engine == "flite";
        string plannedVoice = flitePlan && Written("voice").ToLowerInvariant() is { Length: > 0 } namedVoice ? namedVoice : FliteSpeechEngine.VoiceName;
        try
        {
            double plannedPitch = engine == "flite" && Written("pitch_hz").Length == 0 ? FliteSpeechEngine.DefaultPitchHzOf(plannedVoice) : Number("pitch_hz", 105);
            double plannedRange = engine == "flite" && Written("pitch_range").Length == 0
                ? FliteSpeechEngine.DefaultPitchRangeHzOf(plannedVoice)
                : flitePlan ? Number("pitch_range", FliteSpeechEngine.DefaultPitchRangeHz) : FliteSpeechEngine.DefaultPitchRangeHz;
            SpeechRequest request = new(text, sampleRate, Number("rate", 1), plannedPitch)
            {
                Maths = SampleMath.Of(block, songVersion),   // the plan of flite is its render: with the maths the render takes, so the memo serves it
                Engine = engine,
                Voice = plannedVoice,
                Phonemes = phonemes.Length == 0 ? null : phonemes,
                PitchRangeHz = plannedRange,
                LeadTrim = flitePlan && Written("lead_trim").Equals("on", StringComparison.OrdinalIgnoreCase),
                PauseScale = flitePlan ? Number("pause_scale", 1) : 1,
                BrightnessDb = flitePlan ? Number("brightness", 0) : 0,
                Lexicon = flitePlan && Written("lexicon") is { Length: > 0 } plannedLexicon ? plannedLexicon : null,
                Spell = flitePlan && Written("spell") is { Length: > 0 } plannedSpell ? plannedSpell : null
            };
            SpeechPlan plan = SpeechPlanner.Plan(request);
            return plan.OutputSamples > 0 ? plan.OutputSamples : null;
        }
        catch (ArgumentException)
        {
            return null;   // invalid phonemes, an unknown engine or voice: the render says so
        }
    }

    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest request, CancellationToken cancellationToken) => RenderWithMemo(request, null, cancellationToken);

    /// <summary>
    /// The render of the block with the words of words mode taken from <paramref name="memo"/> when they were made before (same word, pitch, rate, seed, voice, engine, maths
    /// and every other input of the word): the bytes are the build's, a word that did not change is not made again. A null memo is <see cref="RenderAsync"/>.
    /// </summary>
    /// <param name="request">The block.</param>
    /// <param name="memo">The words made before, or null.</param>
    /// <param name="cancellationToken">The token.</param>
    /// <returns>The outputs.</returns>
    internal ValueTask<IReadOnlyList<RenderOutput>> RenderWithMemo(RenderRequest request, SpeechUnitMemo? memo, CancellationToken cancellationToken)
    {
        string Raw(string name) => request.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value
            ?? request.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        string Text(string name) => Decode(Raw(name));
        // where the speech starts: a curve on rate, pitch, pause or brightness is read there (and at each word in words mode)
        int originSample = checked((int)request.BarStart(FirstActiveBar(request)));
        (double Min, double Max) RangeOf(string name) => request.Template.ParameterSpecs.GetValueOrDefault(name) is { } spec
            ? (spec.Min ?? double.MinValue, spec.Max ?? double.MaxValue)
            : (double.MinValue, double.MaxValue);
        Dictionary<string, double[]?> curves = [];
        double[]? CurveOf(string name)
        {
            if (!curves.TryGetValue(name, out double[]? curve))
            {
                (double Min, double Max) range = RangeOf(name);
                curve = CurveReader.PerSample(Decode(Raw(name)), request.SamplesPerBar, request.SampleRate, request.FirstBar, checked(request.BarCount * request.SamplesPerBar), range.Min, range.Max);
                curves[name] = curve;
            }

            return curve;
        }

        double Number(string name, double fallback)
        {
            if (CurveOf(name) is { } curveValues)
            {
                return CurveReader.At(curveValues, originSample, fallback);
            }

            string? unit = request.Template.ParameterSpecs.GetValueOrDefault(name)?.Unit;
            string value = UnitValues.Bare(Decode(Raw(name)), unit);
            return value.Length == 0 ? fallback : double.TryParse(value, NumberStyles.Float,
                CultureInfo.InvariantCulture, out double number)
                && double.IsFinite(number)
                ? number
                : throw new AmpleException("AMP5351", $"The speech parameter '{name}' must be a finite number"
                    + (unit is { Length: > 0 } ? $", with or without {unit}." : "."));
        }
        int maxSamples = ParseLimit(request.Settings, "max_output_samples");
        int maxWorkingSamples = ParseLimit(request.Settings, "max_working_samples");
        int maxInputCharacters = ParseLimit(request.Settings, "max_input_characters");
        int maxNoteEvents = ParseLimit(request.Settings, "max_note_events");
        // text and phonemes come only from the lines of the block: the template default of text is a sample sentence for a new block in the Studio,
        // it must not fill in a text that the block left out (phonemes only) or hide the error of a block without either
        string Written(string name) => Decode(request.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value ?? string.Empty);
        string inputText = Written("text");
        string phonemes = Written("phonemes");
        // the flite settings are read with engine flite only (AMP2103 warns next to another engine): the render is the one without them
        bool fliteEngine = string.Equals(Text("engine"), "flite", StringComparison.OrdinalIgnoreCase);
        string lexiconText = fliteEngine ? Written("lexicon") : string.Empty, spellText = fliteEngine ? Written("spell") : string.Empty;
        if (maxInputCharacters > 0 && (inputText.Length > maxInputCharacters || phonemes.Length > maxInputCharacters || lexiconText.Length + spellText.Length > maxInputCharacters))
            throw new SpeechResourceLimitException($"Speech input exceeds the configured limit of {maxInputCharacters} characters.");
        int length = checked(request.BarCount * request.SamplesPerBar);
        string mode = Text("mode").ToLowerInvariant() is { Length: > 0 } selected ? selected : "text";
        cancellationToken.ThrowIfCancellationRequested();
        if (maxSamples > 0 && length > maxSamples)
            throw new SpeechResourceLimitException($"Speech output requires {length} samples, above the configured limit of {maxSamples}.");
        long outputWorkingEquivalent = checked(((long)length * 10_000 + request.SampleRate - 1) / request.SampleRate);
        if (mode == "words") outputWorkingEquivalent = checked(outputWorkingEquivalent * 2);
        if (maxWorkingSamples > 0 && outputWorkingEquivalent > maxWorkingSamples)
            throw new SpeechResourceLimitException($"Speech output buffer needs {outputWorkingEquivalent} working samples, above the configured limit of {maxWorkingSamples}.");
        short[] output = new short[length];
        string engine = Text("engine").ToLowerInvariant() is { Length: > 0 } selectedEngine ? selectedEngine : "humanico";
        if (engine is not ("retro" or "humanico" or "flite")) throw new AmpleException("AMP5351", "The speech engine must be 'retro', 'humanico' or 'flite'.");
        // flite has its own pitch (the voice sits lower): a block that does not write pitch_hz gets that one, not the 105 Hz of the other engines
        string voice = fliteEngine && Text("voice").ToLowerInvariant() is { Length: > 0 } namedVoice ? namedVoice : FliteSpeechEngine.VoiceName;
        // a clustergen voice has the pitch and the range of its recording when the block does not say; the numbers are those of the data, so that the plain sound of the voice is what is rendered
        double rate = Number("rate", 1), pitch = engine == "flite" && Written("pitch_hz").Length == 0 ? FliteSpeechEngine.DefaultPitchHzOf(voice) : Number("pitch_hz", 105);
        double pitchRange = engine == "flite" && Written("pitch_range").Length == 0 ? FliteSpeechEngine.DefaultPitchRangeHzOf(voice)
            : fliteEngine ? Number("pitch_range", FliteSpeechEngine.DefaultPitchRangeHz) : FliteSpeechEngine.DefaultPitchRangeHz;
        // a number outside the range of the template is cut to the nearest limit, as the check says (AMP2021) and as the other blocks do
        double gainDb = Math.Clamp(Number("gain", 0), -60, 12);
        pitchRange = Math.Clamp(pitchRange, 0, 200);
        string leadTrimText = fliteEngine && Text("lead_trim").ToLowerInvariant() is { Length: > 0 } leadTrimChoice ? leadTrimChoice : "off";
        if (leadTrimText is not ("on" or "off")) throw new AmpleException("AMP5351", "The speech lead_trim must be 'on' or 'off'.");
        bool leadTrim = leadTrimText == "on";
        double pauseScale = fliteEngine ? Math.Clamp(Number("pause_scale", 1), 0, 4) : 1, brightness = fliteEngine ? Math.Clamp(Number("brightness", 0), 0, 12) : 0;
        string level = Text("level").ToLowerInvariant() is { Length: > 0 } levelChoice ? levelChoice : SpeechLevels.Default;
        if (level is not (SpeechLevels.Engine or SpeechLevels.Matched or SpeechLevels.Peak)) throw new AmpleException("AMP5351", "The speech level must be 'engine', 'matched' or 'peak'.");
        double fitMaxRate = Number("fit_max_rate", 2);
        // plan 3.x: the text must be given on purpose. An explicit empty text (or one with no words in it) is silence; leaving it out is a mistake
        // owner decision 2026-11-19: text and phonemes are given on purpose and are never empty (leave the line out instead); never both
        var textParameter = request.Block.Parameters.FirstOrDefault(p => p.Name == "text");
        var phonemesParameter = request.Block.Parameters.FirstOrDefault(p => p.Name == "phonemes");
        bool hasText = textParameter is not null, hasPhonemes = phonemesParameter is not null;
        if (hasText && string.IsNullOrWhiteSpace(Decode(textParameter!.Value)))
            throw new AmpleException("AMP5351", "The speech text must not be empty: write the words to speak, or remove the text line.");
        if (hasPhonemes && string.IsNullOrWhiteSpace(Decode(phonemesParameter!.Value)))
            throw new AmpleException("AMP5351", "The speech phonemes must not be empty: write the phonemes to speak, or remove the phonemes line.");
        if (mode == "words" && !hasText) throw new AmpleException("AMP5351", "Words mode needs a text parameter with the words to speak.");
        if (mode == "text" && !hasText && !hasPhonemes) throw new AmpleException("AMP5351", "Give text or phonemes to speak.");
        if (hasText && hasPhonemes) throw new AmpleException("AMP5351", "Provide either text or phonemes, not both.");
        if (mode == "words" && hasPhonemes) throw new AmpleException("AMP5351", "phonemes is only valid in text mode.");
        int originBar = FirstActiveBar(request);
        if (mode is not ("text" or "words")) throw new AmpleException("AMP5351", "The speech mode must be 'text' or 'words'.");
        if (engine == "flite" && hasPhonemes && !FliteSpeechEngine.IsClustergen(voice))
        {
            try
            {
                FlitePhoneTable.Translate(phonemes);
            }
            catch (ArgumentException error)
            {
                throw new AmpleException("AMP5351", error.Message.Split(" (Parameter")[0]);
            }
        }

        if (engine == "flite" && !FliteSpeechEngine.Voices.Contains(voice)) throw new AmpleException("AMP5351", "The voice of the flite engine must be kal16, slt, rms or awb.");
        if (engine == "flite" && FliteSpeechEngine.IsClustergen(voice) && hasPhonemes)
            throw new AmpleException("AMP5351", $"The voice {voice} speaks text: phonemes belong to the voice kal16.");
        if (mode == "words" && (leadTrim || pauseScale != 1))
            throw new AmpleException("AMP5351", "lead_trim and pause_scale shape the text of the flite voice: words mode already starts every word with its note.");
        // the words of the block: their own phones and the words that are read letter by letter (the flite engine; a new block has neither line)
        FliteUserLexicon userLexicon = FliteUserLexicon.Empty;
        if (lexiconText.Length > 0 || spellText.Length > 0)
        {
            if (hasPhonemes) throw new AmpleException("AMP5351", "lexicon and spell work on a text: they do not apply to phonemes.");
            try
            {
                userLexicon = FliteUserLexicon.Parse(lexiconText, spellText);
            }
            catch (ArgumentException error)
            {
                throw new AmpleException("AMP5351", error.Message.Split(" (Parameter")[0]);
            }
        }

        // the inline markup of the text (<pitch>, <rate>, <range>, <emph>, <break/>): the flite engine in text mode reads it, nothing else speaks it
        if (FliteMarkup.LooksLikeMarkup(inputText))
        {
            if (engine != "flite") throw new AmpleException("AMP5351", "The tags in the text (<pitch>, <rate>, <range>, <emph>, <break/>) belong to the flite engine.");
            if (mode == "words") throw new AmpleException("AMP5351", "The tags in the text work in text mode: in words mode every word has its note, with its own pitch.");
        }

        if (engine == "flite" && mode == "text" && inputText.Length > 0)
        {
            try
            {
                FliteMarkup.Parse(inputText, pitch, SampleMath.Of(request));
            }
            catch (ArgumentException error)
            {
                throw new AmpleException("AMP5351", error.Message.Split(" (Parameter")[0]);
            }
        }

        string durationPolicy = Text("duration_policy").ToLowerInvariant() is { Length: > 0 } policy ? policy : "natural";
        if (durationPolicy is not ("natural" or "gate" or "fit")) throw new AmpleException("AMP5351", "The speech duration_policy must be 'natural', 'gate' or 'fit'.");
        if (mode == "text" && durationPolicy != "natural") throw new AmpleException("AMP5351", "duration_policy is only valid in words mode.");
        if (mode == "words" && durationPolicy == "fit" && (fitMaxRate < rate || fitMaxRate > 2))
            throw new AmpleException("AMP5351", "fit_max_rate must be at least rate and no greater than 2.");
        SpeechRequest speechRequest = new(inputText, request.SampleRate, rate, pitch, request.Seed, maxSamples, maxWorkingSamples)
        {
            Maths = SampleMath.Of(request),
            Engine = engine,
            Phonemes = phonemes.Length == 0 ? null : phonemes,
            Voice = voice,
            PitchRangeHz = pitchRange,
            LeadTrim = leadTrim,
            PauseScale = pauseScale,
            BrightnessDb = brightness,
            Lexicon = lexiconText.Length == 0 ? null : lexiconText,
            Spell = spellText.Length == 0 ? null : spellText,
            Progress = progress => request.Report?.Invoke(new ProgressReport(
                (double)progress.Completed / Math.Max(1, progress.Total), progress.Stage, (double)progress.Completed / Math.Max(1, progress.Total)))
        };
        // a curve on pitch_range or pause_scale is read at the start of each phrase (the text split at . , ? ! ; : and line breaks), flite text mode
        bool perPhrase = mode == "text" && engine == "flite" && (CurveOf("pitch_range") is not null || CurveOf("pause_scale") is not null);
        SpeechResult speech = mode == "text" && ActiveBars(request).Count > 0
            ? perPhrase ? RenderPhrases(speechRequest, inputText, originSample, (name, fixedValue, sample) => CurveReader.At(CurveOf(name), sample, fixedValue), memo, cancellationToken)
            : Utter(speechRequest, memo, cancellationToken)
            : new([], request.SampleRate, [], IdentityOf(engine, voice));
        // ample 3: the word mix is summed in double with no rounding and no clip (wide, 16-bit scale); the engines' PCM stays 16-bit source data
        bool floating = InstrumentOut.Floats("speech", request);
        double[]? wide = floating && mode == "words" && ActiveBars(request).Count > 0 ? new double[output.Length] : null;
        SpeechWordsRender musical = mode == "words" && ActiveBars(request).Count > 0
            ? RenderWords(request, output, wide, inputText, rate, pitch, fitMaxRate, durationPolicy, engine,
                maxWorkingSamples, maxNoteEvents, brightness, userLexicon, voice, (name, fixedValue, sample) => CurveReader.At(CurveOf(name), sample, fixedValue), memo, cancellationToken)
            : new([], []);
        IReadOnlyList<SpeechWordTiming> musicalTimings = musical.Timings;
        if (mode != "words") CopyText(request, output, speech, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        // level matched: the same gain is equally loud for every engine
        double levelDb = level == SpeechLevels.Matched ? SpeechLevels.OffsetDb(engine)
            : level == SpeechLevels.Peak ? (wide is not null ? PeakOffsetDbWide(wide, SampleMath.Of(request)) : PeakOffsetDb(output, SampleMath.Of(request))) : 0;
        double[]? gainCurve = CurveOf("gain");
        // ample 3: the gain stage in double without the rounding and the clip to 16 bits; the take is float (the engines give 16-bit PCM, the mix of words clips at 16 bits)
        float[]? floated = floating ? GainFloat(wide ?? [.. output.Select(s => (double)s)], gainCurve, gainDb + levelDb, levelDb, cancellationToken) : null;
        long gainClipped = floating ? 0 : gainCurve is null ? ApplyGain(output, gainDb + levelDb, cancellationToken) : ApplyGainCurve(output, gainCurve, levelDb, cancellationToken);
        // saturation is never the normal strategy and never silent: it is reported with the take (kind and the number of samples that were cut)
        List<SpeechWarning> reported = [.. musical.Warnings];
        if (musical.MixClippedSamples > 0) reported.Add(new("mix-clipped", -1) { Samples = musical.MixClippedSamples });
        if (gainClipped > 0) reported.Add(new("gain-clipped", -1) { Samples = gainClipped });
        // where each word stands in the (decoded) text of this take, so that an editor can mark it; none for phonemes (they are not words of a text)
        IReadOnlyList<SpeechWordSpan>? spans = mode != "words" && engine == "flite" ? speech.Spans : phonemes.Length == 0 ? SpeechText.WordSpans(inputText) : null;
        List<SpeechTimingMetadata> wordMetadata = [];
        foreach (SpeechWordTiming word in speech.Words.Concat(musicalTimings))
        {
            cancellationToken.ThrowIfCancellationRequested();
            SpeechWordSpan? span = spans is not null && word.WordIndex >= 0 && word.WordIndex < spans.Count ? spans[word.WordIndex] : null;
            wordMetadata.Add(new(word.WordIndex, word.StartSample, word.EndSample, word.SourceWord, span?.From, span?.To));
        }
        string metadata = JsonSerializer.Serialize(new
        {
            speech = new
            {
                mode,
                engine = mode == "words" ? IdentityOf(engine, voice) : speech.EngineIdentity,
                provisional = engine == "humanico",
                algorithm = engine switch
                {
                    "humanico" => "candidate-calibrated-klatt-linear-resample",
                    "flite" => FliteSpeechEngine.IsClustergen(voice) ? "flite-clustergen-mlsa-linear-resample" : "flite-kal16-diphone-lpc-linear-resample",
                    _ => "splitmix64-formant-glottal-linear-resample"
                },
                calibrationSha256 = engine == "humanico" ? HumanicoCalibratedSegments.CalibrationSha256 : null,
                pcmScale = engine == "humanico" ? HumanicoCalibratedVoice.PcmScale : (double?)null,
                internalSampleRate = engine == "flite" ? FliteSpeechEngine.InternalRate : 10_000,
                dictionarySha256 = engine == "flite" ? null : HumanicoReferenceManifest.PinnedFixture.DictionarySha256,
                upstreamRevision = engine == "flite" ? FliteDataIdentity.SourceCommit : HumanicoReferenceManifest.PinnedFixture.UpstreamRevision,
                fliteDataSha256 = engine == "flite" ? FliteDataIdentity.DataSha256 : null,
                fliteVoice = engine == "flite" ? voice : null,
                fliteVoiceDataSha256 = engine == "flite" && FliteSpeechEngine.IsClustergen(voice) ? Ample.Speech.Flite.Cg.FliteCgDataIdentity.Sha256[voice] : null,
                level,
                levelOffsetDb = levelDb,
                leadTrim = engine == "flite" ? leadTrim : (bool?)null,
                pauseScale = engine == "flite" ? pauseScale : (double?)null,
                brightnessDb = engine == "flite" ? brightness : (double?)null,
                userLexicon = engine == "flite" && !userLexicon.IsEmpty ? userLexicon.Canonical : null,
                sampleRate = speech.SampleRate,
                renderer = Id,
                rendererVersion = Version,
                placementStartBar = originBar,
                rangeFirstBar = request.FirstBar,
                words = wordMetadata,
                warnings = reported
            }
        });
        cancellationToken.ThrowIfCancellationRequested();
        byte[] wav = floated is not null ? FloatTake.Encode(floated, null, request.SampleRate) : Wav.Encode(output, request.SampleRate, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", wav) { MetadataJson = metadata }]);
    }

    // one utterance of the engine, or the same one made before: the key is every value the engine gets (the progress left out), with the lengths of the texts so that no two can read the same
    private static SpeechResult Utter(SpeechRequest request, SpeechUnitMemo? memo, CancellationToken token)
    {
        string key = memo is null ? string.Empty : string.Create(
            CultureInfo.InvariantCulture, $"speech-utterance/1|{request.Text.Length}|{request.Phonemes?.Length}|{request.Lexicon?.Length}|{request with { Progress = null }}");
        if (memo is not null && memo.TryGet(key, out SpeechUnit? made) && made.Utterance is { } known) return known;
        SpeechResult result = request.Engine == "flite" ? FliteSpeechEngine.Render(request, token) : HumanicoSpeechEngine.Render(request, token);
        memo?.Put(key, new SpeechUnit(result.Samples, [], 0) { Utterance = result });
        return result;
    }

    private static string IdentityOf(string engine, string voice) => engine switch
    {
        "humanico" => HumanicoSpeechEngine.HumanicoIdentity,
        "flite" => FliteSpeechEngine.IdentityOf(voice),
        _ => "retro/formant-2"
    };

    // the bars in which the block speaks, as the song counts them (a song with later tempos or meters shows the block as one bar)
    private static IReadOnlySet<int> ActiveBars(RenderRequest request) => request.Span?.Active ?? request.ActiveBars;

    private static int FirstActiveBar(RenderRequest request) => ActiveBars(request) is { Count: > 0 } active ? active.Min() : request.FirstBar;

    private static void CopyText(RenderRequest request, short[] output, SpeechResult speech, CancellationToken token)
    {
        IReadOnlySet<int> active = ActiveBars(request);
        long speechStart = -request.BarStart(FirstActiveBar(request));
        int absoluteBar = request.FirstBar;
        long next = request.BarStart(absoluteBar + 1);
        for (int i = 0; i < output.Length; i++)
        {
            if ((i & 255) == 0) token.ThrowIfCancellationRequested();
            while (i >= next) next = request.BarStart(++absoluteBar + 1);
            long source = speechStart + i;
            if (active.Contains(absoluteBar) && source >= 0 && source < speech.Samples.Length) output[i] = speech.Samples[(int)source];
        }
    }

    // the text split into phrases at . , ? ! ; : and line breaks; each phrase keeps its closing mark (the planner turns it into a pause), with its start in the text
    internal static List<(string Text, int From)> Phrases(string text)
    {
        List<(string Text, int From)> phrases = [];
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] is '.' or ',' or '?' or '!' or ';' or ':' or '\n')
            {
                while (i + 1 < text.Length && text[i + 1] is '.' or '?' or '!' or '\n') i++;
                if (text[start..(i + 1)].Any(char.IsLetterOrDigit)) phrases.Add((text[start..(i + 1)], start));
                start = i + 1;
            }
        }

        if (start < text.Length && text[start..].Any(char.IsLetterOrDigit)) phrases.Add((text[start..], start));
        return phrases;
    }

    // renders the phrases one by one with the pitch_range the curve has where each phrase starts, and joins them. The gap between two phrases is the
    // silence Flite put around their words (the tail of one and the lead of the next), times the pause_scale the curve has where the gap starts.
    private static SpeechResult RenderPhrases(SpeechRequest whole, string text, int originSample, Func<string, double, long, double> follow, SpeechUnitMemo? memo,
        CancellationToken token)
    {
        List<short> samples = [];
        List<SpeechWordTiming> words = [];
        List<SpeechWordSpan> spans = [];
        string identity = string.Empty;
        int wordOffset = 0, pendingTail = 0;
        bool first = true;
        foreach ((string phrase, int from) in Phrases(text))
        {
            token.ThrowIfCancellationRequested();
            double scale = Math.Clamp(follow("pause_scale", whole.PauseScale, originSample + samples.Count), 0, 4);
            SpeechRequest one = whole with
            {
                Text = phrase,
                PitchRangeHz = Math.Clamp(follow("pitch_range", whole.PitchRangeHz, originSample + samples.Count), 0, 200),
                PauseScale = 1,
            };
            SpeechResult part = Utter(one, memo, token);
            identity = part.EngineIdentity;
            if (part.Words.Count == 0)
            {
                continue;
            }

            int bodyStart = part.Words[0].StartSample, bodyEnd = part.Words[^1].EndSample;
            if (first)
            {
                samples.AddRange(part.Samples.Take(bodyStart));
            }
            else
            {
                int gap = (int)Math.Round((pendingTail + bodyStart) * scale);
                samples.AddRange(new short[gap]);
            }

            int shift = samples.Count - bodyStart;
            foreach (SpeechWordTiming word in part.Words) words.Add(new(word.WordIndex + wordOffset, word.StartSample + shift, word.EndSample + shift, word.SourceWord));
            foreach (SpeechWordSpan span in part.Spans ?? SpeechText.WordSpans(phrase)) spans.Add(new(span.Word, span.From + from, span.To + from));
            samples.AddRange(part.Samples.Skip(bodyStart).Take(bodyEnd - bodyStart));
            pendingTail = part.Samples.Length - bodyEnd;
            wordOffset += part.Words.Count;
            first = false;
        }

        samples.AddRange(new short[pendingTail]);
        return new SpeechResult([.. samples], whole.SampleRate, words, identity) { Spans = spans };
    }

    /// <summary>
    /// The gain stage of a float song (ample 3): the same factors as <see cref="ApplyGain"/> and <see cref="ApplyGainCurve"/>,
    /// the samples divided by 32768 as floats, no rounding and no clip.
    /// </summary>
    private static float[] GainFloat(double[] samples, double[]? gainCurve, double fixedDb, double offsetDb, CancellationToken token)
    {
        float[] result = new float[samples.Length];
        double lastDb = double.NaN, factor = 1;
        for (int i = 0; i < samples.Length; i++)
        {
            if ((i & 1023) == 0) token.ThrowIfCancellationRequested();
            double db = gainCurve is null ? fixedDb : Math.Clamp(gainCurve[Math.Min(i, gainCurve.Length - 1)], -60, 12) + offsetDb;
            if (db != lastDb)
            {
                lastDb = db;
                factor = db == 0 ? 1 : DeterministicMath.Exp10(db / 20);
            }

            result[i] = (float)(samples[i] * factor / 32768.0);
        }

        return result;
    }

    // a gain in dB per sample (a curve on gain), plus the offset of the level; the samples are rounded and counted as in ApplyGain
    private static long ApplyGainCurve(short[] samples, double[] gainDb, double offsetDb, CancellationToken token)
    {
        long clipped = 0;
        double lastDb = double.NaN, factor = 1;
        for (int i = 0; i < samples.Length; i++)
        {
            if ((i & 1023) == 0) token.ThrowIfCancellationRequested();
            double db = Math.Clamp(gainDb[Math.Min(i, gainDb.Length - 1)], -60, 12) + offsetDb;
            if (db != lastDb)
            {
                lastDb = db;
                factor = db == 0 ? 1 : DeterministicMath.Exp10(db / 20);
            }

            double scaled = Math.Round(samples[i] * factor, MidpointRounding.ToEven);
            if (scaled is > short.MaxValue or < short.MinValue) clipped++;
            samples[i] = (short)Math.Clamp(scaled, short.MinValue, short.MaxValue);
        }

        return clipped;
    }

    /// <summary>The gain in dB that brings the loudest sample to <see cref="SpeechLevels.PeakDb"/>; 0 for silence.</summary>
    internal static double PeakOffsetDbWide(double[] samples, SampleMath math)
    {
        double peak = 0;
        foreach (double s in samples) peak = Math.Max(peak, Math.Abs(s));
        return peak == 0 ? 0 : SpeechLevels.PeakDb - (20 * math.Log10(peak / 32768.0));
    }

    /// <summary>The gain in dB that brings the loudest sample to <see cref="SpeechLevels.PeakDb"/>; 0 for silence.</summary>
    /// <param name="samples">The samples.</param>
    /// <param name="math">The maths.</param>
    /// <returns>The offset.</returns>
    internal static double PeakOffsetDb(short[] samples, SampleMath math)
    {
        int peak = 0;
        foreach (short s in samples)
        {
            peak = Math.Max(peak, Math.Abs((int)s));
        }

        return peak == 0 ? 0 : SpeechLevels.PeakDb - (20 * math.Log10(peak / 32768.0));
    }

    private static long ApplyGain(short[] samples, double gainDb, CancellationToken token)
    {
        if (gainDb == 0) return 0;
        long clipped = 0;
        double factor = DeterministicMath.Exp10(gainDb / 20);   // not Math.Pow: the C library of the platform may differ in the last bit, and a sample could round the other way
        for (int i = 0; i < samples.Length; i++)
        {
            if ((i & 1023) == 0) token.ThrowIfCancellationRequested();
            double scaled = Math.Round(samples[i] * factor, MidpointRounding.ToEven);
            if (scaled is > short.MaxValue or < short.MinValue) clipped++;
            samples[i] = (short)Math.Clamp(scaled, short.MinValue, short.MaxValue);
        }

        return clipped;
    }

    private static SpeechWordsRender RenderWords(RenderRequest request, short[] output, double[]? wide, string text, double rate, double pitch,
        double fitMaxRate, string policy, string engine, int maxWorkingSamples, int maxNoteEvents, double brightness, FliteUserLexicon userLexicon, string fliteVoice,
        Func<string, double, long, double> follow, SpeechUnitMemo? memo, CancellationToken token)
    {
        SampleMath maths = SampleMath.Of(request);   // the block's maths (#2519): the pitch of a note, the planner's contour and the voices
        int[] mix = new int[output.Length];
        string[] words = [.. SpeechText.Words(text)];
        if (words.Length == 0) return new([], []);   // an explicit empty text, or one without words (only punctuation): silence, with or without Notes
        List<(SpeechNoteEvent Note, long Start, long Gate)> events = [];
        long ordinal = 0;
        int lastBar = checked(request.FirstBar + request.BarCount - 1);
        for (int bar = 1; bar <= lastBar; bar++)
        {
            token.ThrowIfCancellationRequested();
            double planningProgress = (double)(bar - request.FirstBar + 1) / Math.Max(1, request.BarCount);
            request.Report?.Invoke(new ProgressReport(planningProgress, "words-planning", planningProgress));
            token.ThrowIfCancellationRequested();
            foreach ((int midi, double beat, double beats, int velocity) in BuiltInRenderers.NoteEventsOf(request, bar))
            {
                token.ThrowIfCancellationRequested();
                if (maxNoteEvents > 0 && events.Count >= maxNoteEvents)
                    throw new SpeechResourceLimitException($"Speech note events exceed the configured limit of {maxNoteEvents}.");
                long start = checked((long)(bar - request.FirstBar) * request.SamplesPerBar + (long)Math.Round(beat / request.BeatsPerBar * request.SamplesPerBar));
                long gate = Math.Max(1, (long)Math.Round(beats / request.BeatsPerBar * request.SamplesPerBar));
                long tick = checked((bar * 4L * 1_000_000) + (long)Math.Round(beat * 1_000_000));
                events.Add((new SpeechNoteEvent(tick, midi, velocity, 0, ordinal++), start, gate));
            }
        }
        if (events.Count == 0) throw new AmpleException("AMP5351", "Words mode needs at least one positive Notes event.");
        int referenceMidi = (int)Math.Round(ReadNumber(request, "reference_midi", 60));
        // tuning concert (the default from ample 2): note 69 is 440 Hz, unless reference_hz is written; tuning voice: pitch_hz is the reference as before
        string tuning = request.Block.Parameters.LastOrDefault(p => p.Name == "tuning")?.Value.Trim().Trim('"').ToLowerInvariant() is { Length: > 0 } writtenTuning
            ? writtenTuning : AmpleVersions.OfBlock(request.Block, request.AmpleVersion) >= 2 ? "concert" : "voice";
        if (tuning is not ("concert" or "voice")) throw new AmpleException("AMP5351", "The speech tuning must be 'concert' or 'voice'.");
        bool concert = tuning == "concert" && request.Block.Parameters.All(p => p.Name != "reference_hz");
        double referenceHz = concert ? FliteSpeechEngine.NotePitchHz(referenceMidi, 69, 440) : ReadNumber(request, "reference_hz", pitch);
        IReadOnlyList<SpeechWordNote> assignments = [.. HumanicoWordNotePlanner.Assign(words, events.Select(e => e.Note))];
        if (maxWorkingSamples > 0 && engine != "flite")   // flite cannot count the samples of a word before it speaks it: it keeps the budget while it renders
        {
            long plannedWorkingSamples = 0;
            foreach (SpeechWordNote assignment in assignments)
            {
                token.ThrowIfCancellationRequested();
                SpeechNoteEvent note = assignment.Note;
                SpeechNotePitch mapped = HumanicoNotePitchMapper.Map(note, referenceMidi, referenceHz, maths);
                // a word may use only what is left of the cumulative budget, so nothing large is planned once the limit is reached
                int remainingFrames = (int)Math.Max(1, maxWorkingSamples / 50 - plannedWorkingSamples / 50);
                int frames = engine == "humanico"
                    ? HumanicoCalibratedVoice.PlanPhones(HumanicoFrontEnd.WordToPhones(assignment.Word), rate,
                        remainingFrames, token).Count
                    : HumanicoFramePlanner.Plan(HumanicoSegmentPlanner.PlanWord(assignment.Word, token), mapped.FundamentalHz, rate, maths, token).Count;
                plannedWorkingSamples = checked(plannedWorkingSamples + (long)frames * 50);
                if (plannedWorkingSamples > maxWorkingSamples)
                    throw new SpeechResourceLimitException($"Speech words require {plannedWorkingSamples} working samples, above the configured limit of {maxWorkingSamples}.");
            }
        }
        List<SpeechWordTiming> timings = [];
        List<SpeechWarning> warnings = [];
        List<WordVoice> voices = [];
        long fliteWorkingSamples = 0;
        foreach (SpeechWordNote assignment in assignments)
        {
            token.ThrowIfCancellationRequested();
            double progress = (double)assignment.WordIndex / words.Length;
            request.Report?.Invoke(new ProgressReport(progress, "words-synthesis", progress));
            token.ThrowIfCancellationRequested();
            (SpeechNoteEvent Note, long Start, long Gate) placement = events.Single(e => e.Note.Ordinal == assignment.Note.Ordinal);
            // a curve on rate, reference_hz, fit_max_rate or brightness is read at the start of each word (the note of the word)
            double wordRate = follow("rate", rate, placement.Start), wordFit = follow("fit_max_rate", fitMaxRate, placement.Start), wordBrightness = follow("brightness", brightness, placement.Start);
            // reference_hz not written: pitch_hz is the reference
            string referenceName = request.Block.Parameters.Any(p => p.Name == "reference_hz") ? "reference_hz" : "pitch_hz";
            double wordReferenceHz = concert ? referenceHz : follow(referenceName, referenceHz, placement.Start);
            SpeechNotePitch mapped = HumanicoNotePitchMapper.Map(placement.Note, referenceMidi, wordReferenceHz, maths);
            short[] samples;
            // everything that decides the samples of this word (the start, the amplitude and the mix are applied after it, from the word's place)
            string unitKey = memo is null ? string.Empty : string.Join('|', "speech-unit/1", engine, fliteVoice, assignment.Word, assignment.WordIndex, request.Seed, request.SampleRate,
                maths.ToString(), AmpleVersions.OfBlock(request.Block, request.AmpleVersion), placement.Note.MidiPitch, mapped.FundamentalHz.ToString("R", CultureInfo.InvariantCulture),
                wordRate.ToString("R", CultureInfo.InvariantCulture), policy, wordFit.ToString("R", CultureInfo.InvariantCulture), placement.Gate,
                wordBrightness.ToString("R", CultureInfo.InvariantCulture), userLexicon.IsEmpty ? string.Empty : userLexicon.Canonical, wordReferenceHz.ToString("R", CultureInfo.InvariantCulture),
                referenceMidi, maxWorkingSamples);
            int warningsBefore = warnings.Count;
            long workingBefore = fliteWorkingSamples;
            if (memo is not null && memo.TryGet(unitKey, out SpeechUnit? made))
            {
                samples = made.Samples;
                foreach (string kind in made.Warnings) warnings.Add(new(kind, assignment.WordIndex));
                fliteWorkingSamples += made.Working;
            }
            else
            {
                if (engine == "flite")
                {
                    // the pitch of the note is made without a library function (the mapper above checks the note and gives the amplitude)
                    double noteHz = FliteSpeechEngine.NotePitchHz(placement.Note.MidiPitch, referenceMidi, wordReferenceHz);
                    samples = RenderFliteWord(request, assignment, noteHz, wordRate, policy, wordFit, placement.Gate, warnings, ref fliteWorkingSamples,
                        maxWorkingSamples, wordBrightness, userLexicon, fliteVoice, token);
                }
                else
                {
                    IReadOnlyList<SpeechPhone> phones = HumanicoFrontEnd.WordToPhones(assignment.Word);
                    int frameLimit = maxWorkingSamples > 0 ? Math.Max(1, maxWorkingSamples / 50) : 0;
                    double effectiveRate = wordRate;
                    int frameCount = engine == "humanico"
                        ? HumanicoCalibratedVoice.PlanPhones(phones, wordRate, frameLimit, token).Count
                        : SpeechPlanner.PlanWord(assignment.Word, mapped.FundamentalHz, wordRate, maths, token).Count;
                    int internalSamples = checked(frameCount * 50);
                    if (maxWorkingSamples > 0 && internalSamples > maxWorkingSamples)
                        throw new SpeechResourceLimitException(
                            $"Speech word {assignment.WordIndex + 1} requires {internalSamples} working samples, above the configured limit of {maxWorkingSamples}.");
                    if (policy == "fit")
                    {
                        double naturalSamples = frameCount * 50d * request.SampleRate / 10_000d;
                        double fitRate = Math.Min(wordFit, wordRate * naturalSamples / placement.Gate);
                        if (fitRate > wordRate)
                        {
                            warnings.Add(new("fit-accelerated", assignment.WordIndex));
                            effectiveRate = fitRate;
                        }
                    }
                    ulong wordSeed = SpeechSeed.ForWord(request.Seed, assignment.WordIndex);
                    if (engine == "humanico")
                    {
                        double[] audio = HumanicoCalibratedVoice.RenderPhones(phones, mapped.FundamentalHz,
                            effectiveRate, wordSeed, frameLimit, maths, token);
                        HumanicoPcmResult pcm = HumanicoCalibratedVoice.ToPcm(audio, token);
                        if (pcm.ClippedSamples > 0) throw new InvalidOperationException("Humanico voice exceeded its PCM headroom.");
                        samples = pcm.Samples;
                    }
                    else
                    {
                        IReadOnlyList<SpeechFrame> frames = SpeechPlanner.PlanWord(assignment.Word, mapped.FundamentalHz, effectiveRate, maths, token);
                        samples = HumanicoFrameSynthesizer.Render(frames, wordSeed, maths, token);
                    }
                    samples = Resample(samples, 10_000, request.SampleRate, request.Report, token);
                }

                memo?.Put(unitKey, new SpeechUnit(samples, [.. warnings.Skip(warningsBefore).Select(w => w.Kind)], fliteWorkingSamples - workingBefore));
            }

            long start = placement.Start;
            long limit = policy == "natural" ? samples.Length : Math.Min(samples.Length, placement.Gate);
            if (policy != "natural" && samples.Length > placement.Gate)
                warnings.Add(new("duration-cropped", assignment.WordIndex));
            int fadeSamples = policy == "natural" ? 0 : Math.Min((int)limit, (int)Math.Round(request.SampleRate * 0.008, MidpointRounding.ToEven));
            long timingStart = Math.Max(0, placement.Start), timingEnd = Math.Min(output.Length, placement.Start + limit);
            if (timingEnd > timingStart) timings.Add(new(assignment.WordIndex, checked((int)timingStart), checked((int)timingEnd), assignment.Word));
            voices.Add(new(start, limit, samples, mapped.Amplitude, fadeSamples));
        }

        // the polyphony limit is judged on what is audible: the words that were assigned, for as long as each one sounds (a natural word
        // goes on after its note-off; a note without a word, such as the fifth note of a chord with one word, is not a voice)
        ValidatePolyphony(voices);
        foreach (WordVoice voice in voices)
        {
            for (int i = 0; i < voice.Length && voice.Start + i < output.Length; i++)
            {
                if ((i & 1023) == 0) token.ThrowIfCancellationRequested();
                if (voice.Start + i < 0) continue;
                int index = checked((int)(voice.Start + i));
                double fade = voice.FadeSamples > 0 && i >= voice.Length - voice.FadeSamples
                    ? (voice.Length - i - 1d) / voice.FadeSamples
                    : 1;
                if (wide is not null)
                {
                    wide[index] += voice.Samples[i] * voice.Amplitude * Math.Max(0, fade) / WordsMixVoiceHeadroom;
                    continue;
                }

                int contribution = (int)Math.Round(voice.Samples[i] * voice.Amplitude * Math.Max(0, fade) / WordsMixVoiceHeadroom, MidpointRounding.ToEven);
                mix[index] = checked(mix[index] + contribution);
            }
        }

        long mixClipped = 0;
        for (int i = 0; wide is null && i < output.Length; i++)
        {
            if ((i & 1023) == 0) token.ThrowIfCancellationRequested();
            if (mix[i] is > short.MaxValue or < short.MinValue) mixClipped++;
            output[i] = (short)Math.Clamp(mix[i], short.MinValue, short.MaxValue);
        }

        return new(timings, warnings, mixClipped);
    }

    /// <summary>One word that sounds: where it starts, how many samples it lasts, its samples, its note amplitude and its release fade.</summary>
    private sealed record WordVoice(long Start, long Length, short[] Samples, double Amplitude, int FadeSamples);

    private static void ValidatePolyphony(IReadOnlyList<WordVoice> voices)
    {
        List<long> activeEnds = [];
        foreach (WordVoice voice in voices.OrderBy(v => v.Start))
        {
            activeEnds.RemoveAll(end => end <= voice.Start);
            if (activeEnds.Count >= WordsMaximumVoices)
                throw new AmpleException("AMP5351", $"Words mode supports at most {WordsMaximumVoices} overlapping Notes voices.");
            activeEnds.Add(checked(voice.Start + voice.Length));
        }
    }

    /// <summary>
    /// One word of the flite engine in words mode: the note pitch (inside the range the voice can follow; outside it the word is sung an octave away and the take says so),
    /// the speed of the policy (fit speaks a word faster, up to <paramref name="fitMaxRate"/>, when its note is shorter), kept inside the working budget, at the rate of the block.
    /// </summary>
    private static short[] RenderFliteWord(RenderRequest request, SpeechWordNote assignment, double requestedHz, double rate, string policy, double fitMaxRate, long gate,
        List<SpeechWarning> warnings, ref long workingSamples, int maxWorkingSamples, double brightness, FliteUserLexicon userLexicon, string voice, CancellationToken token)
    {
        // a note outside the range of the voice is sung an octave (or more) away, as the same note name, and so is a word that would click at that pitch; the take says which words were moved
        // the working budget counts samples at 10 kHz (as for Humanico); the same number of seconds is allowed at the 16 kHz of the voice
        long limit = maxWorkingSamples > 0 ? Math.Max(1, (long)maxWorkingSamples * FliteSpeechEngine.InternalRate / 10_000) : 0;
        long spent = workingSamples;   // a local function cannot read a ref parameter
        long Left() => limit > 0 ? Math.Max(1, limit - spent) : 0;
        bool moved = false;
        short[] Sing(double atRate)
        {
            short[] made = FliteSpeechEngine.RenderSungWord(assignment.Word, requestedHz, atRate, Left(), userLexicon.IsEmpty ? null : userLexicon, voice, out double sung, token);
            if (Math.Abs(sung - requestedHz) > 1e-9) moved = true;
            return made;
        }

        short[] sound = Sing(rate);
        if (policy == "fit" && sound.Length > 0)
        {
            double natural = sound.Length * (double)request.SampleRate / FliteSpeechEngine.InternalRate;
            double fitRate = Math.Min(fitMaxRate, rate * natural / gate);
            if (fitRate > rate)
            {
                warnings.Add(new("fit-accelerated", assignment.WordIndex));
                sound = Sing(fitRate);
            }
        }

        if (moved) warnings.Add(new("pitch-folded", assignment.WordIndex));

        workingSamples = checked(workingSamples + sound.Length);
        if (limit > 0 && workingSamples > limit)
            throw new SpeechResourceLimitException($"Speech words require {workingSamples} working samples at 16 kHz, above the configured limit of {limit}.");
        FliteSpeechEngine.Brighten(sound, brightness);   // the tone control of the voice, as in text mode (the word is our own array)
        return Resample(sound, FliteSpeechEngine.InternalRate, request.SampleRate, request.Report, token);
    }

    private static short[] Resample(short[] source, int sourceRate, int outputRate, Action<ProgressReport>? report, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (source.Length == 0) return [];
        int length = checked((int)Math.Round(source.Length * (double)outputRate / sourceRate));
        short[] output = new short[length];
        for (int i = 0; i < output.Length; i++)
        {
            if ((i & 255) == 0)
            {
                token.ThrowIfCancellationRequested();
                double fraction = (double)i / Math.Max(1, output.Length);
                report?.Invoke(new ProgressReport(fraction, "speech-resampling", fraction));
                token.ThrowIfCancellationRequested();
            }
            double position = i * (double)sourceRate / outputRate;
            int left = Math.Min((int)position, source.Length - 1);
            int right = Math.Min(left + 1, source.Length - 1);
            output[i] = (short)Math.Round(source[left] + (source[right] - source[left]) * (position - left), MidpointRounding.ToEven);
        }
        return output;
    }

    private static double ReadNumber(RenderRequest request, string name, double fallback)
    {
        string value = request.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? string.Empty;
        if (value.Length == 0) return fallback;
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) || !double.IsFinite(parsed))
            throw new AmpleException("AMP5351", $"The speech parameter '{name}' must be a finite number.");
        return parsed;
    }

    private static string Decode(string value)
    {
        string text = value.Trim();
        return text.Length >= 2 && text[0] == '"' && text[^1] == '"'
            ? text[1..^1].Replace("\\\"", "\"", StringComparison.Ordinal)
                .Replace("\\\\", "\\", StringComparison.Ordinal)
            : text;
    }

    private static int ParseLimit(IReadOnlyDictionary<string, string>? settings, string name)
    {
        string? text = settings?.GetValueOrDefault(name)
            ?? settings?.GetValueOrDefault($"speech.{name}");
        return string.IsNullOrWhiteSpace(text) ? 0 : int.TryParse(Decode(text), NumberStyles.None, CultureInfo.InvariantCulture, out int value)
            && value > 0
            ? value
            : throw new AmpleException("AMP5351", $"The speech setting '{name}' must be a positive whole number.");
    }

    private sealed record SpeechTimingMetadata(int Index, int StartSample, int EndSample, string Text, int? From = null, int? To = null);
    private sealed record SpeechWarning(string Kind, int WordIndex)
    {
        /// <summary>For a clipping warning: how many samples were cut; 0 for the others.</summary>
        public long Samples { get; init; }
    }

    private sealed record SpeechWordsRender(IReadOnlyList<SpeechWordTiming> Timings, IReadOnlyList<SpeechWarning> Warnings, long MixClippedSamples = 0);
}
