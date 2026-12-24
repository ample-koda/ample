using System.Globalization;

namespace Ample.Language;

/// <content>The raw bodies of a block and the static checks of a tracker block (AMP7100 to AMP7115). What needs the module itself is checked by the engine (BlockPreflight).</content>
public static partial class Parser
{
    /// <summary>The file extensions a tracker block plays, with the dot.</summary>
    public static readonly IReadOnlyList<string> TrackerExtensions = [".ampletracker", ".mod", ".s3m", ".xm", ".it", ".mptm", ".nst", ".m15", ".stk", ".wow"];

    private sealed partial class Run
    {
        // the audio inputs whose sound the block passes on; a key, a modulator or a recording to learn from is only listened to
        private static bool PassesSound(string input) =>
            input is "in" or "mix" or "a" or "b" or "fx" or "body" or "carrier" || (input.Length > 2 && input.StartsWith("in", StringComparison.Ordinal) && input[2..].All(char.IsAsciiDigit));

        /// <summary>
        /// Reads a body of raw text (<see cref="RawBodies"/>): the lines to the closing brace at the indent of the opening line. A sequence that is not closed takes
        /// the rest of the file; the source of a tracker stops at the end of its block, so the blocks after it are still read, and says AMP7102.
        /// </summary>
        /// <returns>The last line it read.</returns>
        private int ReadRawBody(BlockNode block, string name, int opener)
        {
            int Indent(int line) => lines[line].Length - lines[line].TrimStart().Length;
            int indent = Indent(opener), closer = -1, after = lines.Length;
            for (int k = opener + 1; k < lines.Length; k++)
            {
                if (RawBodies.Closes(lines[k], lines[opener])) { closer = k; break; }
                if (name == "source" && RawBodies.IsOutside(lines[k], indent)) { after = k; break; }
            }

            int end = closer < 0 ? after : closer, last = closer < 0 ? after - 1 : closer;
            List<string> body = [];
            for (int k = opener + 1; k < end; k++) body.Add(lines[k][Math.Min(indent + 2, Indent(k))..]);
            block.Parameters.RemoveAll(p => p.Name == name);
            block.Parameters.Add(new Parameter(name, string.Join('\n', body), opener) { EndLine = last, BodyIndent = indent + 2 });
            if (closer < 0 && name == "source")
            {
                string pad = new(' ', indent);
                string raw = lines[last];
                int column = CodePointColumn(raw, raw.Length) + 1;
                Fix close = new("Close the source at the end of its text", "replace", "\n" + pad + "}", last + 1, column, column, false);
                Add(opener, "AMP7102", Severity.Error, $"The source of \"{block.Name}\" is not closed: it needs a }} on a line of its own, below the s of source.",
                    new Opts { Needle = "source", Hint = "Lines inside the source stand further to the right than the word source.", Explicit = close });
            }

            return last;
        }

        // a channel or plugin section: its number is in the range, and each number is there once
        private void TrackerSectionNumber(BlockNode block, SectionNode section)
        {
            int most = section.Kind == "plugin" ? 250 : TrackerRouting.MostChannels;
            bool number = int.TryParse(section.Label, NumberStyles.None, CultureInfo.InvariantCulture, out int n);
            if (section.Label is { Length: > 0 } && section.Label.All(char.IsAsciiDigit) && (!number || n < 1 || n > most))
            {
                Add(section.Line, "AMP7115", Severity.Error, $"There is no {section.Kind} {section.Label}: the number is 1 to {most}.",
                    new Opts { Needle = section.Label, From = section.Column });
            }
            else if (block.Sections.FirstOrDefault(s => s.Kind == section.Kind && SameNumber(s.Label, section.Label)) is { } first)
            {
                Add(section.Line, "AMP7115", Severity.Error, $"{section.Kind} {section.Label} is there twice; put its settings in one section.",
                    new Opts { Needle = section.Kind, From = section.Column, Related = new Related(first.Line + 1, "first written here") });
            }

            foreach ((Parameter option, SectionOption spec) in OptionsOf(block, section))
            {
                if (spec.Kind != "number" || IsCurveText(block, option.Name, option.Value) || UnitValues.NotTaken(option.Value, spec.Kind, spec.Unit, spec.Units) is not null) continue;
                string text = Comments.WithoutTrailing(option.Value).Trim().Trim('"').Trim();
                string digits = text[..(text.Length - UnitValues.LeadingUnit(text).Length)].Trim().Split(' ')[0];
                if (!double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || (value >= spec.Min && value <= spec.Max)) continue;
                string range = $"{spec.Min?.ToString(CultureInfo.InvariantCulture)} to {spec.Max?.ToString(CultureInfo.InvariantCulture)}";
                Add(option.Line, "AMP2021", Severity.Warning, $"{option.Name} {text} is outside the range of a {section.Kind} ({range}); it is cut to the nearest limit.",
                    new Opts { Needle = option.Name, Hint = "Use a value inside the range." });
            }
        }

