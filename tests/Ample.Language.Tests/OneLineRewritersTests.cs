using System.Reflection;
using System.Text.RegularExpressions;
using Ample.Testing;

namespace Ample.Language.Tests;

/// <summary>
/// Every public function of the language that takes a song and gives text back, with how it is known to be right for a block that stands on one line. The list is made from the
/// code (reflection), so a new function is red until it has its row. "Open" says honestly that nobody tried it yet: that number only goes down.
/// </summary>
public sealed class OneLineRewritersTests
{
    /// <summary>How a function is known to be right for a block on one line.</summary>
    internal enum How
    {
        /// <summary>A rule of the song edits names it, and <see cref="OneLineRulesTests"/> runs the shared cases of that rule on songs on one line (the note: the rule types).</summary>
        Cases,

        /// <summary>It writes the song over several lines itself before it works (checked here in its source).</summary>
        Spreads,

        /// <summary>A test of its own tries it on a block on one line (the note: the test class).</summary>
        Own,

        /// <summary>It does not edit the lines of a block of a song (the note: why).</summary>
        No,

        /// <summary>Not tried on a block on one line (the note: what is missing).</summary>
        Open,
    }

    internal sealed record Row(How How, string Note);

    /// <summary>The number of rows that are open. It goes down with every function that is tried; it never goes up.</summary>
    private const int Open = 120;

