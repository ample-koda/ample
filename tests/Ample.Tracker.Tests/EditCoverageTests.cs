using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ample.Tracker.Tests;

/// <summary>Everything that a module holds can be changed by an operation, or stands here with the reason why not.</summary>
public sealed class EditCoverageTests
{
    // Type.Field = the operation that changes it; a reason starts with "no: ".
    private static readonly string[] Fields =
    [
        "TrackerModule: Title=song-set Artist=song-set Message=message-set Profile=profile-set Channels=channel-add Samples=sample-add Instruments=instrument-add Patterns=pattern-add",
        "TrackerModule: Sequences=sequence-add Tunings=tuning-add Plugins=plugin-set Macros=macro-set",
        "TrackerChannel: Name=channel-set Pan=channel-set Volume=channel-set Surround=channel-set Muted=channel-set Plugin=channel-set Color=channel-set",
        "TrackerSample: Name=sample-set FileName=sample-set Encoding=to-8-bit Channels=to-stereo Frames=crop Data=draw C5Rate=sample-set RelativeNote=sample-set Finetune=sample-set",
        "TrackerSample: Volume=sample-set GlobalVolume=sample-set Pan=sample-set Loop=loop-set Sustain=loop-set Vibrato=sample-set Cues=cues-set Opl=opl-set",
        "TrackerSample: Source=sample-set TextPath=sample-replace",
        "TrackerInstrument: Name=instrument-set FileName=instrument-set Map=map-set Fadeout=instrument-set GlobalVolume=instrument-set Pan=instrument-set PitchPanSeparation=instrument-set",
        "TrackerInstrument: PitchPanCenter=instrument-set VolumeEnvelope=envelope-set PanEnvelope=envelope-set PitchEnvelope=envelope-set Nna=instrument-set Dct=instrument-set Dca=instrument-set",
        "TrackerInstrument: Cutoff=instrument-set Resonance=instrument-set Filter=instrument-set RandomVolume=instrument-set RandomPan=instrument-set RandomCutoff=instrument-set",
        "TrackerInstrument: RandomResonance=instrument-set Plugin=instrument-set MidiChannel=instrument-set MidiProgram=instrument-set MidiBank=instrument-set PitchWheelDepth=instrument-set",
        "TrackerInstrument: VelocityStyle=instrument-set VolumeStyle=instrument-set VolumeRamp=instrument-set Resampling=instrument-set Tuning=instrument-tuning",
        "TrackerInstrument: LockTempo=instrument-set XmTypeByte=instrument-set",
        "TrackerEnvelope: Points=envelope-point On=envelope-set Carry=envelope-set IsFilter=envelope-set Loop=envelope-set Sustain=envelope-set ReleaseNode=envelope-set",
        "TrackerPattern: Rows=pattern-resize Channels=channel-add Cells=set Name=pattern-set Color=pattern-set RowsPerBeat=pattern-set RowsPerMeasure=pattern-set Swing=pattern-set Exists=pattern-add",
        "TrackerSequence: Name=sequence-set Orders=order-set Restart=sequence-set Tempo=sequence-set Speed=sequence-set",
        "TrackerTuning: Name=tuning-set Ratios=tuning-set GroupSize=tuning-set GroupRatio=tuning-set FirstNote=tuning-set FineSteps=tuning-set Kind=tuning-add",
        "TrackerPlugin: Slot=plugin-move Magic=plugin-set Id=plugin-set Name=plugin-set Library=plugin-set Routing=plugin-set MixMode=plugin-set Gain=plugin-set Output=plugin-set DryWet=plugin-set",
        "TrackerPlugin: Program=plugin-set Data=plugin-state",
        "TrackerProfile: Name=profile-set Format=convert-format Quirks=quirk-set Pitch=song-set Tempo=song-set RowsPerBeat=song-set RowsPerMeasure=song-set Swing=song-set",
        "TrackerProfile: Mix=song-set GlobalVolume=song-set",
        "TrackerProfile: SamplePreAmp=song-set SynthPreAmp=song-set PanSeparation=song-set PitchWheelDepth=song-set Stereo=song-set AmigaLimits=song-set FastVolumeSlides=song-set OldEffects=song-set",
        "TrackerProfile: CompatibleGxx=song-set ExtendedFilterRange=song-set VBlank=song-set InstrumentMode=song-set PlayZeroVolume=song-set Resampling=song-set Ramp=song-set",
        "TrackerCell: Note=set Instrument=set VolumeCommand=set Volume=set Effect=set Param=set",
        "TrackerMidiMacros: Global=macro-set Parametered=macro-set Fixed=macro-set",
    ];