        private IEnumerable<(Parameter Option, SectionOption Spec)> OptionsOf(BlockNode block, SectionNode section)
        {
            IReadOnlyList<SectionOption> options = (spec.Templates.GetValueOrDefault(block.Type)?.Sections ?? []).FirstOrDefault(s => s.Kind == section.Kind)?.Options ?? [];
            foreach (Parameter option in section.Parameters)
            {
                if (options.FirstOrDefault(o => o.Name == option.Name) is { } found) yield return (option, found);
            }
        }

        private static bool SameNumber(string? a, string? b) => a == b || (a is not null && b is not null && a.TrimStart('0') == b.TrimStart('0'));

        private void CheckTracker(BlockNode b)
        {
            Func<NotePipeline.Context> song = TrackerFill.SongOf(Project, helperTable, LangLimits.From(settings), capabilityPolicy);
            if (Project is { Timeline.Entries.Count: > 0 } project)
            {
                // the block counts its bars from the first one it is placed at
                int origin = b.Parts.Count > 0 ? b.Parts.Min(p => p.At) : 1;
                Func<NotePipeline.Context> plain = song;
                song = () =>
                {
                    NotePipeline.Context context = plain();
                    context.ClockAt = rate => SongClock.Of(project, rate).From(origin);
                    return context;
                };
            }

            b.NoteContext = song;
            Parameter? Written(string name) => b.Parameters.FirstOrDefault(p => p.Name == name);
            static string Plain(Parameter? p) => p is null ? string.Empty : Comments.WithoutTrailing(p.Value).Trim().Trim('"').Trim();
            Parameter? file = Written("file"), source = Written("source");
            string path = Plain(file);
            bool hasSource = source is not null && source.Value.Trim().Length > 0;
            if (path.Length == 0 && !hasSource)
            {
                if (!diagnostics.Any(d => d.Code == "AMP7102" && source is not null && d.Line == source.Line + 1))
                {
                    Add(b.Line, "AMP7100", Severity.Error, $"\"{b.Name}\" has no music: a tracker plays a file or a source.",
                        new Opts { Needle = b.RawName, Hint = "Write file trackers/song.it, or source { ... } with the text of a module." });
                }
            }
            else if (path.Length > 0 && hasSource) FileAndSource(b, file!, source!);

            if (hasSource) CheckFillLines(b, source!);

            if (path.Length > 0 && file is not null) TrackerFileName(file, path);
            if (Plain(Written("end")) == "loop" && b.Parts.Count == 0 && Written("bars") is null)
            {
                Add(Written("end")!.Line, "AMP7104", Severity.Error, $"end loop needs a length: without one \"{b.Name}\" would never end.",
                    new Opts { Needle = "loop", Hint = $"Give the block a length: tracker {b.RawName} at 1 for 32 {{, or a line bars 32." });
            }

            if (Plain(Written("play")) == "notes" && !b.Froms.Any(f => !f.Disabled && f.Input == "notes"))
            {
                Add(Written("play")!.Line, "AMP7114", Severity.Error, "play notes plays only what comes in on the notes input, and nothing is connected to it.",
                    new Opts
                    {
                        Needle = "notes",
                        From = lines[Written("play")!.Line].IndexOf("play", StringComparison.Ordinal) + 4,
                        Hint = "Add: from <clip>.notes -> notes, or write play patterns."
                    });
            }

            List<TrackerRoutingProblem> problems = [];
            TrackerRouting routing = TrackerRouting.Parse(b, null, problems);
            foreach (TrackerRoutingProblem p in problems.Where(p => !p.Text.Contains('$', StringComparison.Ordinal)))   // $name is a parameter of a module
            {
                Add(Written(p.Parameter)?.Line ?? b.Line, p.Code, Severity.Error, p.Message, new Opts { Needle = p.Text.Length > 0 ? p.Text : p.Parameter });
            }

            HashSet<string> used = TrackerOutputsRead(b);
            if (problems.Count == 0) TrackerOutputsWithoutLine(b, routing, used);
            HeardTwice(b, routing);
            OutsideUnheard(b, routing, used);
        }

