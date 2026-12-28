using Ample.Audio.Instruments;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// The files a block reads while it renders: the sample folders, the lyrics, MIDI and audio files it names, its SoundFont and the module it is expanded from.
/// A change to one of them makes the take of that block (and the blocks that read it) out of date, although the song text did not change.
/// This only finds the files; the build engine still hashes their content into the plan.
/// </summary>
public static class BlockFiles
{
    /// <summary>Resolves the WAV impulse response selected by a convolution block, including installed pack presets.</summary>
    public static string? ConvolutionImpulse(string projectRoot, string? ampleRoot, BlockNode block) => block.Type == "convolution" ? ImportAudioRenderer.FileOf(projectRoot, block, ampleRoot) : null;

    /// <summary>Gets the existing files a block reads, as full paths in a stable order.</summary>
    public static IReadOnlyList<string> Of(string projectRoot, string? ampleRoot, AmpleDocument doc, BlockNode block,
        ISet<string>? setFiles = null, SpecData? spec = null, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(projectRoot);
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(block);
        SortedSet<string> files = new(StringComparer.Ordinal);
        void Add(string? path) { if (path is not null && File.Exists(path)) files.Add(path); }
        void Folder(string folder)
        {
            try
            {
                string full = SampleSet.ResolveFolder(projectRoot, ampleRoot, folder);
                if (SampleSet.IsSfz(folder))
                {
                    foreach (string used in SampleSet.SfzFiles(projectRoot, ampleRoot, folder, asDrumKit: block.Type == "drums")) Add(used);
                    return;
                }

                if (!Directory.Exists(full)) return;
                foreach (string wav in EngineFiles.FilesIn(full, "*.wav")) { Add(wav); setFiles?.Add(wav); }
                Add(Path.Combine(full, SampleSet.SettingsFile));
            }
            catch (Exception ex) when (ex is AmpleException or IOException)
            {
                // A folder or .sfz that cannot be found or read is reported by the renderer.
            }
        }

        if (block.Type == "sequencer") foreach (string sequenceFile in SequencerFiles.Of(projectRoot, ampleRoot, block, setFiles)) files.Add(sequenceFile);
        if (block.Type == "tracker") foreach (string trackerFile in Ample.Audio.Tracker.TrackerFiles.Of(projectRoot, ampleRoot, block, token)) files.Add(trackerFile);

        if (SampleSet.FolderOf(projectRoot, ampleRoot, block) is { } sampleFolder && !sampleFolder.EndsWith(".ampledrum", StringComparison.OrdinalIgnoreCase))
        {
            Folder(sampleFolder);
            foreach (string extra in SampledInstruments.ExtraKitFolders(block)) Folder(extra);
        }

        string Value(string name) => block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? string.Empty;
        try
        {
            Add(BuiltInRenderers.LyricsFile(projectRoot, block));
            if (block.Type is "import-audio" or "sampler" or "convolution" or "ambience") Add(ImportAudioRenderer.FileOf(projectRoot, block));
            // the song an import-amplet block builds (the files that song reads: P3 of plan/amplet-render-block)
            if (block.Type == "import-amplet" && Value("file") is { Length: > 0 } song)
            {
                Add(EngineFiles.Resolve(projectRoot, song.EndsWith(".amplet", StringComparison.OrdinalIgnoreCase) ? song : song + ".amplet"));
            }
            foreach (string name in Ample.Audio.Voice.SynthFiles.Of(block)) Add(EngineFiles.Resolve(projectRoot, name));
            if (block.Type == "sampler" && block.Sections.Count > 0 && spec is not null && spec.Templates.TryGetValue("sampler", out TemplateSpec? samplerTemplate))
                foreach ((string samplerPath, _) in Ample.Audio.Voice.SamplerFiles.Of(projectRoot, block, samplerTemplate.Sections)) Add(EngineFiles.Resolve(projectRoot, samplerPath));
            // the state that the window of a plugin made, when it is a file of the project and not a blob in the song
            if (block.Type is "plugin-instrument" or "plugin-effect" && PluginBlobs.HexOf(Value("state")) is { } state) Add(EngineFiles.Resolve(projectRoot, AmpleBin.PathOf(state)));
            if (block.Type == "voice-clone") Add(EngineFiles.Resolve(projectRoot, Value("file")));
            if (block.Type == "drum-voice" && Value("file").Length > 0) Add(EngineFiles.Resolve(projectRoot, Value("file")));   // its .ampledrum voices (NT9)
            if (block.Type == "drums" && DrumVoiceFile.IsPath(Value("kit"))) Add(EngineFiles.Resolve(projectRoot, Value("kit")));   // a .ampledrum file as the kit
            if (block.Type == "midi") Add(BuiltInRenderers.MidiFile(projectRoot, block));
            if (block.Type is "gm" or "midi-render" or "midi")
            {
                string reference = block.Type == "midi" ? SoundFontAsset.GeneralMidi : Value("file");
                if (reference.Length > 0) Add(SoundFontAsset.Resolve(projectRoot, ampleRoot, reference));
            }
        }
        catch (AmpleException)
        {
            // A reference that cannot be resolved has nothing to watch; the renderer says why.
        }

        // a module's MIDI performance: the blocks it makes are named after its instance
        if (block.Type == "gm")
        {
            string modules = Path.Combine(EngineFiles.ReadRootOf(projectRoot), "modules");   // a build that reads in place (the VLC player) reads them there
            foreach (UseNode use in doc.Uses.Where(u => block.Name.StartsWith(u.Instance + "/", StringComparison.Ordinal))) Add(Path.Combine(modules, use.Module + ".module"));
        }

        return [.. files];
    }

    /// <summary>A cheap fingerprint of the files: name, size and time of last change (the content hash is the engine's business, this is for noticing).</summary>
    public static string Stamp(IEnumerable<string> files) => string.Join('\n', files.Select(f =>
    {
        FileInfo info = new(f);
        return $"{f}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
    }));
}
