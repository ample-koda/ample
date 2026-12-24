using System.Collections.Immutable;

namespace Ample.Serendipity.Tracker;

/// <summary>One value that a command or a panel asks for.</summary>
/// <param name="Name">The field of the command, or the word of the tracker text.</param>
/// <param name="Title">What the label says.</param>
/// <param name="Kind">int, number, text, lines, choice, bool, note, path, ints, numbers or color; with a question mark it may be left empty. <c>context</c> is taken from the
/// editor: the selection, the row, the instrument.</param>
/// <param name="Min">The lowest number.</param>
/// <param name="Max">The highest number.</param>
/// <param name="Default">What the box starts with.</param>
/// <param name="Choices">The words of a choice, with commas.</param>
public sealed record TrackerField(string Name, string Title, string Kind, double? Min = null, double? Max = null, string Default = "", string Choices = "")
{
    /// <summary>Whether it may be left empty, which leaves the value alone.</summary>
    public bool Optional => Kind.EndsWith('?');

    /// <summary>The kind without its question mark.</summary>
    public string Type => Kind.TrimEnd('?');

    /// <summary>The words of a choice.</summary>
    public string[] Words => Choices.Length == 0 ? [] : Choices.Split(',');
}

/// <summary>A command of the tracker editor in a menu.</summary>
/// <param name="Op">The operation of <c>TrackerEditCommand</c>.</param>
/// <param name="Menu">The menu it stands in.</param>
/// <param name="Title">Its name; three dots ask for something first.</param>
/// <param name="Help">One sentence.</param>
/// <param name="Fields">What it needs.</param>
public sealed record TrackerCommandInfo(string Op, string Menu, string Title, string Help, ImmutableArray<TrackerField> Fields);

/// <summary>The values of a thing in a side panel, and the command that changes one of them.</summary>
/// <param name="Place">song, channel, pattern, sequence, instrument, sample, plugin or tuning.</param>
/// <param name="Op">The operation.</param>
/// <param name="Key">The field of the operation with the number of the thing; empty for the song.</param>
/// <param name="ByWord">Whether the operation takes the word and the value as text (<c>field</c>, <c>value</c>), or has a field per value.</param>
/// <param name="Fields">The values.</param>
public sealed record TrackerPanelInfo(string Place, string Op, string Key, bool ByWord, ImmutableArray<TrackerField> Fields);