        // the fill lines of an inline source, at their place in the song; the rest of the text is read by the tracker itself (BlockPreflight)
        private void CheckFillLines(BlockNode b, Parameter source)
        {
            if (!TrackerFill.Has(source.Value)) return;
            TrackerFillResult filled = TrackerFill.Expand(source.Value, b.NoteContext);
            foreach (TrackerFillIssue issue in filled.Issues)
            {
                (int line, int start) = RawBodies.InSong(lines, source, issue.Line, issue.Column);
                (_, int end) = RawBodies.InSong(lines, source, issue.Line, issue.EndColumn);
                Add(line, issue.Code, issue.Severity, issue.Message, new Opts { ColStart = start, ColEnd = end });
            }
        }

        private void FileAndSource(BlockNode b, Parameter file, Parameter source)
        {
            List<Fix> fixes = [];
            string line = lines[file.Line].Trim();
            if (line.StartsWith("file", StringComparison.Ordinal) && !line.Contains(';', StringComparison.Ordinal))
            {
                fixes.Add(new Fix("Remove the file line (play the source)", "replace", string.Empty, file.Line + 1, 1, 1, true, file.Line + 2));
            }

            fixes.Add(new Fix("Remove the source (play the file)", "replace", string.Empty, source.Line + 1, 1, 1, true, source.EndLine + 2));
            Add(file.Line, "AMP7101", Severity.Error, $"\"{b.Name}\" has a file and a source; it can play one of them.",
                new Opts { Needle = "file", Explicit = fixes[0], Alternatives = fixes.Count > 1 ? [fixes[1]] : null, Related = new Related(source.Line + 1, "the source is here") });
        }

        private void TrackerFileName(Parameter file, string path)
        {
            if (path.Contains('$', StringComparison.Ordinal)) return;   // a parameter of a module
            int dot = path.LastIndexOf('.');
            string extension = dot > path.LastIndexOfAny(['/', '\\']) ? path[dot..].ToLowerInvariant() : string.Empty;
            if (TrackerExtensions.Contains(extension)) return;
            bool sequence = extension is ".ampleseq" or ".seq";
            string message = sequence ? "A tracker does not play a sequence file; a sequencer block does." : $"\"{path}\" is not a tracker file.";
            string hint = sequence ? "Write sequencer in place of tracker in the header of the block." : "A tracker plays " + string.Join(", ", TrackerExtensions) + ".";
            Add(file.Line, "AMP7103", Severity.Error, message, new Opts { Needle = path, Hint = hint });
        }

        // the outputs of a tracker that something reads: a connection, a value written with a control, the source of a note pipeline
        private HashSet<string> TrackerOutputsRead(BlockNode b)
        {
            HashSet<string> used = new(StringComparer.Ordinal);
            foreach (BlockNode reader in blocks.Where(x => !x.Skipped))
            {
                used.UnionWith(reader.Froms.Where(f => !f.Disabled && f.Block == b.Name).Select(f => f.Output));
                used.UnionWith(reader.ControlRefs.Where(c => c.Block == b.Name).Select(c => c.Output));
            }

            used.UnionWith(notePipelineSources.Where(s => s.StartsWith(b.Name + ".", StringComparison.Ordinal)).Select(s => s[(b.Name.Length + 1)..]));
            return used;
        }

