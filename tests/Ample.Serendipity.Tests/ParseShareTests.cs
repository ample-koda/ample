using System.IO;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// One knob write made the Studio parse the song 10 times (14 while it played): the parse that finds the uses, the Toolbox and the options of Pulse worked out the
/// note pipelines and the migration although they read only the shape, and the check and the read of the edit parsed the same text each. Each case counts the
/// parses that work out the pipelines (<see cref="ParseWork"/>).
/// </summary>
public sealed class ParseShareTests : IDisposable
{
    private const string Llama = "midi-clip n at 1 for 1 {\n  bars 1\n  notes 1:0:4:84:127\n}\n\ndelay-llama v at 1 for 1 {\n  gain -6 dB\n  from n.notes -> notes\n}\n";

    private readonly List<string> folders = [];

    private static string Song(int drive) =>
        "composition \"x\" { ample 3  tempo 120  master-seed 1 }\n\n"
        + "settings { pulse.come-in fade }\n\n"
        + "midi-clip a at 1 for 1 {\n  notes \"1:0:1:60:100 1:1:1:62:100\"\n}\n\n"
        + "midi-clip b at 2 for auto {\n  notes a.notes |> transpose(+3)\n}\n\n"
        + $"distortion d at 1 for 1 {{\n  drive {drive}\n}}\n";

    public void Dispose()
    {
        foreach (string folder in folders)
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private async Task<StudioSession> OpenAsync()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-parseshare-" + Guid.NewGuid().ToString("N")[..8]);
        folders.Add(folder);
        return await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot());
    }

    private static ParseWork Count()
    {
        ParseWork work = new();
        ParseWork.Current = work;
        return work;
    }

    [Fact]
    public async Task A_check_works_out_the_pipelines_once()
    {
        using StudioSession session = await OpenAsync();
        ParseWork work = Count();
        try
        {
            session.Check(Song(12));
            Assert.Equal(1, work.NoteFlows);   // the parse that looks for uses reads only the shape
        }
        finally
        {
            ParseWork.Current = null;
        }
    }

    [Fact]
    public async Task The_read_of_an_edit_takes_the_parse_of_the_check_of_the_same_text()
    {
        using StudioSession session = await OpenAsync();
        ParseWork work = Count();
        try
        {
            IReadOnlyList<Diagnostic> problems = session.Check(Song(13));
            AmpleDocument edit = session.ParseForEdit(Song(13));
            Assert.Equal(1, work.NoteFlows);
            Assert.Equal(problems.Count(d => d.Severity == Severity.Error), edit.Diagnostics.Count(d => d.Severity == Severity.Error));
            // another text is parsed again, and so is a new session layer of the observation options
            _ = session.ParseForEdit(Song(14));
            Assert.Equal(2, work.NoteFlows);
            session.ObservationSession = new Dictionary<string, string>(StringComparer.Ordinal) { ["logging.level"] = "info" };
            _ = session.ParseForEdit(Song(14));
            Assert.Equal(3, work.NoteFlows);
        }
        finally
        {
            ParseWork.Current = null;
        }
    }

    [Fact]
    public async Task A_shared_parse_ends_after_its_time()
    {
        using StudioSession session = await OpenAsync();
        session.ExpandedShare = TimeSpan.Zero;
        ParseWork work = Count();
        try
        {
            session.Check(Song(12));
            _ = session.ParseForEdit(Song(12));
            Assert.Equal(2, work.NoteFlows);
        }
        finally
        {
            ParseWork.Current = null;
        }
    }

    [Fact]
    public async Task The_options_of_Pulse_and_the_Toolbox_read_the_song_without_its_pipelines_or_its_migration()
    {
        using StudioSession session = await OpenAsync();
        string old = "composition \"x\" { ample 2  tempo 100  master-seed 1 }\n\nsettings { pulse.come-in fade }\n\n" + Llama;
        ParseWork work = Count();
        try
        {
            PulseOptions options = await session.PulseOptionsAsync(Song(12));
            Assert.Equal(PulseComeIn.Fade, options.ComeIn);
            _ = await session.PulseOptionsAsync(old);
            _ = session.ComponentCatalog(Song(12));
            _ = session.ComponentCatalog(old);
            Assert.Equal(0, work.NoteFlows);
            Assert.Equal(0, work.MigrationChecks);
        }
        finally
        {
            ParseWork.Current = null;
        }
    }
}
