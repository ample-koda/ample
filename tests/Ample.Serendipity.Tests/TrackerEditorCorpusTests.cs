using System.Collections.Immutable;
using System.IO;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Engine.Tracker;
using Ample.Language;
using Ample.Serendipity.Tracker;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Serendipity.Tests;

/// <summary>The models of the tracker editor, without a window. The corpus spec-tests/tracker-ui is shared with web/lib/test/tracker-ui.test.mjs.</summary>
public sealed class TrackerEditorCorpusTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly Lazy<JsonElement> Grid = new(() => Read("grid.json"));
    private static readonly Lazy<JsonElement> Commands = new(() => Read("commands.json"));

    public static TheoryData<string> GridCases() => [.. Grid.Value.GetProperty("cases").EnumerateArray().Select(c => c.GetProperty("name").GetString()!)];

    [Theory]
    [MemberData(nameof(GridCases))]
    [Trait("Tracker", "U-02")]
    [Trait("Tracker", "U-03")]
    [Trait("Tracker", "U-04")]
    [Trait("Tracker", "U-05")]
    [Trait("Tracker", "U-06")]
    [Trait("Tracker", "U-07")]
    [Trait("Tracker", "U-08")]
    [Trait("Tracker", "U-09")]
    [Trait("Tracker", "U-10")]
    [Trait("Tracker", "U-11")]
    [Trait("Tracker", "U-12")]
    public void A_key_or_a_click_in_the_grid_does_what_the_corpus_says(string name)
    {
        JsonElement c = Grid.Value.GetProperty("cases").EnumerateArray().First(x => x.GetProperty("name").GetString() == name);
        TrackerModule module = ModuleOf(c.GetProperty("text").GetString()!, c.GetProperty("format").GetString()!);
        TrackerGridStep step = new(StateOf(c.GetProperty("start")));
        foreach (JsonElement one in c.GetProperty("do").EnumerateArray()) step = Do(step.Next, module, one);
        foreach (JsonProperty wanted in c.GetProperty("expect").EnumerateObject()) Assert.Equal(wanted.Value.ToString(), ValueOf(step.Next, wanted.Name));
        SameCommand(c.GetProperty("command"), step.Command);
        Assert.Equal(c.GetProperty("status").GetString(), step.Status);
        if (c.TryGetProperty("notes", out JsonElement notes)) Assert.Equal(notes.EnumerateArray().Select(n => n.GetByte()), step.Notes);
        if (c.TryGetProperty("range", out JsonElement range)) Assert.Equal(SelectionOf(range), step.Next.Range());
    }

    [Fact]
    [Trait("Tracker", "U-14")]
    public void The_status_line_and_the_words_of_a_screen_reader()
    {
        TrackerModule module = ModuleOf("grid", "it");
        foreach (JsonElement c in Grid.Value.GetProperty("status").EnumerateArray())
        {
            TrackerGridModel state = StateOf(c.GetProperty("start"));
            Assert.StartsWith(c.GetProperty("spoken").GetString()!, state.Spoken(module), StringComparison.Ordinal);
            Assert.StartsWith(c.GetProperty("begins").GetString()!, state.Status(module), StringComparison.Ordinal);
        }
    }

    [Fact]
    [Trait("Tracker", "U-14")]
    public void Every_letter_of_every_format_has_help_or_says_that_it_is_none()
    {
        foreach (TrackerFormat format in Enum.GetValues<TrackerFormat>())
        {
            foreach (char letter in "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ#\\") Assert.True(TrackerCells.LetterHelp(format, letter).Length > 10, $"{format} {letter}");
        }

        Assert.Equal("MOD has no effect Z.", TrackerCells.LetterHelp(TrackerFormat.Mod, 'Z'));
    }

    [Fact]
    [Trait("Tracker", "U-01")]
    public void A_place_has_a_box_and_a_point_has_a_place()
    {
        foreach (JsonElement c in Grid.Value.GetProperty("layout").EnumerateArray())
        {
            TrackerGridLayout l = new(
                c.GetProperty("fontSize").GetDouble(), c.GetProperty("charWidth").GetDouble(), c.GetProperty("rows").GetInt32(), c.GetProperty("channels").GetInt32(),
                c.TryGetProperty("wideInstruments", out JsonElement wide) && wide.GetBoolean());
            Assert.Equal(c.GetProperty("rowHeight").GetDouble(), l.RowHeight);
            Assert.Equal(c.GetProperty("width").GetDouble(), l.Width);
            foreach (double[] b in c.GetProperty("boxes").EnumerateArray().Select(b => b.Deserialize<double[]>()!))
            {
                TrackerGridPlace place = new((int)b[0], (int)b[1], (TrackerColumn)(int)b[2]);
                Assert.Equal(new TrackerGridBox(b[3], b[4], b[5], b[6]), l.BoxOf(place));
                Assert.Equal(place, l.PlaceAt(b[3], b[4]));
            }

            foreach (double[] p in c.GetProperty("points").EnumerateArray().Select(p => p.Deserialize<double[]>()!))
            {
                Assert.Equal(new TrackerGridPlace((int)p[2], (int)p[3], (TrackerColumn)(int)p[4]), l.PlaceAt(p[0], p[1]));
            }
        }
    }

    [Fact]
    [Trait("Tracker", "U-15")]
    public void Every_key_of_the_corpus_means_what_it_says()
    {
        foreach (string[] k in Read("keys.json").GetProperty("keys").EnumerateArray().Select(k => k.Deserialize<string[]>()!))
        {
            TrackerChord chord = new(k[1], k[2], k[3].Contains('c', StringComparison.Ordinal), k[3].Contains('s', StringComparison.Ordinal), k[3].Contains('a', StringComparison.Ordinal));
            TrackerKeyMeaning m = TrackerKeys.Meaning(chord, k[0], Enum.Parse<TrackerColumn>(k[4], ignoreCase: true));
            string means = m.Command.Length > 0 ? m.Command : m.Piano >= 0 ? $"piano {m.Piano}" : m.Character != '\0' ? $"type {m.Character}" : "nothing";
            Assert.True(k[5] == means, $"{k[0]}: {k[3]} {k[2]} in {k[4]} is {means}, not {k[5]}");
        }
    }

    [Fact]
    [Trait("Tracker", "U-15")]
    public void No_key_starts_two_commands_and_none_belongs_to_Windows_or_a_browser()
    {
        foreach (string scheme in TrackerKeys.Schemes)
        {
            Assert.Empty(TrackerKeys.Clashes(scheme));
            Assert.Empty(TrackerKeys.Rows.SelectMany(r => TrackerKeys.KeysOf(r, scheme).Split(' ')).Intersect(TrackerKeys.Forbidden));
        }

        Assert.Equal(["Delete: record and clear"], TrackerKeys.Clashes("ample", new Dictionary<string, string> { ["record"] = "Delete" }));
    }

    [Fact]
    [Trait("Tracker", "U-21")]
    public void The_table_of_commands_is_the_corpus_and_has_every_operation()
    {
        JsonElement menu = Read("menu.json");
        static string Line(TrackerField f)
        {
            string range = f.Min is null ? "" : FormattableString.Invariant($"{f.Min}..{f.Max}");
            return string.Join('|', f.Name, f.Title, f.Kind, range, f.Default, f.Choices);
        }

        Assert.Equal(
            menu.GetProperty("commands").EnumerateArray().Select(c => string.Join('\n', [.. Texts(c, "op", "menu", "title", "help"), .. Lines(c)])),
            TrackerCommandTable.Commands.Select(c => string.Join('\n', [c.Op, c.Menu, c.Title, c.Help, .. c.Fields.Select(Line)])));
        Assert.Equal(
            menu.GetProperty("panels").EnumerateArray().Select(p => string.Join('\n', [.. Texts(p, "place", "op", "key", "byWord"), .. Lines(p)])),
            TrackerCommandTable.Panels.Select(p => string.Join('\n', [p.Place, p.Op, p.Key, p.ByWord.ToString(), .. p.Fields.Select(Line)])));
        string[] all = [.. typeof(TrackerEditCommand).GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonDerivedTypeAttribute), false)
            .Cast<System.Text.Json.Serialization.JsonDerivedTypeAttribute>().Select(a => (string)a.TypeDiscriminator!)];
        Assert.Equal(all.Order(StringComparer.Ordinal), TrackerCommandTable.Commands.Select(c => c.Op).Order(StringComparer.Ordinal));

        static IEnumerable<string> Texts(JsonElement from, params string[] names) => names.Select(n => from.GetProperty(n).ToString());
        static IEnumerable<string> Lines(JsonElement from) => from.GetProperty("fields").EnumerateArray().Select(f => f.GetString()!);
    }

    [Fact]
    [Trait("Tracker", "U-21")]
    public void Every_entry_of_the_menu_makes_a_command_that_the_core_reads()
    {
        TrackerCommandContext context = new(new TrackerGridModel());
        foreach (TrackerCommandInfo info in TrackerCommandTable.Commands.Where(c => c.Op is not ("set-many" or "find-replace")))
        {
            Dictionary<string, string> values = info.Fields.Where(f => f.Type == "path").ToDictionary(f => f.Name, _ => "samples/one.wav");
            TrackerEditCommand? command = TrackerCommands.Make(info.Op, context, values, out string? problem);
            Assert.True(command is not null, $"{info.Op}: {problem}");
        }
    }

    [Fact]
    [Trait("Tracker", "U-21")]
    public void What_a_dialog_and_a_panel_make()
    {
        foreach (JsonElement c in Commands.Value.GetProperty("make").EnumerateArray())
        {
            TrackerEditCommand? made = TrackerCommands.Make(
                c.GetProperty("op").GetString()!, new TrackerCommandContext(new TrackerGridModel()), c.GetProperty("values").Deserialize<Dictionary<string, string>>()!, out string? problem,
                c.TryGetProperty("before", out JsonElement before) ? before.Deserialize<Dictionary<string, string>>() : null);
            Assert.Equal(c.GetProperty("problem").GetString(), problem);
            SameCommand(c.GetProperty("command"), made);
        }

        TrackerModule module = Song();
        foreach (JsonElement c in Commands.Value.GetProperty("panels").EnumerateArray())
        {
            TrackerEditCommand? made = TrackerCommands.SetValue(
                module, c.GetProperty("place").GetString()!, c.GetProperty("number").GetInt32(), c.GetProperty("field").GetString()!, c.GetProperty("text").GetString()!, out string? problem);
            Assert.Equal(c.GetProperty("problem").GetString(), problem);
            SameCommand(c.GetProperty("command"), made);
        }
    }

    [Theory]
    [InlineData("song", 0)]
    [InlineData("channel", 1)]
    [InlineData("pattern", 0)]
    [InlineData("sequence", 0)]
    [InlineData("sample", 1)]
    [Trait("Tracker", "U-21")]
    public void Every_value_of_a_panel_is_one_that_its_field_takes(string place, int number)
    {
        TrackerModule module = Song();
        IReadOnlyDictionary<string, string> values = TrackerPanelValues.Of(module, place, number);
        foreach (TrackerField field in TrackerCommandTable.Panel(place).Fields)
        {
            TrackerCommands.SetValue(module, place, number, field.Name, values[field.Name], out string? problem);
            Assert.True(problem is null, $"{field.Name} {values[field.Name]}: {problem}");
        }
    }

    [Fact]
    [Trait("Tracker", "U-16")]
    [Trait("Tracker", "U-19")]
    public void The_question_before_rows_go_away_and_what_nothing_uses()
    {
        TrackerModule module = Song();
        foreach (JsonElement c in Commands.Value.GetProperty("resize").EnumerateArray())
        {
            Assert.Equal(
                c.GetProperty("question").GetString(),
                TrackerCommands.ResizeQuestion(module, c.GetProperty("pattern").GetInt32(), c.GetProperty("rows").GetInt32(), c.GetProperty("where").GetString()!));
        }

        JsonElement wanted = Commands.Value.GetProperty("unused");
        TrackerUnused unused = TrackerCommands.Unused(module);
        Assert.Equal(Numbers(wanted, "patterns"), unused.Patterns);
        Assert.Equal(Numbers(wanted, "samples"), unused.Samples);
        Assert.Equal(Numbers(wanted, "instruments"), unused.Instruments);
        Assert.Equal(wanted.GetProperty("orders").GetInt32(), unused.Orders);
    }

    [Fact]
    [Trait("Tracker", "U-13")]
    public void What_to_find_and_what_a_found_cell_gets()
    {
        TrackerModule module = Song();
        foreach (JsonElement c in Commands.Value.GetProperty("find").EnumerateArray())
        {
            string[] b = c.GetProperty("boxes").Deserialize<string[]>()!;
            TrackerFind? find = TrackerFindText.Find(b[0], b[1], b[2], b[3], out string? problem);
            Assert.Equal(c.GetProperty("problem").GetString(), problem);
            Assert.Equal(c.GetProperty("find").Deserialize<TrackerFind>(Web), find);
            if (find is null) continue;
            Assert.Equal(c.GetProperty("cells").Deserialize<int[][]>()!.Select(p => (p[0], p[1], p[2])), TrackerFindText.Matches(module, find));
        }

        foreach (JsonElement c in Commands.Value.GetProperty("replace").EnumerateArray())
        {
            string[] b = c.GetProperty("boxes").Deserialize<string[]>()!;
            TrackerReplace? replace = TrackerFindText.Replace(b[0], b[1], b[2], b[3], TrackerFormat.It, out string? problem);
            Assert.Equal(c.GetProperty("problem").GetString(), problem);
            Assert.Equal(c.GetProperty("replace").Deserialize<TrackerReplace>(Web), replace);
        }
    }

    [Fact]
    [Trait("Tracker", "U-20")]
    public void Loops_zero_crossings_the_view_and_envelope_points()
    {
        JsonElement wave = Commands.Value.GetProperty("wave");
        foreach (JsonElement c in wave.GetProperty("loop").EnumerateArray())
        {
            TrackerWaveModel view = TrackerWaveModel.Whole(c.GetProperty("frames").GetInt32(), 100);
            (int start, int end) = view.Drag(
                c.GetProperty("start").GetInt32(), c.GetProperty("end").GetInt32(), Enum.Parse<TrackerLoopHandle>(c.GetProperty("handle").GetString()!, true), c.GetProperty("frame").GetInt32());
            Assert.Equal(Numbers(c, "to"), new[] { start, end });
        }

        foreach (JsonElement c in wave.GetProperty("snap").EnumerateArray())
        {
            Assert.Equal(
                c.GetProperty("to").GetInt32(),
                TrackerWaveModel.SnapToZero(
                    c.GetProperty("data").Deserialize<short[]>()!, c.GetProperty("channels").GetInt32(), c.GetProperty("frame").GetInt32(), c.GetProperty("within").GetInt32()));
        }

        foreach (JsonElement c in wave.GetProperty("view").EnumerateArray())
        {
            TrackerWaveModel view = TrackerWaveModel.Whole(c.GetProperty("frames").GetInt32(), c.GetProperty("width").GetDouble());
            foreach (JsonElement one in c.GetProperty("do").EnumerateArray()) view = one[0].GetString() == "zoom" ? view.Zoom(one[1].GetDouble(), one[2].GetDouble()) : view.From(one[1].GetDouble());
            Assert.Equal(c.GetProperty("first").GetDouble(), view.First);
            Assert.Equal(c.GetProperty("perPixel").GetDouble(), view.PerPixel);
            foreach (JsonElement at in c.GetProperty("at").EnumerateArray()) Assert.Equal(at[1].GetInt32(), view.FrameAt(at[0].GetDouble()));
        }

        foreach (JsonElement c in wave.GetProperty("point").EnumerateArray())
        {
            ImmutableArray<EnvelopePoint> points = [.. c.GetProperty("points").Deserialize<int[][]>()!.Select(p => new EnvelopePoint(p[0], p[1]))];
            EnvelopePoint to = TrackerWaveModel.DragPoint(
                points, c.GetProperty("index").GetInt32(), c.GetProperty("tick").GetInt32(), c.GetProperty("value").GetInt32(), c.GetProperty("low").GetInt32(), c.GetProperty("high").GetInt32());
            Assert.Equal(Numbers(c, "to"), new[] { to.Tick, to.Value });
        }
    }

    [Fact]
    [Trait("Tracker", "U-07")]
    public void The_row_that_is_heard()
    {
        JsonElement f = Commands.Value.GetProperty("follow");
        int rate = f.GetProperty("rate").GetInt32();
        TrackerRowTime[] rows = [.. f.GetProperty("rows").Deserialize<int[][]>()!.Select(r => new TrackerRowTime(r[0], r[1], r[2], r[3], 0, r[4], r[5]))];
        foreach (JsonElement at in f.GetProperty("at").EnumerateArray())
        {
            int index = TrackerFollow.IndexAt(rows, at.GetProperty("frame").GetInt64());
            Assert.Equal(at.GetProperty("index").GetInt32(), index);
            if (index >= 0) Assert.Equal(at.GetProperty("late").GetInt32(), TrackerFollow.TicksLate(rows, index, at.GetProperty("frame").GetInt64(), rate));
        }

        foreach (long[] one in f.GetProperty("frameOf").Deserialize<long[][]>()!) Assert.Equal(one[2], TrackerFollow.FrameOf(rows, (int)one[0], (int)one[1]));
        foreach (long[] one in f.GetProperty("next").Deserialize<long[][]>()!) Assert.Equal(one[3], TrackerFollow.NextFrame(rows, one[0], (int)one[1], (int)one[2]));
    }

    [Fact]
    [Trait("Tracker", "U-18")]
    public void The_lines_of_the_block_follow_a_channel_or_an_instrument()
    {
        foreach (JsonElement c in Commands.Value.GetProperty("blockFollow").EnumerateArray())
        {
            string[] song = (c.TryGetProperty("song", out JsonElement own) ? own : Commands.Value.GetProperty("song")).Deserialize<string[]>()!;
            string text = string.Join('\n', song);
            string[] Named(string kind) => c.TryGetProperty("names", out JsonElement names) && names.TryGetProperty(kind, out JsonElement list) ? list.Deserialize<string[]>()! : [];
            string[] channels = Named("channels") is { Length: > 0 } written ? written : [.. Enumerable.Repeat(string.Empty, c.GetProperty("channels").GetInt32())];
            TrackerModule module = new()
            {
                Channels = [.. channels.Select(n => new TrackerChannel(n))],
                Instruments = [.. Named("instruments").Select(n => TrackerInstrument.Empty with { Name = n })],
                Samples = [.. Named("instruments").Select(n => TrackerSample.Empty with { Name = n })],
                Sequences = [.. Named("sequences").Select(n => new TrackerSequence(n, [], 0, 1_250_000, 6))],
            };
            if (c.TryGetProperty("instruments", out _))
            {
                // the cells name instruments, so there is at least one
                module = module with
                {
                    Profile = module.Profile with { InstrumentMode = true },
                    Instruments = module.Instruments.Length > 0 ? module.Instruments : [TrackerInstrument.Empty],
                };
            }

            string made = TrackerBlockFollow.Numbers(TrackerEditCommand.FromJson(c.GetProperty("command").GetRawText()), module) is { } n
                ? TrackerEdit.Patched(text, TrackerBlockFollow.Patches(text, 1, n)) : text;
            int[] gone = Numbers(c, "gone");
            IEnumerable<string> wanted = song.Select((l, i) => c.GetProperty("lines").TryGetProperty(
                i.ToString(System.Globalization.CultureInfo.InvariantCulture), out JsonElement other) ? other.GetString()! : l)
                .Where((_, i) => !gone.Contains(i));
            Assert.Equal(string.Join('\n', wanted), made);
        }
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [Trait("Tracker", "U-18")]
    public void A_source_in_a_song_is_a_text_of_its_own(string end)
    {
        JsonElement e = Commands.Value.GetProperty("embedded");
        string song = string.Join(end, e.GetProperty("song").Deserialize<string[]>()!);
        EmbeddedText part = EmbeddedText.Find(song, e.GetProperty("header").GetInt32(), "source")!;
        Assert.Equal(e.GetProperty("text").GetString(), part.Text);
        Assert.Equal(e.GetProperty("firstLine").GetInt32(), part.FirstLine);
        foreach (JsonElement p in e.GetProperty("patches").EnumerateArray())
        {
            TextPatch patch = new(p.GetProperty("start").GetInt32(), p.GetProperty("length").GetInt32(), p.GetProperty("replacement").GetString()!);
            string[] lines = TrackerEdit.Patched(song, part.ToSong([patch])).Split(end);
            Assert.Equal(p.GetProperty("gives").GetString(), lines[p.GetProperty("line").GetInt32()]);
            Assert.DoesNotContain(lines, l => l.Contains('\r', StringComparison.Ordinal) || l.Contains('\n', StringComparison.Ordinal));
        }

        Assert.Null(EmbeddedText.Find(song, 1, "sequence"));
    }

    [Fact]
    [Trait("Tracker", "U-04")]
    [Trait("Tracker", "U-10")]
    [Trait("Tracker", "U-16")]
    [Trait("Tracker", "U-18")]
    public void An_edit_changes_the_module_its_fill_lines_and_the_block_in_one_step()
    {
        JsonElement all = Commands.Value.GetProperty("document");
        string host = string.Join('\n', all.GetProperty("song").Deserialize<string[]>()!);
        BuildFiles files = BuildFiles.Of(TrackerSongs.Folder, null);
        TrackerSampleSource samples = TrackerFiles.SampleSource(TrackerSongs.Folder, "");
        BlockNode block = TrackerSongs.Block();
        block.Line = all.GetProperty("header").GetInt32();
        foreach (JsonElement c in all.GetProperty("cases").EnumerateArray())
        {
            TrackerDocument document = TrackerDocument.OfBlock(host, block, files, CancellationToken.None)!;
            TrackerDocumentEdit edit = document.Apply(TrackerEditCommand.FromJson(c.GetProperty("command").GetRawText()), samples);
            Assert.Equal(c.GetProperty("problem").GetString(), edit.Problem);
            if (edit.Problem is not null)
            {
                Assert.Empty(edit.Patches);
                continue;
            }

            string text = document.Patched(edit.Patches);
            TrackerModule after = TrackerDocument.OfBlock(text, block, files, CancellationToken.None)!.Module!;
            Assert.Equal(c.GetProperty("names").Deserialize<string[]>()!, after.Channels.Select(x => x.Name));
            foreach (JsonElement cell in c.GetProperty("cells").EnumerateArray())
            {
                Assert.Null(CellCodec.ReadCell(cell[3].GetString()!, TrackerFormat.It, out TrackerCell wanted));
                Assert.Equal(wanted, TrackerCells.At(after, cell[0].GetInt32(), cell[1].GetInt32(), cell[2].GetInt32()));
            }

            foreach (JsonElement line in c.GetProperty("lines").EnumerateArray()) Assert.Contains(line.GetString()!, text.Split('\n'));
            foreach (JsonElement part in c.GetProperty("holds").EnumerateArray()) Assert.Contains(part.GetString()!, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    [Trait("Tracker", "U-11")]
    public void A_copy_comes_back_as_it_was_and_a_hostile_clipboard_is_refused()
    {
        TrackerModule module = ModuleOf("grid", "it");
        TrackerGridModel state = new() { Selection = new TrackerSelection(0, 0, 1, TrackerColumn.Note, 8, 3, TrackerColumn.Param) };
        foreach (string text in new[] { TrackerClipboard.Copy(state, module), TrackerClipboard.CopyForOpenMpt(state, module) })
        {
            TrackerCellBlock block = TrackerClipboard.Read(text, TrackerFormat.It, out _)!;
            Assert.Equal((9, 3), (block.Rows, block.Channels));
            for (int i = 0; i < block.Cells.Count; i++) Assert.Equal(TrackerCells.At(module, 0, i / 3, (i % 3) + 1), block.Cells[i]);
        }

        Assert.Null(TrackerClipboard.Read(new string('x', 10_000_000), TrackerFormat.It, out string? problem));
        Assert.Equal("The text on the clipboard is too long for cells.", problem);
        TrackerCellBlock? wide = TrackerClipboard.Read("ModPlug Tracker  IT\r\n" + string.Concat(Enumerable.Repeat("|C-501......", 2000)), TrackerFormat.It, out _);
        Assert.True(wide is null || wide.Channels <= 128);
    }

    private static TrackerGridStep Do(TrackerGridModel s, TrackerModule m, JsonElement a)
    {
        string what = a[0].GetString()!;
        int N(int i) => a[i].GetInt32();
        TrackerGridUnit Unit() => Enum.Parse<TrackerGridUnit>(a[3].GetString()!, ignoreCase: true);
        TrackerRowTime Playing(int i) => new(0, a[i].GetProperty("order").GetInt32(), a[i].GetProperty("pattern").GetInt32(),
            a[i].GetProperty("row").GetInt32(), 0, a[i].GetProperty("speed").GetInt32(), 1250000);
        return what switch
        {
            "move" => new TrackerGridStep(s.Move(m, N(1), N(2), Unit())),
            "extend" => new TrackerGridStep(s.Extend(m, N(1), N(2), Unit())),
            "click" => new TrackerGridStep(s.Click(m, new TrackerGridPlace(N(1), N(2), (TrackerColumn)N(3)), a[4].GetBoolean())),
            "more" => new TrackerGridStep(s.SelectMore(m)),
            "follow" => new TrackerGridStep(s.Following(m, Playing(1))),
            "key" => s.PlayKey(m, N(1), a.GetArrayLength() > 2 ? N(2) : -1),
            "chord" => s.PlayChord(m, a[1].Deserialize<int[]>()!),
            "along" => s.PlayAlong(m, N(1), Playing(2), N(3)),
            "chordAlong" => s.PlayChordAlong(m, a[1].Deserialize<int[]>()!, Playing(2), N(3)),
            "end" => s.EndAlong(m, N(1), Playing(2), N(3)),
            "sign" => s.Sign(m, a[1].GetString() switch { "off" => TrackerNote.Off, "cut" => TrackerNote.Cut, _ => TrackerNote.Fade }),
            "type" => s.Type(m, a[1].GetString()![0]),
            "paste" => TrackerClipboard.Paste(s, m, a[1].GetString(), a[2].GetString()!),
            "overflow" => TrackerClipboard.PasteOverflow(s, m, a[1].GetString()),
            "action" => TrackerActions.Do(a[1].GetString()!, s, m) ?? throw new InvalidOperationException($"{a[1]} does nothing"),
            _ => throw new InvalidOperationException(what),
        };
    }

    [Fact]
    [Trait("Tracker", "S-UI-51")]
    public void What_Koda_is_told_about_a_place_in_a_pattern()
    {
        TrackerModule module = ModuleOf("grid", "it");
        foreach (JsonElement c in Read("koda.json").GetProperty("cases").EnumerateArray())
        {
            string id = c.GetProperty("id").GetString()!;
            TrackerGridModel state = StateOf(c.GetProperty("start"));
            Assert.Equal(c.GetProperty("place").GetString(), TrackerKoda.Place(id, module, state));
            if (c.TryGetProperty("begins", out JsonElement begins)) Assert.StartsWith(begins.GetString()!, TrackerKoda.Cells(id, module, state), StringComparison.Ordinal);
            else Assert.Equal(c.GetProperty("cells").GetString(), TrackerKoda.Cells(id, module, state));
        }

        KodaSubject about = TrackerKoda.Subject("bass", "song.amplet", "t", module, new TrackerGridModel());
        Assert.Equal("Looking at pattern 0, rows 0 to 15, channels 1 to 6 in t", about.Label);
        string asked = about.Ask("Write a bass for these rows");
        Assert.StartsWith("Write a bass for these rows\n\n(The person is looking at pattern 0, rows 0 to 15, channels 1 to 6 of the tracker block `t` in ./project/song.amplet.",
            asked, StringComparison.Ordinal);
        Assert.Contains("8  1 === | 2 F-4 12 p20", asked, StringComparison.Ordinal);
        Assert.Contains("the tracker file ./project/trackers/a.ampletracker", TrackerKoda.Subject("effect", "trackers/a.ampletracker", null, module,
            new TrackerGridModel()).Ask("?"), StringComparison.Ordinal);
    }

    private static TrackerGridModel StateOf(JsonElement start)
    {
        TrackerGridModel state = new();
        foreach (JsonProperty p in start.EnumerateObject())
        {
            JsonElement v = p.Value;
            state = p.Name switch
            {
                "order" => state with { Order = v.GetInt32() },
                "pattern" => state with { Pattern = v.GetInt32() },
                "row" => state with { Row = v.GetInt32() },
                "channel" => state with { Channel = v.GetInt32() },
                "column" => state with { Column = (TrackerColumn)v.GetInt32() },
                "nibble" => state with { Nibble = v.GetInt32() },
                "selection" => state with { Selection = SelectionOf(v) },
                "octave" => state with { Octave = v.GetInt32() },
                "editStep" => state with { EditStep = v.GetInt32() },
                "instrument" => state with { Instrument = v.GetInt32() },
                "record" => state with { Record = v.GetBoolean() },
                "follow" => state with { Follow = v.GetBoolean() },
                "keepTiming" => state with { KeepTiming = v.GetBoolean() },
                "wrapOrders" => state with { WrapOrders = v.GetBoolean() },
                "rowsShown" => state with { RowsShown = v.GetInt32() },
                "channelsShown" => state with { ChannelsShown = v.GetInt32() },
                _ => throw new InvalidOperationException(p.Name),
            };
        }

        return state;
    }

    private static string ValueOf(TrackerGridModel state, string name)
    {
        object? value = typeof(TrackerGridModel).GetProperty(char.ToUpperInvariant(name[0]) + name[1..])!.GetValue(state);
        return value is TrackerColumn column ? ((int)column).ToString(System.Globalization.CultureInfo.InvariantCulture) : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)!;
    }

    private static TrackerSelection SelectionOf(JsonElement s) => new(
        s.GetProperty("pattern").GetInt32(), s.GetProperty("row1").GetInt32(), s.GetProperty("channel1").GetInt32(), (TrackerColumn)s.GetProperty("column1").GetInt32(),
        s.GetProperty("row2").GetInt32(), s.GetProperty("channel2").GetInt32(), (TrackerColumn)s.GetProperty("column2").GetInt32());

    // lists in a command are compared by their text: two immutable arrays are only equal when they are the same one
    private static void SameCommand(JsonElement wanted, TrackerEditCommand? made) =>
        Assert.Equal(wanted.ValueKind == JsonValueKind.Null ? null : TrackerEditCommand.FromJson(wanted.GetRawText()).ToJson(), made?.ToJson());

    private static int[] Numbers(JsonElement from, string name) => from.GetProperty(name).Deserialize<int[]>()!;

    private static TrackerModule Song() => Parsed(string.Join('\n', Commands.Value.GetProperty("text").Deserialize<string[]>()!) + "\n");

    private static TrackerModule ModuleOf(string name, string format) =>
        Parsed(string.Join('\n', Grid.Value.GetProperty("texts").GetProperty(name).Deserialize<string[]>()!).Replace("format it", "format " + format, StringComparison.Ordinal) + "\n");

    private static TrackerModule Parsed(string text)
    {
        TrackerLoadResult load = TrackerFiles.TryLoadText(BuildFiles.Of(TrackerSongs.Folder, null), text, "", "t-samples", null, TrackerLimits.Default, CancellationToken.None);
        return load.Loaded?.Module ?? throw new InvalidOperationException(load.Message);
    }

    private static JsonElement Read(string file)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "tracker-ui", file)));
        return document.RootElement.Clone();
    }
}
