using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Ample.Docs;
using Ample.Language;
using Xunit.Abstractions;

namespace Ample.Serendipity.Tests;

/// <summary>Perf quick wins: the parameter help reads the call off the UI thread and drops a stale answer; the card faces are made once per parse.</summary>
[Collection("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)")]
public sealed class StudioQuickPerfTests(ITestOutputHelper output)
{
    private static readonly string Root = FindRoot();
    private static readonly SpecData Spec = SpecRoot.At(Root).LoadSpecData();

    private const string Helper = "\nhelper canonVoice(Notes source, Interval by, Duration delay = 2bars) -> Notes {\n  source |> transpose(by) |> shift(delay)\n}\n\n"
        + "midi-clip theme at 1 for auto {\n  notes \"1:0:1:60:100 1:1:1:62:100\"\n}\n\nmidi-clip lead at 2 for auto {\n  notes theme.notes |> canonVoice(+7st)\n}\n";

    private static readonly string Song = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n" + Helper;

    private static string FindRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    private static string BigSong() =>
        File.ReadAllText(Path.Combine(Root, "made", "meowtal-kombat", "song", "amplet", "2-meowtal-kombat.amplet")).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static (CodeEditor Editor, Window Window) Editor(string text)
    {
        // the Studio's UI thread has the dispatcher's context, so the code after an await comes back to it; the test thread gets the same
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        CodeEditor editor = new() { Assist = new SongLanguage(Spec, t => Parser.Parse(t, Spec)) };
        Window win = new() { Width = 700, Height = 500, Content = editor };
        win.Show();
        editor.Text = text;
        editor.Editor.CaretOffset = text.IndexOf("canonVoice(+7st)", StringComparison.Ordinal) + "canonVoice(".Length;
        return (editor, win);
    }

    private static void Await(Task task)
    {
        WpfThread.PumpUntil(() => task.IsCompleted, leastMs: 0);
        task.GetAwaiter().GetResult();
    }

    [Fact]
    public void A_parameter_help_read_while_the_caret_left_the_line_is_dropped_and_one_that_still_fits_is_shown()
    {
        WpfThread.Run(() =>
        {
            (CodeEditor stale, Window first) = Editor(Song);
            try
            {
                stale.AfterSignatureRead = () => stale.Editor.CaretOffset = 0;   // the caret went to line 1 while the call was read
                Await(stale.ShowSignatureAsync());
                Assert.Null(stale.SignatureShown);
            }
            finally
            {
                first.Close();
            }

            (CodeEditor fits, Window second) = Editor(Song);
            try
            {
                Await(fits.ShowSignatureAsync());
                Assert.NotNull(fits.SignatureShown);
            }
            finally
            {
                second.Close();
            }
        });
    }

    [RepoFileFact("made/meowtal-kombat/song/amplet/2-meowtal-kombat.amplet")]
    public void A_parameter_help_on_a_big_song_takes_the_parse_off_the_ui_thread()
    {
        string text = BigSong() + Helper;
        WpfThread.Run(() =>
        {
            (CodeEditor editor, Window win) = Editor(text);
            try
            {
                TextLocationOf(editor, out int line, out int col);
                SongLanguage cold = new(Spec, t => Parser.Parse(t, Spec));
                Stopwatch before = Stopwatch.StartNew();
                _ = cold.Signature(text, line, col);   // what the UI thread did before: the whole parse
                before.Stop();
                Stopwatch after = Stopwatch.StartNew();
                Task asked = editor.ShowSignatureAsync();   // the UI thread's part now: up to the first await
                after.Stop();
                Await(asked);
                Assert.NotNull(editor.SignatureShown);
                output.WriteLine($"PERF-SIGNATURE lines {text.Count(c => c == '\n')} ui-thread before {before.Elapsed.TotalMilliseconds:F1} ms, after {after.Elapsed.TotalMilliseconds:F1} ms");
            }
            finally
            {
                win.Close();
            }
        });
    }

    private static void TextLocationOf(CodeEditor editor, out int line, out int col)
    {
        ICSharpCode.AvalonEdit.Document.TextLocation at = editor.Editor.Document.GetLocation(editor.Editor.CaretOffset);
        (line, col) = (at.Line, at.Column);
    }

    [RepoFileFact("made/meowtal-kombat/song/amplet/2-meowtal-kombat.amplet")]
    public async Task A_keystroke_keeps_the_card_faces_until_its_parse_lands()
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-faces-" + Guid.NewGuid().ToString("N")[..8]);
        using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
        string text = BigSong();
        WpfThread.Run(() =>
        {
            SongDocument doc = new(session, Path.Combine(project, "big.amplet"), text);
            WpfThread.PumpUntil(() => doc.Parsed is not null, leastMs: 0);
            List<GraphNode> nodes = [.. doc.Parsed!.Blocks.Select(b => new GraphNode(b.Name, b.Type, 0, 0, b.Line, true, [], [], []))];
            Stopwatch made = Stopwatch.StartNew();
            foreach (GraphNode node in nodes) _ = doc.CardFaceOf(node);
            made.Stop();
            Assert.Equal(1, doc.CardFacesMade);

            AmpleDocument parsed = doc.Parsed!;
            doc.RestoreText(text + "\n# a keystroke\n", "Type");   // Revision moves at once, the parse comes later
            Assert.Same(parsed, doc.Parsed);
            Stopwatch kept = Stopwatch.StartNew();
            foreach (GraphNode node in nodes) _ = doc.CardFaceOf(node);
            kept.Stop();
            Assert.Equal(1, doc.CardFacesMade);   // the same parse: the faces are kept

            WpfThread.PumpUntil(() => !ReferenceEquals(parsed, doc.Parsed), leastMs: 0);
            _ = doc.CardFaceOf(nodes[0]);
            Assert.Equal(2, doc.CardFacesMade);   // a new parse: made again
            output.WriteLine($"PERF-FACES blocks {nodes.Count}: all faces made {made.Elapsed.TotalMilliseconds:F1} ms (before: at every keystroke), kept {kept.Elapsed.TotalMilliseconds:F2} ms");
        });
    }
}