        private void TrackerOutputsWithoutLine(BlockNode b, TrackerRouting routing, HashSet<string> used)
        {
            foreach (string output in used.Order(StringComparer.Ordinal))
            {
                (string port, string parameter) = output.StartsWith("lane", StringComparison.Ordinal) ? ("lane", "lanes")
                    : output.StartsWith("control", StringComparison.Ordinal) ? ("control", "controls")
                    : output.Length > 5 && output.StartsWith("notes", StringComparison.Ordinal) ? ("notes", "note-lanes") : (string.Empty, string.Empty);
                if (port.Length == 0 || !int.TryParse(output[port.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out int number)) continue;
                bool there = port switch
                {
                    "lane" => routing.LaneItems.ContainsKey(number),
                    "control" => routing.ControlLines.ContainsKey(number),
                    _ => routing.NoteLaneItems.ContainsKey(number),
                };
                if (there) continue;
                bool rest = (port == "lane" ? routing.LaneItems : routing.NoteLaneItems).Values.Any(o => o.Any(i => i.Kind == TrackerItemKind.Rest));
                string entry = port == "control" ? $"{output}=row" : rest ? string.Empty : $"{output}=rest";
                Add(b.Line, "AMP7108", Severity.Error, $"{output} of \"{b.Name}\" is connected, and {parameter} does not say what it carries.",
                    new Opts { Needle = b.RawName, Hint = $"Add {output}= to the {parameter} line.", Explicit = entry.Length == 0 ? null : AddTo(b, parameter, entry) });
            }
        }

        // the fix that adds an entry to a list of the block, or the line when it has none
        private Fix AddTo(BlockNode b, string parameter, string entry)
        {
            if (b.Parameters.FirstOrDefault(p => p.Name == parameter) is { } written && lines[written.Line].IndexOf(written.Source, StringComparison.Ordinal) is int at and >= 0)
            {
                string value = Comments.WithoutTrailing(written.Source).TrimEnd();
                bool quoted = value.Length > 1 && value.StartsWith('"') && written.Written is not null;
                int end = CodePointColumn(lines[written.Line], at + value.Length - (quoted ? 1 : 0)) + 1;
                return new Fix($"Add {entry}", "replace", " " + entry, written.Line + 1, end, end, false);
            }

            string header = lines[b.Line];
            int brace = CodePointColumn(header, header.TrimEnd().Length) + 1;
            if (b.CloseLine > b.Line) return new Fix($"Add {parameter} {entry}", "replace", $"\n  {parameter} {entry}", b.Line + 1, brace, brace, false);
            int open = CodePointColumn(header, header.IndexOf('{', StringComparison.Ordinal) + 1) + 1;
            return new Fix($"Add {parameter} {entry}", "replace", $" {parameter} {entry} ", b.Line + 1, open, open, false);
        }

        // the audio output and a lane that come together in one block: what the lane has is heard twice (a lane with "all" is the whole sound twice)
        private void HeardTwice(BlockNode b, TrackerRouting routing)
        {
            (BlockNode Block, FromLine Line)[] readers =
                [.. blocks.Where(x => !x.Skipped).SelectMany(x => x.Froms.Where(f => !f.Disabled && f.Block == b.Name && PassesSound(f.Input)).Select(f => (x, f)))];
            HashSet<string> whole = Downstream(readers.Where(r => r.Line.Output == "mix").Select(r => r.Block));
            if (whole.Count == 0) return;
            foreach ((BlockNode block, FromLine line) in readers.Where(r => r.Line.Output.StartsWith("lane", StringComparison.Ordinal)))
            {
                if (!Downstream([block]).Overlaps(whole)) continue;
                FromLine mix = readers.First(r => r.Line.Output == "mix").Line;
                Add(mix.Line, "AMP7109", Severity.Warning, $"The audio output of \"{b.Name}\" holds {line.Output} too, and both come together further on: that part is heard twice.",
                    new Opts
                    {
                        Needle = mix.RawOutput,
                        Related = new Related(line.Line + 1, "the lane goes in here"),
                        Hint = "Use a lane with rest in place of audio.",
                        Explicit = RestInPlaceOf(b, routing, mix)
                    });
                return;
            }
        }

        // "audio" becomes the rest lane: in one replacement when a rest lane is there, else over the lines from the lanes line to the connection
        private Fix? RestInPlaceOf(BlockNode b, TrackerRouting routing, FromLine mix)
        {
            string raw = lines[mix.Line];
            int block = raw.IndexOf(mix.RawBlock + ".", StringComparison.Ordinal);
            int at = block < 0 ? -1 : raw.IndexOf(mix.RawOutput, block + mix.RawBlock.Length, StringComparison.Ordinal);
            if (at < 0) return null;
            int col = CodePointColumn(raw, at) + 1, endCol = CodePointColumn(raw, at + mix.RawOutput.Length) + 1;
            int rest = routing.LaneItems.Where(l => l.Value.Any(i => i.Kind == TrackerItemKind.Rest)).Select(l => l.Key).FirstOrDefault();
            if (rest > 0) return new Fix($"Use lane{rest} in place of audio", "replace", $"lane{rest}", mix.Line + 1, col, endCol, true);
            int free = Enumerable.Range(1, TrackerRouting.Lanes).FirstOrDefault(l => !routing.LaneItems.ContainsKey(l));
            if (free == 0) return null;
            Fix add = AddTo(b, "lanes", $"lane{free}=rest");
            string changed = raw[..at] + $"lane{free}" + raw[(at + mix.RawOutput.Length)..];
            string laneLine = lines[add.Line - 1];
            int cut = Utf16Index(laneLine, add.Col - 1);
            if (add.Line - 1 == mix.Line) return null;
            string grown = laneLine[..cut] + add.Text + laneLine[cut..];
            bool lanesFirst = add.Line - 1 < mix.Line;
            int first = Math.Min(add.Line - 1, mix.Line), last = Math.Max(add.Line - 1, mix.Line);
            string between = string.Concat(lines[(first + 1)..last].Select(l => l + "\n"));
            string text = (lanesFirst ? grown : changed) + "\n" + between + (lanesFirst ? changed : grown);
            return new Fix($"Use lane{free} with the rest in place of audio", "replace", text, first + 1, 1, CodePointColumn(lines[last], lines[last].Length) + 1, true, last + 1);
        }

        private static int Utf16Index(string text, int codePoints)
        {
            int at = 0;
            for (int n = 0; n < codePoints && at < text.Length; n++) at += char.IsHighSurrogate(text[at]) && at + 1 < text.Length ? 2 : 1;
            return at;
        }

        // the blocks a sound reaches as sound, with the blocks it starts in
        private HashSet<string> Downstream(IEnumerable<BlockNode> start)
        {
            HashSet<string> reached = new(StringComparer.Ordinal);
            Stack<BlockNode> todo = new(start);
            while (todo.TryPop(out BlockNode? at))
            {
                if (!reached.Add(at.Name)) continue;
                HashSet<string> audio = [.. Ports(at).Outputs.Where(o => o.Type == "audio").Select(o => o.Name)];
                foreach (BlockNode next in blocks.Where(x => !x.Skipped && x.Froms.Any(f => !f.Disabled && f.Block == at.Name && audio.Contains(f.Output) && PassesSound(f.Input)))) todo.Push(next);
            }

            return reached;
        }

        // an instrument that makes no sound here is played by another block, from an output that has its notes
        private void OutsideUnheard(BlockNode b, TrackerRouting routing, HashSet<string> used)
        {
            if (routing.Outside.Count == 0 || used.Contains("notes")) return;
            foreach (TrackerItem item in routing.Outside)
            {
                bool heard = routing.NoteLaneItems.Any(o => used.Contains("notes" + o.Key.ToString(CultureInfo.InvariantCulture)) && o.Value.Any(i => MayHold(i, item)));
                if (heard) continue;
                string what = item.Name.Length > 0 ? $"\"{item.Name}\"" : item.From == item.To ? $"{item.From}" : $"{item.From}..{item.To}";
                Add(b.Parameters.First(p => p.Name == "outside").Line, "AMP7110", Severity.Warning, $"Instrument {what} makes no sound in \"{b.Name}\", and its notes go nowhere.",
                    new Opts { Needle = "outside", Hint = "Connect the notes output, or one of notes1 to notes4 with this instrument in note-lanes, to the block that plays it." });
            }
        }

        // a list of channels may hold any instrument: only the module knows
        private static bool MayHold(TrackerItem items, TrackerItem instrument) => items.Kind switch
        {
            TrackerItemKind.Instruments => instrument.Name.Length > 0 || (items.From <= instrument.To && items.To >= instrument.From),
            TrackerItemKind.InstrumentName => instrument.Name.Length == 0 || instrument.Name == items.Name,
            _ => true,
        };
    }
}