/// <summary>Every command and every panel value of the tracker editor, once: the menus, the dialogs and the panels of the Studio are drawn from it. The browser has the same in
/// <c>web/lib/tracker-host/command-table.mjs</c>; <c>spec-tests/tracker-ui/menu.json</c> holds the two together.</summary>
public static class TrackerCommandTable
{
    /// <summary>The commands, in the order of the menus.</summary>
    public static ImmutableArray<TrackerCommandInfo> Commands { get; } =
    [
        new("set", "Cell", "Set a cell", "Writes the note, instrument, volume or effect that you type.", [
            Context("pattern"), Context("row"), Context("channel"), new("note", "Note", "text?"), new("instrument", "Instrument", "text?"),
            new("volume", "Volume", "text?"), new("effect", "Effect", "text?"),
        ]),
        new("set-many", "Cell", "Set many cells", "Writes several cells in one step, as a chord does.", []),
        new("type-note", "Cell", "Type a note", "Writes a note and moves on by the edit step.", [
            Context("pattern"), Context("row"), Context("channel"), new("note", "Note", "note", Default: "C-5"), Context("instrument"),
            new("jump", "Rows down", "int", Min: 0, Max: 64, Default: "1"),
        ]),
        new("clear", "Selection", "Clear", "Empties the selected columns.", [Context("sel")]),
        new("paste", "Selection", "Paste", "Writes the copied cells at the cursor.", [
            Context("pattern"), Context("row"), Context("channel"), new("block", "Cells", "lines"),
            new("mode", "How", "choice", Default: "overwrite", Choices: "overwrite,mix,mix-it,flood,insert"),
            new("fields", "Columns (n i v e p)", "text", Default: "nivep"),
        ]),
        new("transpose", "Selection", "Transpose...", "Moves the notes by semitones, or by the steps of their tuning.", [
            Context("sel"), new("steps", "Semitones", "int", Min: -120, Max: 120, Default: "1"),
        ]),
        new("change-instrument", "Selection", "Change instrument...", "Sets the instrument of the cells that have one, or adds to it.", [
            Context("sel"), new("to", "Instrument (empty: add)", "int?", Min: 1, Max: 255),
            new("delta", "Add", "int", Min: -255, Max: 255, Default: "0"),
        ]),
        new("interpolate", "Selection", "Interpolate...", "Fills a column in even steps between the first and the last selected row.", [
            Context("sel"), new("column", "Column", "choice", Default: "volume", Choices: "note,volume,effect"),
        ]),
        new("amplify", "Selection", "Amplify or fade...", "Scales volumes, evenly or from the first row to the last.", [
            Context("sel"), new("percent", "Percent", "number", Min: 0, Max: 1000, Default: "100"),
            new("fadeIn", "Percent at the first row", "number?", Min: 0, Max: 1000),
            new("fadeOut", "Percent at the last row", "number?", Min: 0, Max: 1000),
            new("shape", "Shape", "choice", Default: "linear", Choices: "linear,exponential"),
            new("keep", "Leave notes without a volume alone", "bool", Default: "false"),
        ]),
        new("randomize", "Selection", "Humanize...", "Adds a random number to a column, the same for the same seed.", [
            Context("sel"), new("column", "Column", "choice", Default: "volume", Choices: "note,instrument,volume,effect"),
            new("amount", "At most", "int", Min: 1, Max: 255, Default: "4"), new("seed", "Seed", "int", Min: 0, Max: 2147483647, Default: "1"),
        ]),
        new("reverse-rows", "Selection", "Reverse", "Turns the selected rows around.", [Context("sel")]),
        new("swap-channels", "Selection", "Swap two channels...", "Swaps two channels in the selected rows.", [
            Context("sel"), new("a", "Channel", "int", Min: 1, Max: 127, Default: "1"),
            new("b", "With channel", "int", Min: 1, Max: 127, Default: "2"),
        ]),
        new("grow", "Selection", "Expand to double length", "Puts an empty row behind every row; the last half is lost.", [Context("sel")]),
        new("shrink", "Selection", "Shrink to half length", "Keeps every second row.", [Context("sel")]),
        new("spread", "Selection", "Spread...", "Puts empty rows behind every row.", [Context("sel"), new("factor", "Times as long", "int", Min: 2, Max: 16, Default: "3")]),
        new("find-replace", "Selection", "Find and replace...", "Changes every cell that matches, in the selection, the pattern or the song.", []),
        new("insert-row", "Rows", "Insert rows", "Pushes the rows from the cursor on down.", [
            Context("pattern"), Context("row"), Context("channels"),
            new("mode", "What happens to the end", "choice", Default: "shift", Choices: "shift,resize"),
            new("count", "Rows", "int", Min: 1, Max: 1024, Default: "1"),
        ]),
        new("delete-row", "Rows", "Delete rows", "Pulls the rows under the cursor up.", [
            Context("pattern"), Context("row"), Context("channels"),
            new("mode", "What happens at the end", "choice", Default: "shift", Choices: "shift,resize"),
            new("count", "Rows", "int", Min: 1, Max: 1024, Default: "1"),
        ]),
        new("rotate", "Rows", "Rotate...", "Turns the selected rows down; what leaves the end comes in at the start.", [
            Context("sel"), new("rows", "Rows down", "int", Min: -1023, Max: 1023, Default: "1"),
        ]),
        new("order-set", "Orders", "Set the pattern...", "Lets an order play another pattern; -1 is skip, -2 is end.", [
            Context("order"), Context("sequence"), new("pattern", "Pattern (-1 skip, -2 end)", "int", Min: -2, Max: 3999, Default: "0"),
        ]),
        new("order-insert", "Orders", "Insert an order...", "Puts an order in; -1 is skip, -2 is end.", [
            Context("order"), Context("sequence"), new("pattern", "Pattern (-1 skip, -2 end)", "int", Min: -2, Max: 3999, Default: "0"),
        ]),
        new("order-delete", "Orders", "Delete orders", "Takes orders out of the list; their patterns stay.", [
            Context("order"), Context("sequence"), new("count", "Orders", "int", Min: 1, Max: 4000, Default: "1"),
        ]),
        new("order-move", "Orders", "Move orders...", "Moves orders to another place in the list.", [
            Context("order"), Context("sequence"), new("to", "New place", "int", Min: 0, Max: 3999, Default: "0"),
            new("count", "Orders", "int", Min: 1, Max: 4000, Default: "1"),
        ]),
        new("order-duplicate", "Orders", "Repeat orders", "Repeats orders behind themselves.", [
            Context("order"), Context("sequence"), new("count", "Orders", "int", Min: 1, Max: 4000, Default: "1"),
        ]),
        new("make-unique", "Orders", "Make unique", "Gives this order its own copy of the pattern.", [Context("order"), Context("sequence")]),
        new("sequence-add", "Orders", "Add a sequence...", "Adds an order list: a subsong.", [
            new("name", "Name", "text"), new("copyOf", "Copy of sequence (-1: empty)", "int", Min: -1, Max: 255, Default: "-1"),
        ]),
        new("sequence-delete", "Orders", "Delete the sequence", "Deletes this order list; its patterns stay.", [Context("sequence")]),
        new("sequence-set", "Orders", "Sequence settings...", "Sets the name, first tempo and speed, and where it starts again.", [
            Context("sequence"), new("name", "Name", "text?"), new("restart", "Restart order (-1: none)", "int?", Min: -1, Max: 3999),
            new("tempo", "Tempo", "number?", Min: 1, Max: 1000), new("speed", "Speed", "int?", Min: 1, Max: 255),
        ]),
        new("pattern-add", "Pattern", "Add a pattern...", "Adds an empty pattern.", [
            new("rows", "Rows", "int", Min: 1, Max: 1024, Default: "64"), new("name", "Name", "text"),
            new("at", "Number (empty: behind the last)", "int?", Min: 0, Max: 3999),
        ]),
        new("pattern-delete", "Pattern", "Delete the pattern", "Deletes this pattern; its number stays free.", [Context("pattern")]),
        new("pattern-duplicate", "Pattern", "Duplicate the pattern", "Adds a copy behind the last pattern.", [Context("pattern")]),
        new("pattern-split", "Pattern", "Split here", "Cuts the pattern in two at the cursor; every order of it is followed by the new one.", [Context("pattern"), Context("row")]),
        new("pattern-join", "Pattern", "Join with...", "Puts another pattern under this one.", [Context("pattern"), new("with", "Pattern", "int", Min: 0, Max: 3999, Default: "1")]),
        new("pattern-resize", "Pattern", "Change the length...", "Sets the number of rows. It asks first when notes would be lost.", [
            Context("pattern"), new("rows", "Rows", "int", Min: 1, Max: 1024, Default: "64"),
            new("where", "Where", "choice", Default: "end", Choices: "end,start"),
        ]),
        new("pattern-set", "Pattern", "Pattern settings...", "Sets the name, colour, rows per beat and measure, and swing.", [
            Context("pattern"), new("name", "Name", "text?"), new("color", "Colour", "color?"),
            new("rowsPerBeat", "Rows per beat (0: the song's)", "int?", Min: 0, Max: 1024),
            new("rowsPerMeasure", "Rows per measure (0: the song's)", "int?", Min: 0, Max: 1024),
            new("swing", "Swing, a weight per row", "numbers?", Min: 1, Max: 100000000),
        ]),
        new("patterns-renumber", "Pattern", "Renumber", "Numbers the patterns in the order in which the song first plays them.", []),
        new("patterns-remove-unused", "Pattern", "Remove unused patterns", "Deletes the patterns that no order names, and numbers the rest again.", []),
        new("channel-add", "Channel", "Add a channel...", "Adds a channel.", [new("at", "Number (empty: behind the last)", "int?", Min: 1, Max: 127), new("name", "Name", "text")]),
        new("channel-delete", "Channel", "Delete the channel", "Deletes the channel and its cells.", [Context("channel")]),
        new("channel-move", "Channel", "Move the channel...", "Moves the channel; the lists of the block follow.", [
            Context("channel"), new("to", "New number", "int", Min: 1, Max: 127, Default: "1"),
        ]),
        new("channel-duplicate", "Channel", "Duplicate the channel", "Adds a copy right behind it.", [Context("channel")]),
        new("channel-set", "Channel", "Channel settings...", "Sets the name, volume, pan, plugin and colour of the channel.", [
            Context("channel"), new("name", "Name", "text?"), new("pan", "Pan (128 is the middle)", "int?", Min: 0, Max: 256),
            new("volume", "Volume", "int?", Min: 0, Max: 64), new("surround", "Surround", "bool?"), new("muted", "Muted", "bool?"),
            new("plugin", "Plugin slot (0: none)", "int?", Min: 0, Max: 250), new("color", "Colour", "color?"),
        ]),
        new("instrument-add", "Instrument", "Add an instrument...", "Adds an instrument that plays one sample on every key.", [
            new("name", "Name", "text"), new("sample", "Sample (0: none)", "int", Min: 0, Max: 3999, Default: "0"),
            new("at", "Number (empty: behind the last)", "int?", Min: 1, Max: 255),
        ]),
        new("instrument-delete", "Instrument", "Delete the instrument...", "Empties the instrument.", [
            Context("instrument"), new("withSamples", "Also the samples that only it uses", "bool", Default: "false"),
        ]),
        new("instrument-duplicate", "Instrument", "Duplicate the instrument", "Adds a copy behind the last instrument.", [Context("instrument")]),
        new("instrument-move", "Instrument", "Swap with number...", "Swaps two instrument numbers, in the cells too.", [
            Context("instrument"), new("to", "Number", "int", Min: 1, Max: 255, Default: "1"),
        ]),
        new("instrument-set", "Instrument", "Instrument settings", "Sets one value of the instrument; the panel shows them all.", [
            Context("instrument"), new("field", "Value", "text", Default: "fadeout"), new("value", "New value", "text"),
        ]),
        new("map-set", "Instrument", "Map keys to a sample...", "Sets what a range of keys plays.", [
            Context("instrument"), new("from", "From key", "note", Default: "C-0"), new("to", "To key", "note", Default: "B-9"),
            new("sample", "Sample (empty: as it is)", "int?", Min: 0, Max: 3999), new("note", "Plays note (empty: the key itself)", "text"),
        ]),
        new("map-transpose", "Instrument", "Transpose the map...", "Moves the notes that the keys play.", [
            Context("instrument"), new("steps", "Semitones", "int", Min: -119, Max: 119, Default: "12"),
            new("from", "From key", "note", Default: "C-0"), new("to", "To key", "note", Default: "B-9"),
        ]),
        new("envelope-set", "Envelope", "Write an envelope...", "Sets a whole envelope as text.", [
            Context("instrument"), new("envelope", "Envelope", "choice", Default: "volume", Choices: "volume,pan,pitch,filter"),
            new("value", "Text", "lines", Default: "on (0:64 10:48 30:0)"),
        ]),
        new("envelope-point", "Envelope", "Change a point", "Adds, moves or deletes a point; loop and sustain points follow.", [
            Context("instrument"), new("envelope", "Envelope", "choice", Default: "volume", Choices: "volume,pan,pitch,filter"),
            new("action", "What", "choice", Default: "add", Choices: "add,move,delete"),
            new("point", "Point", "int", Min: 0, Max: 239, Default: "0"), new("tick", "Tick", "int", Min: 0, Max: 65535, Default: "0"),
            new("value", "Value", "int", Min: -32, Max: 64, Default: "0"),
        ]),
        new("envelope-shape", "Envelope", "Attack, decay, sustain, release...", "Makes an envelope of a rise, a fall to a level, and a release.", [
            Context("instrument"), new("envelope", "Envelope", "choice", Default: "volume", Choices: "volume,pan,pitch,filter"),
            new("attack", "Attack in ticks", "int", Min: 0, Max: 5000, Default: "2"),
            new("decay", "Decay in ticks", "int", Min: 0, Max: 5000, Default: "20"),
            new("sustain", "Level", "int", Min: -32, Max: 64, Default: "40"),
            new("release", "Release in ticks", "int", Min: 0, Max: 5000, Default: "40"),
        ]),
        new("modulate-to-instruments", "Instrument", "Use instruments", "Turns a module that plays samples into one with an instrument per sample.", []),
        new("instrument-tuning", "Tuning", "Give the instrument a tuning...", "Gives an instrument a tuning; 0 takes it away.", [
            Context("instrument"), new("tuning", "Tuning", "int", Min: 0, Max: 255, Default: "1"),
        ]),
        new("sample-add", "Sample", "Load a sample...", "Adds a sample file of the project.", [
            new("path", "File", "path"), new("name", "Name", "text"), new("at", "Number (empty: behind the last)", "int?", Min: 1, Max: 3999),
        ]),
        new("sample-replace", "Sample", "Replace the file...", "Puts another file behind this sample and keeps its settings.", [Context("sample"), new("path", "File", "path")]),
        new("sample-delete", "Sample", "Delete the sample", "Empties this sample number.", [Context("sample")]),
        new("sample-duplicate", "Sample", "Duplicate the sample", "Adds a copy behind the last sample; the file is shared.", [Context("sample")]),
        new("sample-move", "Sample", "Swap with number...", "Swaps two sample numbers, in maps and cells too.", [
            Context("sample"), new("to", "Number", "int", Min: 1, Max: 3999, Default: "1"),
        ]),
        new("sample-set", "Sample", "Sample settings", "Sets one value of the sample; the panel shows them all.", [
            Context("sample"), new("field", "Value", "text", Default: "volume"), new("value", "New value", "text"),
        ]),
        new("loop-set", "Sample", "Set a loop...", "Sets the loop or the sustain loop; an end of 0 takes it away.", [
            Context("sample"), new("start", "First frame", "int", Min: 0, Max: 2147483647, Default: "0"),
            new("end", "Frame behind the last", "int", Min: 0, Max: 2147483647, Default: "0"),
            new("pingPong", "Forth and back", "bool", Default: "false"), new("sustain", "While the key is down", "bool", Default: "false"),
            new("firstWhole", "The whole sample once first", "bool", Default: "false"),
        ]),
        new("loop-find", "Sample", "Find a loop point...", "Moves both ends of the loop to a place where they fit.", [
            Context("sample"), new("within", "Frames to search", "int", Min: 1, Max: 2048, Default: "512"),
            new("method", "How", "choice", Default: "match", Choices: "match,zero"), new("sustain", "The sustain loop", "bool", Default: "false"),
        ]),
        new("cues-set", "Sample", "Cue points...", "Sets up to nine places where a note can start.", [Context("sample"), new("cues", "Frames", "ints", Min: 0, Max: 2147483647)]),
        new("slice", "Sample", "Slice...", "Cuts the sample in parts.", [
            Context("sample"), new("at", "At frames", "ints", Min: 1, Max: 2147483647),
            new("parts", "Or in equal parts", "int", Min: 2, Max: 256, Default: "8"),
            new("to", "Into", "choice", Default: "samples", Choices: "samples,instruments,cues"),
        ]),
        new("opl-set", "Sample", "FM sound", "Sets a value of an FM sound; the panel shows its operators.", [
            Context("sample"), new("field", "Value", "text", Default: "feedback"), new("value", "New value", "text"),
        ]),
        new("crop", "Sound", "Crop", "Keeps only the selected part.", [
            Context("sample"), new("from", "From frame", "int", Min: 0, Max: 2147483647, Default: "0"),
            new("to", "To frame", "int", Min: 1, Max: 2147483647, Default: "1"),
        ]),
        new("cut-range", "Sound", "Cut out", "Takes the selected part out.", [
            Context("sample"), new("from", "From frame", "int", Min: 0, Max: 2147483647, Default: "0"),
            new("to", "To frame", "int", Min: 1, Max: 2147483647, Default: "1"),
        ]),
        new("silence", "Sound", "Silence", "Makes the selected part silent.", [
            Context("sample"), new("from", "From frame", "int", Min: 0, Max: 2147483647, Default: "0"),
            new("to", "To frame", "int", Min: 1, Max: 2147483647, Default: "1"),
        ]),
        new("fade", "Sound", "Fade...", "Scales the selected part from one percentage to another.", [
            Context("sample"), new("from", "From frame", "int", Min: 0, Max: 2147483647, Default: "0"),
            new("to", "To frame", "int", Min: 1, Max: 2147483647, Default: "1"),
            new("start", "Percent at the start", "number", Min: 0, Max: 1000, Default: "100"),
            new("end", "Percent at the end", "number", Min: 0, Max: 1000, Default: "0"),
        ]),
        new("amplify-sample", "Sound", "Amplify...", "Scales a part, or the whole sample.", [
            Context("sample"), new("percent", "Percent", "number", Min: 0, Max: 1000, Default: "100"),
            new("from", "From frame", "int", Min: 0, Max: 2147483647, Default: "0"),
            new("to", "To frame (-1 is the end)", "int", Min: -1, Max: 2147483647, Default: "-1"),
        ]),
        new("normalize-sample", "Sound", "Normalize", "Makes the loudest value full scale.", [
            Context("sample"), new("from", "From frame", "int", Min: 0, Max: 2147483647, Default: "0"),
            new("to", "To frame (-1 is the end)", "int", Min: -1, Max: 2147483647, Default: "-1"),
        ]),
        new("reverse-sample", "Sound", "Reverse", "Turns a part, or the whole sample, around.", [
            Context("sample"), new("from", "From frame", "int", Min: 0, Max: 2147483647, Default: "0"),
            new("to", "To frame (-1 is the end)", "int", Min: -1, Max: 2147483647, Default: "-1"),
        ]),
        new("invert", "Sound", "Invert", "Turns the sign of the values around.", [
            Context("sample"), new("from", "From frame", "int", Min: 0, Max: 2147483647, Default: "0"),
            new("to", "To frame (-1 is the end)", "int", Min: -1, Max: 2147483647, Default: "-1"),
        ]),
        new("remove-dc", "Sound", "Remove the offset", "Takes the mean of each side out.", [
            Context("sample"), new("from", "From frame", "int", Min: 0, Max: 2147483647, Default: "0"),
            new("to", "To frame (-1 is the end)", "int", Min: -1, Max: 2147483647, Default: "-1"),
        ]),
        new("mix-paste", "Sound", "Mix a file in...", "Adds the sound of a file.", [
            Context("sample"), new("at", "At frame", "int", Min: 0, Max: 2147483647, Default: "0"), new("path", "File", "path"),
            new("percent", "Percent", "number", Min: 0, Max: 1000, Default: "100"),
        ]),
        new("insert", "Sound", "Insert a file...", "Puts the sound of a file in.", [
            Context("sample"), new("at", "At frame", "int", Min: 0, Max: 2147483647, Default: "0"), new("path", "File", "path"),
        ]),
        new("to-mono", "Sound", "Make mono...", "Makes one channel.", [Context("sample"), new("use", "From", "choice", Default: "mix", Choices: "mix,left,right")]),
        new("to-stereo", "Sound", "Make stereo", "Makes two equal channels.", [Context("sample")]),
        new("to-8-bit", "Sound", "Make 8 bits...", "Makes 8 bits of 16.", [
            Context("sample"), new("dither", "With dither", "bool", Default: "false"),
            new("seed", "Seed", "int", Min: 0, Max: 2147483647, Default: "1"),
        ]),
        new("to-16-bit", "Sound", "Make 16 bits", "Makes 16 bits of 8.", [Context("sample")]),
        new("resample", "Sound", "Resample...", "Gives the sample another rate and the same pitch.", [
            Context("sample"), new("rate", "Rate in Hz", "int", Min: 1, Max: 768000, Default: "44100"),
        ]),
        new("crossfade-loop", "Sound", "Crossfade the loop...", "Blends the end of the loop into what stands before its start.", [
            Context("sample"), new("frames", "Frames", "int", Min: 1, Max: 2147483647, Default: "256"),
            new("equalPower", "Equal power", "bool", Default: "true"), new("sustain", "The sustain loop", "bool", Default: "false"),
        ]),
        new("unroll-ping-pong", "Sound", "Unroll the ping-pong loop", "Writes the way back out and makes the loop a forward one.", [
            Context("sample"), new("sustain", "The sustain loop", "bool", Default: "false"),
        ]),
        new("draw", "Sound", "Draw", "Writes the values that you draw in the wave.", [
            Context("sample"), new("at", "At frame", "int", Min: 0, Max: 2147483647, Default: "0"),
            new("values", "Values", "ints", Min: -32768, Max: 32767),
            new("side", "Side (0 both, 1 left, 2 right)", "int", Min: 0, Max: 2, Default: "0"),
        ]),
        new("tuning-add", "Tuning", "Add a tuning...", "Adds a scale: equal steps, ratios, or the text of a Scala file.", [
            new("name", "Name", "text"), new("type", "Kind", "choice", Default: "equal", Choices: "equal,scala,ratios"),
            new("value", "Scala text or ratios", "lines"), new("notes", "Notes in a group", "int", Min: 1, Max: 1024, Default: "12"),
            new("ratio", "Ratio of a group", "number", Min: 1.0001, Max: 1024, Default: "2"),
        ]),
        new("tuning-set", "Tuning", "Change the tuning...", "Sets the name, first note, fine steps or ratios.", [
            Context("tuning"), new("name", "Name", "text?"), new("firstNote", "First note (0 is C-5)", "int?", Min: -32768, Max: 32767),
            new("fineSteps", "Fine steps", "int?", Min: 0, Max: 1000), new("ratios", "Ratios", "text?"),
        ]),
        new("tuning-delete", "Tuning", "Delete the tuning", "Deletes a tuning; instruments with a higher one follow.", [Context("tuning")]),
        new("plugin-set", "Plugins", "Plugin slot...", "Sets what a slot holds and where its sound goes.", [
            Context("slot"), new("id", "Id (8 and 8 hex digits)", "text?"), new("name", "Name", "text?"), new("library", "Library", "text?"),
            new("mix", "Mix mode", "int?", Min: 0, Max: 255), new("gain", "Gain times ten", "int?", Min: 0, Max: 255),
            new("dry", "Dry part", "number?", Min: 0, Max: 1), new("to", "To slot (0: the master)", "int?", Min: 0, Max: 250),
            new("routing", "Switches", "text?"), new("program", "Preset", "int?", Min: 0, Max: 999999999),
        ]),
        new("plugin-parameter", "Plugins", "Set a parameter...", "Sets a parameter of the plugin.", [
            Context("slot"), new("index", "Parameter", "int", Min: 0, Max: 255, Default: "0"),
            new("value", "Value (0 to 1)", "number", Min: 0, Max: 1, Default: "0"),
        ]),
        new("plugin-state", "Plugins", "Set the plugin's data...", "Sets the plugin's own data, as base64.", [Context("slot"), new("base64", "Data", "lines")]),
        new("plugin-delete", "Plugins", "Empty the slot", "Empties the slot; what names it lets go.", [Context("slot")]),
        new("plugin-move", "Plugins", "Swap with slot...", "Swaps two slots, and what names them.", [Context("slot"), new("to", "Slot", "int", Min: 1, Max: 250, Default: "1")]),
        new("song-set", "Song", "Song settings", "Sets one value of the song; the panel shows them all.", [new("key", "Value", "text", Default: "tempo"), new("value", "New value", "text")]),
        new("profile-set", "Song", "Play as another program...", "Gives the module the rules of another program.", [new("profile", "Program", "text", Default: "openmpt")]),
        new("quirk-set", "Song", "Switch a behaviour...", "Switches one behaviour on or off.", [new("quirk", "Behaviour", "text"), new("on", "On", "bool", Default: "true")]),
        new("message-set", "Song", "Edit the message...", "Sets the song message.", [new("text", "Message", "lines", Min: 0, Max: 65535)]),
        new("macro-set", "Song", "Set a MIDI macro...", "Sets a macro of the Z effects; an empty value puts the usual one back.", [
            new("macro", "Macro (sfx 0, zxx 80, start)", "text", Default: "sfx 0"), new("value", "Text", "text"),
        ]),
        new("convert-format", "Song", "Change the format...", "Makes the module one of another format, and says first what is lost.", [
            new("to", "Format", "choice", Default: "it", Choices: "mod,s3m,xm,it,mptm"),
        ]),
        new("clean-up", "Song", "Clean up...", "Takes out what the song does not use, and shows it first.", [
            new("samples", "Samples", "bool", Default: "true"), new("instruments", "Instruments", "bool", Default: "true"),
            new("patterns", "Patterns", "bool", Default: "true"), new("orders", "Orders behind the end", "bool", Default: "true"),
        ]),
        new("fix", "Song", "Repair this", "Repairs the problem that a message names.", [
            new("code", "Message", "text", Default: "AMP7000"), new("line", "Line (-1: all)", "int", Min: -1, Max: 2147483647, Default: "-1"),
        ]),
    ];