    private static readonly Dictionary<string, Row> Table = new(StringComparer.Ordinal)
    {
        ["AmpleMigration.CheckFix"] = new(How.Open, "not tried on a block on one line"),
        ["AmpleMigration.ConvertPreRelease"] = new(How.Open, "not tried on a block on one line"),
        ["AmpleMigration.RenamePorts"] = new(How.Open, "not tried on a block on one line"),
        ["AmpleMigration.RenameReserved"] = new(How.Open, "not tried on a block on one line"),
        ["AmpleMigration.Stamp"] = new(How.No, "writes the composition line only"),
        ["AmpleMigration.WriteStatements"] = new(How.Open, "not tried on a block on one line"),
        ["AmpleMigration.WriteSteps"] = new(How.Own, "OneLineWholeSongTests: refuses a block on one line out loud; the plan of a migration spreads the song first"),
        ["AmpleVersions.WritingNote"] = new(How.No, "reads a song and gives a note, writes no song"),
        ["AudioCopies.Back"] = new(How.Open, "not tried on a block on one line"),
        ["AudioCopies.Problem"] = new(How.No, "string? Problem(AmpleDocument, string block): reads the parsed song and gives a message, writes nothing"),
        ["AudioCopies.Replace"] = new(How.Open, "not tried on a block on one line"),
        ["AudioCopies.SourceOf"] = new(How.No, "string? SourceOf(AmpleDocument, string audio): reads the parsed song and gives the name of a block, writes nothing"),
        ["BlockCopy.Copied"] = new(How.Own, "OneLineEditsTests"),
        ["BlockCopy.Copy"] = new(How.Own, "OneLineEditsTests"),
        ["BlockCopy.DeleteAndDisconnect"] = new(How.Open, "not tried on a block on one line"),
        ["BlockForms.To"] = new(How.Own, "BlockFormsOneLineTests"),
        ["BlockPaste.Plan"] = new(How.Spreads, ""),
        ["BlockPasteOutside.Read"] = new(How.Open, "not tried on a block on one line"),
        ["BlockSettings.Write"] = new(How.Spreads, ""),
        ["ChainEdits.Add"] = new(How.Cases, "chain.add"),
        ["ChainEdits.Append"] = new(How.Cases, "chain.append"),
        ["ChainEdits.Enable"] = new(How.Cases, "chain.enable"),
        ["ChainEdits.Move"] = new(How.Cases, "chain.move"),
        ["ChainEdits.Remove"] = new(How.Cases, "chain.remove"),
        ["ClipControlSyntax.ParseCc"] = new(How.No, "takes a value, an expression, a line or a file of its own, not a song with blocks"),
        ["ClipControlSyntax.Plain"] = new(How.No, "takes a value, an expression, a line or a file of its own, not a song with blocks"),
        ["ClipEdits.Add"] = new(How.Cases, "clip.add"),
        ["ClipEdits.CopyBlock"] = new(How.Cases, "clip.copy-block"),
        ["ClipEdits.Paste"] = new(How.Cases, "clip.paste"),
        ["ClipEdits.Place"] = new(How.Cases, "clip.place"),
        ["ClipEdits.ToLine"] = new(How.Cases, "clip.to-line"),
        ["ClipJoin.Join"] = new(How.Open, "not tried on a block on one line"),
        ["ClipRepeats.Arrange"] = new(How.Cases, "clip.arrange"),
        ["ClipRepeats.Layout"] = new(How.Cases, "clip.layout"),
        ["ClipRepeats.Rearrange"] = new(How.Cases, "clip.arrange"),
        ["ClipRepeats.Repeat"] = new(How.Cases, "clip.repeat"),
        ["ClipRepeats.RestartFile"] = new(How.Open, "not tried on a block on one line"),
        ["ClipRepeats.Unique"] = new(How.Cases, "clip.unique"),
        ["ClipShorthand.BarLinesAsRests"] = new(How.No, "takes a value, an expression, a line or a file of its own, not a song with blocks"),
        ["ClipWindow.Seen"] = new(How.No, "takes the notes of a clip and gives notes, reads no lines of a song"),
        ["Comments.BlankBlocks"] = new(How.No, "blanks block comments in place; lines and columns stay"),
        ["Comments.WithoutTrailing"] = new(How.No, "takes a value, an expression, a line or a file of its own, not a song with blocks"),
        ["ComponentEdits.NewVersion"] = new(How.Open, "not tried on a block on one line"),
        ["ComponentEdits.Seal"] = new(How.Open, "not tried on a block on one line"),
        ["ComponentEdits.Unseal"] = new(How.Open, "not tried on a block on one line"),
        ["ComponentEmbedding.Detach"] = new(How.Open, "not tried on a block on one line"),
        ["ComponentEmbedding.Embed"] = new(How.Open, "not tried on a block on one line"),
        ["ComponentEmbedding.UseTemplate"] = new(How.Open, "not tried on a block on one line"),
        ["CurveEdits.Set"] = new(How.Cases, "auto.set"),
        ["CurveEdits.TextOf"] = new(How.Open, "not tried on a block on one line"),
        ["CurveUnits.Foreign"] = new(How.No, "takes a value, an expression, a line or a file of its own, not a song with blocks"),
        ["CurveUnits.Number"] = new(How.No, "takes a value, an expression, a line or a file of its own, not a song with blocks"),
        ["DiagnosticKinds.BlockOf"] = new(How.No, "reads the parsed song and gives the name of a block, writes nothing"),
        ["DrumChoke.SelfError"] = new(How.No, "takes a value, an expression, a line or a file of its own, not a song with blocks"),
        ["DrumVoiceFile.Embed"] = new(How.Open, "not tried on a block on one line"),
        ["DrumVoiceFile.Extract"] = new(How.Open, "not tried on a block on one line"),
        ["Edits.AddBlock"] = new(How.Own, "OneLineEditsTests"),
        ["Edits.AddFlag"] = new(How.Spreads, ""),
        ["Edits.Apply"] = new(How.No, "applies text edits that the caller made"),
        ["Edits.BakeCallSite"] = new(How.Spreads, ""),
        ["Edits.BakeDynamicHelpers"] = new(How.Spreads, ""),
        ["Edits.BypassEffect"] = new(How.Own, "OneLineEffectTests"),
        ["Edits.ClearParts"] = new(How.Spreads, ""),
        ["Edits.Connect"] = new(How.Spreads, ""),
        ["Edits.CopyBlock"] = new(How.Own, "OneLineEditsTests"),
        ["Edits.Disconnect"] = new(How.Spreads, ""),
        ["Edits.InsertBlocks"] = new(How.Own, "OneLineEditsTests"),
        ["Edits.InsertEffectAfter"] = new(How.Own, "OneLineEffectTests"),
        ["Edits.OnLines"] = new(How.No, "is the spread itself"),
        ["Edits.RemoveBlock"] = new(How.Own, "OneLineEditsTests"),
        ["Edits.RemoveFlag"] = new(How.Spreads, ""),
        ["Edits.RemoveParameter"] = new(How.Spreads, ""),
        ["Edits.RemoveSetting"] = new(How.Own, "OneLineEditsTests"),
        ["Edits.RenameBlock"] = new(How.Spreads, ""),
        ["Edits.RenameHelper"] = new(How.Own, "OneLineEditsTests"),
        ["Edits.ReplaceText"] = new(How.No, "replaces the whole text"),
        ["Edits.SetConnectionDisabled"] = new(How.Spreads, ""),
        ["Edits.SetFreeze"] = new(How.Spreads, ""),
        ["Edits.SetLayout"] = new(How.Own, "OneLineEditsTests"),
        ["Edits.SetLayouts"] = new(How.Own, "OneLineEditsTests"),
        ["Edits.SetParameter"] = new(How.Spreads, ""),
        ["Edits.SetParametersAtOnce"] = new(How.Own, "OneLineEditsTests"),
        ["Edits.SetParts"] = new(How.Spreads, ""),
        ["Edits.SetPropertyValue"] = new(How.Spreads, ""),
        ["Edits.SetSetting"] = new(How.Own, "OneLineEditsTests"),
        ["Edits.WithParameters"] = new(How.Own, "OneLineEditsTests"),
        ["EmbeddedSequence.AddClip"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["EmbeddedSequence.Embed"] = new(How.Cases, "kept.embed"),
        ["EmbeddedSequence.Extract"] = new(How.Cases, "kept.extract"),
        ["EmbeddedSequence.NewRack"] = new(How.Cases, "kept.new-rack"),
        ["EmbeddedSequence.Read"] = new(How.Open, "not tried on a block on one line"),
        ["EmbeddedSequence.RemoveClip"] = new(How.Cases, "kept.clip-remove"),
        ["EmbeddedSequence.SetClip"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["EmbeddedSequence.Write"] = new(How.Cases, "kept.write"),
        ["EmbeddedText.Replace"] = new(How.Open, "not tried on a block on one line"),
        ["FailMigration.Rewrite"] = new(How.Open, "not tried on a block on one line"),
        ["FileReferences.Rewrite"] = new(How.Open, "not tried on a block on one line"),
        ["Formatter.Format"] = new(How.Own, "OneLineWholeSongTests: every block, setting and cable stays"),
        ["Formatter.FormatTracker"] = new(How.No, "takes a value, an expression, a line or a file of its own, not a song with blocks"),
        ["KeyEdits.Candidates"] = new(How.Open, "not tried on a block on one line"),
        ["KeyEdits.Current"] = new(How.No, "reads the parsed song and gives the key of a block, writes nothing"),
        ["KeyEdits.Set"] = new(How.Cases, "key.set"),
        ["Layers.Add"] = new(How.Open, "not tried on a block on one line"),
        ["LineActions.Apply"] = new(How.Open, "not tried on a block on one line"),
        ["LineEdits.Add"] = new(How.Cases, "line.add"),
        ["LineEdits.AddEffect"] = new(How.Cases, "line.add-effect"),
        ["LineEdits.MoveEffect"] = new(How.Cases, "line.move-effect"),
        ["LineEdits.Remove"] = new(How.Cases, "line.remove"),
        ["LineEdits.RemoveEffect"] = new(How.Cases, "line.remove-effect"),
        ["LineEdits.Route"] = new(How.Cases, "line.route"),
        ["LineEdits.Send"] = new(How.Cases, "line.send"),
        ["MixChannels.FirstOfCurve"] = new(How.No, "takes a value, an expression, a line or a file of its own, not a song with blocks"),
        ["MixerLane.End"] = new(How.Open, "not tried on a block on one line"),
        ["NoteBake.Bake"] = new(How.Spreads, ""),
        ["NoteBake.CopySeeds"] = new(How.Spreads, ""),
        ["NoteBake.Detach"] = new(How.Spreads, ""),
        ["NoteBake.DuplicateClip"] = new(How.Spreads, ""),
        ["NoteBake.Made"] = new(How.Open, "not tried on a block on one line"),
        ["NoteBake.OriginsOf"] = new(How.Open, "not tried on a block on one line"),
        ["NoteBake.PickSeeds"] = new(How.Own, "NoteBakeOneLineTests"),
        ["NoteBake.Provenance"] = new(How.Open, "not tried on a block on one line"),
        ["NoteBake.SetEditable"] = new(How.Spreads, ""),
        ["NoteCurves.Scale"] = new(How.No, "takes a value, an expression, a line or a file of its own, not a song with blocks"),
        ["NotePipeline.BakeSitesIn"] = new(How.No, "takes the expression of one value (the notes of a clip), gives the places in it that read the clock"),
        ["NotePipeline.Editables"] = new(How.No, "takes the expression of one value, gives where its editable pieces stand"),
        ["NotePipeline.SpanClass"] = new(How.No, "takes a value, an expression, a line or a file of its own, not a song with blocks"),
        ["NotePipeline.StripComments"] = new(How.No, "takes a value, an expression, a line or a file of its own, not a song with blocks"),
        ["NotePipeline.WithStepArgument"] = new(How.No, "takes a value, an expression, a line or a file of its own, not a song with blocks"),
        ["ObsRedactor.Cut"] = new(How.No, "takes a value, an expression, a line or a file of its own, not a song with blocks"),
        ["PadSoundEdits.Remove"] = new(How.Cases, "pad.sound.remove"),
        ["PadSoundEdits.Set"] = new(How.Cases, "pad.sound"),
        ["PluginBlobs.HexOf"] = new(How.No, "takes a value, an expression, a line or a file of its own, not a song with blocks"),
        ["PluginBlobs.Prune"] = new(How.Open, "not tried on a block on one line"),
        ["PluginBlobs.Put"] = new(How.Open, "not tried on a block on one line"),
        ["PluginBlobs.Ranges"] = new(How.Open, "not tried on a block on one line"),
        ["PluginBlobs.Remove"] = new(How.Open, "not tried on a block on one line"),
        ["PluginUi.KindOf"] = new(How.No, "takes a value, an expression, a line or a file of its own, not a song with blocks"),
        ["PluginUi.WithSongLine"] = new(How.Open, "not tried on a block on one line"),
        ["Queries.HoverAt"] = new(How.No, "string? HoverAt(AmpleDocument, SpecData, int line, int col, hints): reads the parsed song and gives the text of a hover, writes nothing"),
        ["Queries.SignatureAt"] = new(How.No, "takes a value, an expression, a line or a file of its own, not a song with blocks"),
        ["RouteEdits.AddBlock"] = new(How.Cases, "block.add"),
        ["RouteEdits.Auto"] = new(How.Cases, "route.auto"),
        ["RouteEdits.Input"] = new(How.Cases, "route.input"),
        ["RouteEdits.Track"] = new(How.Cases, "route.track"),
        ["RouteEdits.TrackOf"] = new(How.Open, "not tried on a block on one line"),
        ["SendEdits.Level"] = new(How.Cases, "send.level"),
        ["SendEdits.LevelText"] = new(How.No, "reads the parsed song and gives the level of a send as text, writes nothing"),
        ["SendEdits.Of"] = new(How.Open, "not tried on a block on one line"),
        ["SequenceEdits.AddChannel"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.AddClip"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.AddMarker"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.AddPattern"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.AddSection"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.AddVariation"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.CopyChannel"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.DeletePattern"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.DuplicatePattern"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.FillRow"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.FlattenVariations"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.IsolatePattern"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.MoveChannel"] = new(How.Open, "not tried on a block on one line"),
        ["SequenceEdits.MovePattern"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.PaintRow"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.PutBack"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.RemoveChannel"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.RemoveClip"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.RemoveMarker"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.RemoveSection"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.RenameChannel"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.RenamePattern"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.SetChannel"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.SetLoop"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.SetPattern"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.SetRow"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.SetStrengths"] = new(How.Open, "not tried on a block on one line"),
        ["SequenceEdits.SoundClip"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.Tidy"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.ToggleStep"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.UpdateClip"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.UpdateMarker"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceEdits.UpdateSection"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceLanes.Renamed"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceLanes.Toggle"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceLanes.Without"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["SequenceSplit.Gather"] = new(How.Open, "not tried on a block on one line"),
        ["SequenceSplit.Split"] = new(How.Open, "not tried on a block on one line"),
        ["SongEditResult.From"] = new(How.No, "wraps a result of another kind"),
        ["SongEditResult.Of"] = new(How.No, "wraps a text in a result"),
        ["SongEdits.Run"] = new(How.Spreads, ""),
        ["SongEdits.RunAll"] = new(How.No, "is the door: every edit of the list goes through Run, which spreads"),
        ["SongLineEnds.Keep"] = new(How.Cases, "template.fill"),
        ["SongLineEnds.Plain"] = new(How.No, "changes line ends only"),
        ["SongTempoEdits.Set"] = new(How.Cases, "song.tempo"),
        ["SpreadText.Around"] = new(How.No, "is the spread itself"),
        ["SynthSectionEdits.Make"] = new(How.Cases, "synth.sections"),
        ["SynthUpgrade.Upgrade"] = new(How.Own, "SynthUpgradeTests (Ample.Engine.Tests)"),
        ["TakeHome.Connect"] = new(How.Cases, "take.connect"),
        ["TakeHome.EndName"] = new(How.No, "reads the parsed song and gives a name, writes nothing"),
        ["TakeHome.Feed"] = new(How.Open, "not tried on a block on one line"),
        ["TakeHome.PlanOf"] = new(How.Open, "not tried on a block on one line"),
        ["TakeHome.WithMaster"] = new(How.Open, "not tried on a block on one line"),
        ["TemplateEdits.Append"] = new(How.Cases, "template.append"),
        ["TemplateEdits.Blocks"] = new(How.Open, "not tried on a block on one line"),
        ["TemplateEdits.Extract"] = new(How.Spreads, ""),
        ["TemplateEdits.Fill"] = new(How.No, "fills the {{names}} of a template text and does not look at lines (OneLineRulesTests compares its text without the layout)"),
        ["TemplateEdits.Insert"] = new(How.Cases, "template.insert"),
        ["TemplateEdits.LeftOut"] = new(How.Open, "not tried on a block on one line"),
        ["TemplateEdits.Listen"] = new(How.Open, "not tried on a block on one line"),
        ["TemplateEdits.MakeSettings"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["TemplateEdits.Switches"] = new(How.Spreads, ""),
        ["TemplateEdits.Values"] = new(How.Spreads, ""),
        ["TimelineEdits.Add"] = new(How.No, "writes the composition line, or by lines inside a timeline block, which cannot stand on one line (AMP1100; OneLineEditsTests holds that)"),
        ["TimelineEdits.All"] = new(How.No, "writes the composition line, or by lines inside a timeline block, which cannot stand on one line (AMP1100; OneLineEditsTests holds that)"),
        ["TimelineEdits.Change"] = new(How.No, "writes the composition line, or by lines inside a timeline block, which cannot stand on one line (AMP1100; OneLineEditsTests holds that)"),
        ["TimelineEdits.MeterAt"] = new(How.Own, "OneLineEditsTests"),
        ["TimelineEdits.Remove"] = new(How.No, "writes the composition line, or by lines inside a timeline block, which cannot stand on one line (AMP1100; OneLineEditsTests holds that)"),
        ["TimelineEdits.Set"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["TimelineEdits.TempoAt"] = new(How.Own, "OneLineEditsTests"),
        ["TrackerFill.Renumber"] = new(How.No, "takes a value, an expression, a line or a file of its own, not a song with blocks"),
        ["TrackerLanguage.HoverAt"] = new(How.No, "reads the parsed song and gives the text of a hover, writes nothing"),
        ["TrackerLanguage.HoverInFile"] = new(How.No, "takes a value, an expression, a line or a file of its own, not a song with blocks"),
        ["TrackerLanguage.NameAt"] = new(How.Open, "not tried on a block on one line"),
        ["TrackerLanguage.NameInFile"] = new(How.No, "takes a value, an expression, a line or a file of its own, not a song with blocks"),
        ["TrackerLanguage.RenameInSong"] = new(How.Open, "not tried on a block on one line"),
        ["ValueHover.InstrumentOf"] = new(How.Open, "not tried on a block on one line"),
        ["VariantsBlockRemoval.RemoveVariantsBlocks"] = new(How.Open, "not tried on a block on one line"),
        ["ViewEdits.Adopt"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["ViewEdits.ClipTrack"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["ViewEdits.ClipTracks"] = new(How.Open, "not tried on a block on one line"),
        ["ViewEdits.CollapsePorts"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["ViewEdits.Expand"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["ViewEdits.ExposeInput"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["ViewEdits.ExposeOutput"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["ViewEdits.Group"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["ViewEdits.LineName"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["ViewEdits.LineOrder"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["ViewEdits.MarkerAdd"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["ViewEdits.MarkerChange"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["ViewEdits.MarkerRemove"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["ViewEdits.Pin"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["ViewEdits.Place"] = new(How.Open, "not tried on a block on one line"),
        ["ViewEdits.PlayOutput"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["ViewEdits.PortName"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["ViewEdits.Regroup"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["ViewEdits.RenameGroup"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["ViewEdits.SectionAdd"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["ViewEdits.SectionChange"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["ViewEdits.SectionRemove"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["ViewEdits.Size"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["ViewEdits.TrackName"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["ViewEdits.TrackNames"] = new(How.Open, "not tried on a block on one line"),
        ["ViewEdits.Ungroup"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["ViewEdits.VoiceColour"] = new(How.Open, "no shared case of its rule has a block that can stand on one line"),
        ["ViewEdits.WithOlderGroups"] = new(How.Open, "not tried on a block on one line"),
        ["ViewEdits.WithoutBlock"] = new(How.Open, "not tried on a block on one line"),
        ["ViewLines.WithoutViewText"] = new(How.Open, "not tried on a block on one line"),
    };

    private static readonly string[] SongNames = ["text", "songText", "song", "source"];

    private static bool GivesText(Type type)
    {
        string name = type.ToString();
        return type == typeof(string) || name.Contains("EditResult", StringComparison.Ordinal) || name.Contains("BakeOutcome", StringComparison.Ordinal)
            || name.Contains("BlockPastePlan", StringComparison.Ordinal) || name.Contains("SynthUpgrade", StringComparison.Ordinal)
            || (name.Contains("ValueTuple", StringComparison.Ordinal) && name.Contains("System.String", StringComparison.Ordinal));
    }

    private static SortedSet<string> Rewriters()
    {
        SortedSet<string> all = new(StringComparer.Ordinal);
        foreach (Type type in typeof(Parser).Assembly.GetExportedTypes())
        {
            foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                ParameterInfo[] p = method.GetParameters();
                if (p.Length == 0 || !GivesText(method.ReturnType)) continue;
                bool song = p[0].ParameterType == typeof(AmpleDocument) || (p[0].ParameterType == typeof(string) && SongNames.Contains(p[0].Name));
                if (song) all.Add($"{type.Name}.{method.Name}");
            }
        }

        return all;
    }

    [Fact]
    public void Every_public_function_that_takes_a_song_and_gives_text_back_has_its_row()
    {
        SortedSet<string> found = Rewriters();
        Assert.True(found.Count > 200, $"{found.Count} functions found: the search no longer finds them");
        string[] missing = [.. found.Except(Table.Keys)], gone = [.. Table.Keys.Except(found)];
        Assert.True(
            missing.Length == 0,
            "A new public function takes a song and gives text back. Try it on a block on one line (a song as `synth s { gain -3 dB; from a.notes -> notes }`), "
            + "let it start with SpreadText.Around when it works with the lines of a block, and give it a row here: " + string.Join(", ", missing));
        Assert.True(gone.Length == 0, "These rows name a function that is gone: " + string.Join(", ", gone));
    }

    [Fact]
    public void The_number_of_functions_that_nobody_tried_on_one_line_only_goes_down()
    {
        int open = Table.Values.Count(r => r.How == How.Open);
        Assert.True(open == Open, $"{open} rows are open and the number in this file is {Open}: when a function was tried, lower the number with it; a new open row is not the way in.");
        Assert.All(Table.Values, r => Assert.True(r.How is How.Spreads || r.Note.Length > 0, "a row says why"));
    }

    [Fact]
    public void A_function_that_is_said_to_spread_does_so_in_its_source()
    {
        string folder = Path.Combine(RepoRoot.Folder, "src", "Ample.Language");
        string built = $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}";
        string[] sources = [.. Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(built, StringComparison.Ordinal)).Select(File.ReadAllText)];
        List<string> wrong = [];
        foreach ((string name, Row _) in Table.Where(r => r.Value.How == How.Spreads))
        {
            string[] parts = name.Split('.');
            Regex head = new(@"\n    public static [^\n]*\b" + Regex.Escape(parts[1]) + @"\((?:this )?(?:string|AmpleDocument)[^\n]*");
            bool spreads = false;
            foreach (string source in sources.Where(s => Regex.IsMatch(s, @"\b(class|record) " + Regex.Escape(parts[0]) + @"\b")))
            {
                foreach (Match m in head.Matches(source))
                {
                    int end = source.IndexOf("\n    }\n", m.Index + m.Length, StringComparison.Ordinal), one = source.IndexOf(";\n", m.Index, StringComparison.Ordinal);
                    bool block = source.AsSpan(m.Index + m.Length).TrimStart("\r\n").StartsWith("    {");
                    string body = source[m.Index..(block && end > 0 ? end : Math.Max(one, m.Index + m.Length))];
                    spreads |= body.Contains("SpreadText.", StringComparison.Ordinal) || body.Contains("OnLines(", StringComparison.Ordinal) || body.Contains("OverLines(", StringComparison.Ordinal);
                }
            }

            if (!spreads) wrong.Add(name);
        }

        Assert.True(wrong.Count == 0, "These are said to spread the song and do not name SpreadText, OnLines or OverLines: " + string.Join(", ", wrong));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_function_that_is_said_to_be_run_by_the_shared_cases_has_a_case_on_one_line()
    {
        HashSet<string> tried = [.. SongEditVector.All().Where(v => OneLineRulesTests.OnOneLine(v.Text) is not null).Select(v => v.Op.GetProperty("type").GetString()!)];
        string[] wrong = [.. Table.Where(r => r.Value.How == How.Cases && !r.Value.Note.Split(' ').Any(tried.Contains)).Select(r => r.Key)];
        Assert.True(wrong.Length == 0, "No shared case of these has a block that can stand on one line any more: " + string.Join(", ", wrong));
    }
}