    // What no operation changes, each with its reason: it can be written in the text.
    private static readonly Dictionary<string, string> Without = new()
    {
        ["TrackerModule.MadeWith"] = "says which program made the file",
        ["TrackerModule.SavedWith"] = "says which program saved the file last",
        ["TrackerModule.Provenance"] = "says which file the module comes from",
        ["TrackerModule.RawPeriods"] = "comes from a file and goes along with the cells",
        ["TrackerModule.MidiMappings"] = "bytes of OpenMPT that are kept; plugin-move changes their slots",
        ["TrackerModule.EditHistory"] = "comes from a file",
        ["TrackerModule.Extras"] = "chunks of a file that nobody knows",
        ["TrackerModule.Original"] = "the file as it was",
        ["TrackerChannel.S3mType"] = "comes from a file; convert-format gives it",
        ["TrackerSample.ExternalPath"] = "a path of somebody else's computer",
        ["TrackerSample.Missing"] = "follows from the files",
        ["TrackerSample.Sha256"] = "follows from the sound",
        ["TrackerTuning.NoteNames"] = "names of steps come from a file",
        ["TrackerPlugin.Reserved"] = "bytes of a file that nobody knows",
    };

    [Fact]
    [Trait("Matrix", "KE-04")]
    public void Every_field_of_a_module_has_an_operation_or_a_reason()
    {
        HashSet<string> ops = [.. typeof(TrackerEditCommand).GetCustomAttributes<JsonDerivedTypeAttribute>().Select(a => (string)a.TypeDiscriminator!)];
        Dictionary<string, string> told = [];
        foreach (string line in Fields)
        {
            string[] parts = line.Split(": ");
            foreach (string pair in parts[1].Split(' ')) told.Add($"{parts[0]}.{pair.Split('=')[0]}", pair.Split('=')[1]);
        }

        List<string> open = [];
        foreach (string type in told.Keys.Select(k => k.Split('.')[0]).Distinct().ToArray())
        {
            Type of = typeof(TrackerModule).Assembly.GetType("Ample.Tracker." + type, true)!;
            foreach (PropertyInfo p in of.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.SetMethod is not null))
            {
                string name = $"{type}.{p.Name}";
                if (!told.Remove(name) && !Without.ContainsKey(name)) open.Add(name);
            }
        }

        Assert.Empty(open);
        Assert.Empty(told.Keys);
        Assert.All(Fields.SelectMany(l => l.Split(": ")[1].Split(' ')).Select(p => p.Split('=')[1]), o => Assert.Contains(o, ops));
    }

    [Fact]
    [Trait("Matrix", "KE-04")]
    public void Every_named_value_of_an_instrument_a_sample_and_the_song_can_be_set()
    {
        string text = Corpus.Json("edits.json").GetProperty("texts").Str("it");
        foreach (string field in Editing.InstrumentEdits.Fields) AssertTakes(text, new TrackerEditCommand.InstrumentSet(1, field, ""), field);
        foreach (string field in Editing.SampleEdits.Fields) AssertTakes(text, new TrackerEditCommand.SampleSet(1, field, ""), field);
        foreach (string key in Text.TextWords.SongKeys.Concat(Text.TextWords.Flags)) AssertTakes(text, new TrackerEditCommand.SongSet(key, ""), key);
    }

    // Without a value a field goes back to its usual one: that has to be possible for each.
    private static void AssertTakes(string text, TrackerEditCommand command, string field)
    {
        JsonElement files = Corpus.Json("edits.json").GetProperty("files");
        TrackerEditResult r = TrackerEdit.Apply(text, command, p => new TrackerSampleBytes(Convert.FromBase64String(files.Str(p)), ""));
        bool refused = field == "highlight";
        Assert.True(refused == r.Issues.Any(i => i.Severity == TrackerSeverity.Error), $"{field}: {string.Join(' ', r.Issues.Select(i => i.Message))}");
    }
}