    /// <summary>The panels.</summary>
    public static ImmutableArray<TrackerPanelInfo> Panels { get; } =
    [
        new("song", "song-set", "", true, [
            new("title", "Title", "text"), new("artist", "Artist", "text"), new("tempo", "Tempo", "number", Min: 1, Max: 1000, Default: "125"),
            new("speed", "Speed (ticks per row)", "int", Min: 1, Max: 255, Default: "6"),
            new("volume", "Global volume", "int", Min: 0, Max: 256, Default: "256"),
            new("sample-gain", "Gain of the samples", "int", Min: 0, Max: 2000, Default: "48"),
            new("synth-gain", "Gain of the plugins", "int", Min: 0, Max: 2000, Default: "48"),
            new("separation", "Stereo width", "int", Min: 0, Max: 128, Default: "128"),
            new("rows-per-beat", "Rows per beat", "int", Min: 0, Max: 1024, Default: "4"),
            new("rows-per-measure", "Rows per measure", "int", Min: 0, Max: 1024, Default: "16"),
            new("tempo-mode", "How a tick is made", "choice", Default: "classic", Choices: "classic,alternative,modern"),
            new("mix-levels", "Mix levels", "choice", Default: "compatible", Choices: "original,rc1,rc2,rc3,compatible,compatible-ft2"),
            new("resampling", "How samples are read", "choice", Default: "default", Choices: "default,nearest,linear,cubic,sinc8,sinc8-low-pass,amiga"),
            new("swing", "Swing, a weight per row", "text"), new("pitch-wheel", "Bend range", "int", Min: 0, Max: 255, Default: "0"),
            new("linear-slides", "Slides in equal steps", "bool", Default: "true"),
            new("pitch-law", "What a pitch is", "choice", Default: "it-linear", Choices: "amiga,ft2-amiga,ft2-linear,st3,it-linear,it-amiga,hertz"),
            new("ramp", "How volumes glide", "choice", Default: "standard", Choices: "standard,ft2,none"),
            new("amiga-limits", "Pitch as on an Amiga", "bool", Default: "false"),
            new("fast-volume-slides", "Volume slides on the first tick", "bool", Default: "false"),
            new("old-effects", "First effects of Impulse Tracker", "bool", Default: "false"),
            new("compatible-gxx", "G has its own memory", "bool", Default: "false"),
            new("extended-filter", "Filter up to 20 kHz", "bool", Default: "false"),
            new("vblank", "F sets only the speed", "bool", Default: "false"), new("instruments", "Cells name instruments", "bool", Default: "false"),
            new("silent-notes", "Silent notes keep playing", "bool", Default: "false"), new("stereo", "Stereo", "bool", Default: "true"),
        ]),
        new("channel", "channel-set", "channel", false, [
            new("name", "Name", "text"), new("volume", "Volume", "int", Min: 0, Max: 64, Default: "64"),
            new("pan", "Pan", "int", Min: 0, Max: 256, Default: "128"), new("surround", "Surround", "bool", Default: "false"),
            new("muted", "Muted", "bool", Default: "false"), new("plugin", "Plugin slot", "int", Min: 0, Max: 250, Default: "0"),
            new("color", "Colour", "color"),
        ]),
        new("pattern", "pattern-set", "pattern", false, [
            new("name", "Name", "text"), new("color", "Colour", "color"),
            new("rowsPerBeat", "Rows per beat (0: the song's)", "int", Min: 0, Max: 1024, Default: "0"),
            new("rowsPerMeasure", "Rows per measure (0: the song's)", "int", Min: 0, Max: 1024, Default: "0"),
            new("swing", "Swing, a weight per row", "numbers", Min: 1, Max: 100000000),
        ]),
        new("sequence", "sequence-set", "sequence", false, [
            new("name", "Name", "text"), new("tempo", "First tempo", "number", Min: 1, Max: 1000, Default: "125"),
            new("speed", "First speed", "int", Min: 1, Max: 255, Default: "6"),
            new("restart", "Restart order (-1: none)", "int", Min: -1, Max: 3999, Default: "-1"),
        ]),
        new("instrument", "instrument-set", "instrument", true, [
            new("name", "Name", "text"), new("nna", "The next note", "choice", Default: "cut", Choices: "cut,continue,off,fade"),
            new("dct", "The same note is", "choice", Default: "none", Choices: "none,note,sample,instrument,plugin"),
            new("dca", "Then the older one", "choice", Default: "cut", Choices: "cut,off,fade"),
            new("fadeout", "Fade-out", "int", Min: 0, Max: 65535, Default: "0"), new("volume", "Volume", "int", Min: 0, Max: 128, Default: "128"),
            new("pan", "Pan (empty: the sample's)", "int?", Min: 0, Max: 256),
            new("cutoff", "Filter cutoff (empty: none)", "int?", Min: 0, Max: 127),
            new("resonance", "Filter resonance (empty: none)", "int?", Min: 0, Max: 127),
            new("filter", "Filter", "choice", Default: "unchanged", Choices: "unchanged,low-pass,high-pass"),
            new("random-volume", "Random volume", "int", Min: 0, Max: 100, Default: "0"),
            new("random-pan", "Random pan", "int", Min: 0, Max: 64, Default: "0"),
            new("random-cutoff", "Random cutoff", "int", Min: 0, Max: 64, Default: "0"),
            new("random-resonance", "Random resonance", "int", Min: 0, Max: 64, Default: "0"),
            new("pitch-pan", "Pan follows the key", "int", Min: -32, Max: 32, Default: "0"), new("center", "From key", "note", Default: "C-5"),
            new("ramp", "Attack in 1/100000 s", "int", Min: 0, Max: 65535, Default: "0"),
            new("resampling", "How samples are read", "choice", Default: "default", Choices: "default,nearest,linear,cubic,sinc8,sinc8-low-pass,amiga"),
            new("tuning", "Tuning (empty: none)", "int?", Min: 1, Max: 255),
            new("lock-tempo", "Pitch right at tempo (0: off)", "number", Min: 0, Max: 1000, Default: "0"),
            new("plugin", "Plugin slot (0: none)", "int", Min: 0, Max: 250, Default: "0"),
            new("velocity", "Plugin velocity from", "choice", Default: "channel-volume", Choices: "channel-volume,note-volume"),
            new("plugin-volume", "Volume of the plugin", "choice", Default: "midi", Choices: "midi,dry-wet,ignore,custom"),
            new("midi-channel", "MIDI channel (0: none, 17: the pattern's)", "int", Min: 0, Max: 17, Default: "0"),
            new("midi-program", "MIDI program (0: none)", "int", Min: 0, Max: 128, Default: "0"),
            new("midi-bank", "MIDI bank (0: none)", "int", Min: 0, Max: 16384, Default: "0"),
            new("midi-bend", "Bend range", "int", Min: -128, Max: 127, Default: "2"),
        ]),
        new("sample", "sample-set", "sample", true, [
            new("name", "Name", "text"), new("rate", "Rate of C-5 in Hz", "int", Min: 1, Max: 768000, Default: "8363"),
            new("transpose", "Semitones up", "int", Min: -128, Max: 127, Default: "0"),
            new("finetune", "Fine tune", "int", Min: -128, Max: 127, Default: "0"), new("volume", "Volume", "int", Min: 0, Max: 64, Default: "64"),
            new("global", "Volume on top", "int", Min: 0, Max: 64, Default: "64"),
            new("pan", "Pan (empty: the channel's)", "int?", Min: 0, Max: 256),
            new("vibrato-speed", "Vibrato speed", "int", Min: 0, Max: 255, Default: "0"),
            new("vibrato-depth", "Vibrato depth", "int", Min: 0, Max: 255, Default: "0"),
            new("vibrato-sweep", "Vibrato sweep", "int", Min: 0, Max: 255, Default: "0"),
            new("vibrato-wave", "Vibrato wave", "choice", Default: "sine", Choices: "sine,ramp-down,square,random,ramp-up"),
            new("stored", "Packed in a file as", "choice", Default: "raw", Choices: "raw,delta,it214,it215,adpcm,vorbis"),
        ]),
        new("plugin", "plugin-set", "slot", false, [
            new("name", "Name", "text"), new("library", "Library", "text"), new("mix", "Mix mode", "int", Min: 0, Max: 255, Default: "0"),
            new("gain", "Gain times ten", "int", Min: 0, Max: 255, Default: "10"), new("dry", "Dry part", "number", Min: 0, Max: 1, Default: "0"),
            new("to", "To slot (0: the master)", "int", Min: 0, Max: 250, Default: "0"),
            new("program", "Preset", "int", Min: 0, Max: 999999999, Default: "0"),
        ]),
        new("tuning", "tuning-set", "tuning", false, [
            new("name", "Name", "text"), new("firstNote", "First note (0 is C-5)", "int", Min: -32768, Max: 32767, Default: "0"),
            new("fineSteps", "Fine steps", "int", Min: 0, Max: 1000, Default: "0"), new("ratios", "Ratios", "text"),
        ]),
    ];

    /// <summary>The command of an operation.</summary>
    /// <param name="op">The operation.</param>
    /// <returns>The command, or null.</returns>
    public static TrackerCommandInfo? Find(string op) => Commands.FirstOrDefault(c => c.Op == op);

    /// <summary>The panel of a kind of thing.</summary>
    /// <param name="place">The kind.</param>
    /// <returns>The panel.</returns>
    public static TrackerPanelInfo Panel(string place) => Panels.First(p => p.Place == place);

    private static TrackerField Context(string name) => new(name, "", "context");
}
