using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Ample.Language;
using Ample.Testing;

namespace Ample.Cli.Tests;

/// <summary>The commands read a song with the rules of its project (its limits and capabilities), as every other host does.</summary>
public sealed class ProjectRulesTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-cli-rules-").FullName;
    private readonly string song;

    public ProjectRulesTests() => song = RuledProject.Create(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private static (int Code, string Output) Run(params string[] args)
    {
        using StringWriter output = new();
        int code = CliApplication.Run([.. args, "--spec", Path.Combine(RepoRoot.Folder, "spec"), "--docs", Path.Combine(RepoRoot.Folder, "docs")], output);
        return (code, output.ToString());
    }

    private static IEnumerable<(int Line, string Code, string Message)> Json(string output) =>
        [.. JsonDocument.Parse(output).RootElement.EnumerateArray().Select(d => (d.GetProperty("line").GetInt32(), d.GetProperty("code").GetString()!, d.GetProperty("message").GetString()!))];

    [Fact]
    public void Check_reports_what_the_project_does_not_allow()
    {
        (int code, string output) = Run("check", song, "--format", "json");
        Assert.Equal(1, code);
        Assert.Empty(RuledProject.Missing(Json(output)));

        RuledProject.WriteSettings(folder, string.Empty);
        Assert.Equal(0, Run("check", song).Code);   // the rules are the project's, not the language's
    }

    [Fact]
    public void Component_check_reads_a_song_with_the_rules_of_the_project()
    {
        (int code, string output) = Run("components", "check", song);
        Assert.Equal(1, code);
        foreach ((_, string problem, string says) in RuledProject.Problems)
        {
            Assert.Contains(problem, output, StringComparison.Ordinal);
            Assert.Contains(says, output, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_language_server_of_a_project_reads_its_rules_as_they_are_now()
    {
        SpecData spec = Ample.Docs.SpecRoot.At(RepoRoot.Folder).LoadSpecData();
        Func<string, ParseOptions> options = LspCommands.EditorOptions(folder, spec, () => null);
        IEnumerable<(int, string, string)> Problems() => Parser.Parse(RuledProject.Song, spec, options(RuledProject.Song)).Diagnostics.Select(d => (d.Line, d.Code, d.Message));

        Assert.Empty(RuledProject.Missing(Problems()));
        RuledProject.WriteSettings(folder, string.Empty);   // a hand edit while the editor is open
        Assert.Equal(RuledProject.Problems.Count, RuledProject.Missing(Problems()).Count);
        RuledProject.WriteSettings(folder, RuledProject.Rules);
        Assert.Empty(RuledProject.Missing(Problems()));
    }

    // the program itself, as an editor starts it
    [Fact]
    public async Task The_language_server_process_reports_the_same_problems()
    {
        ProcessStartInfo start = new("dotnet") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true };
        foreach (string a in new[] { Path.Combine(AppContext.BaseDirectory, "Ample.Cli.dll"), "lsp", "--app", RepoRoot.Folder, "--project", folder }) start.ArgumentList.Add(a);
        using Process server = Process.Start(start)!;
        using CancellationTokenSource limit = new(TimeSpan.FromMinutes(2));   // a server that never answers fails here instead of hanging
        try
        {
            async Task Send(object message)
            {
                byte[] body = JsonSerializer.SerializeToUtf8Bytes(message);
                await server.StandardInput.BaseStream.WriteAsync(Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n"), limit.Token);
                await server.StandardInput.BaseStream.WriteAsync(body, limit.Token);
                await server.StandardInput.BaseStream.FlushAsync(limit.Token);
            }

            async Task<JsonElement> Receive()
            {
                Stream from = server.StandardOutput.BaseStream;
                StringBuilder head = new();
                byte[] one = new byte[1];
                while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
                {
                    await from.ReadExactlyAsync(one, limit.Token);
                    head.Append((char)one[0]);
                }

                string length = head.ToString().Split("\r\n").Single(l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
                byte[] body = new byte[int.Parse(length["Content-Length:".Length..], CultureInfo.InvariantCulture)];
                await from.ReadExactlyAsync(body, limit.Token);
                return JsonDocument.Parse(body).RootElement.Clone();
            }

            await Send(new { jsonrpc = "2.0", id = 1, method = "initialize", @params = new { capabilities = new { } } });
            await Send(new
            {
                jsonrpc = "2.0",
                method = "textDocument/didOpen",
                @params = new { textDocument = new { uri = "file:///song.amplet", languageId = "amplet", version = 1, text = RuledProject.Song } },
            });
            JsonElement answer;
            do answer = await Receive();
            while (!(answer.TryGetProperty("method", out JsonElement m) && m.GetString() == "textDocument/publishDiagnostics"));
            Assert.Empty(RuledProject.Missing(answer.GetProperty("params").GetProperty("diagnostics").EnumerateArray().Select(d => (
                d.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32() + 1, d.GetProperty("code").GetString()!, d.GetProperty("message").GetString()!))));
        }
        finally
        {
            if (!server.HasExited) server.Kill(entireProcessTree: true);
        }
    }

    // the library was opened for each parse, so for each key: the server asks its keeper, and only for a component that is not in the project
    [Fact]
    public void The_language_server_asks_for_the_library_only_when_the_project_has_no_such_component()
    {
        SpecData spec = Ample.Docs.SpecRoot.At(RepoRoot.Folder).LoadSpecData();
        int asked = 0;
        Func<string, ParseOptions> options = LspCommands.EditorOptions(folder, spec, () => { asked++; return null; });
        for (int i = 0; i < 3; i++) _ = options(RuledProject.Song);
        Assert.Equal(0, asked);
        _ = options("composition \"x\" { ample 3  tempo 120  master-seed 1 }\n\nimport \"not-in-the-project\"\n");
        Assert.True(asked > 0);
    }

    [Theory]
    [InlineData("build")]
    [InlineData("detach")]
    public void A_build_of_an_import_and_plain_notes_are_held_to_the_rules_too(string what)
    {
        string outer = Path.Combine(folder, "outer.amplet"), wav = Path.Combine(folder, "o.wav");
        File.WriteAllText(outer, RuledProject.Importing);
        string[] command = what == "build" ? ["build", outer, "--out", wav] : ["bake-notes", song, RuledProject.Clip, "--detach"];
        (int code, string output) = Run(command);
        Assert.NotEqual(0, code);
        Assert.Contains("clock", output, StringComparison.Ordinal);
        Assert.Contains("disabled by project policy", output, StringComparison.Ordinal);
        Assert.False(File.Exists(wav));

        RuledProject.WriteSettings(folder, string.Empty);
        (code, output) = Run(command);
        Assert.True(code == 0, output);
        if (what == "build") Assert.True(File.Exists(wav));
    }

    // a clip on one line: the command wrote the notes over the rest of the line, and the song no longer loaded
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Notes_of_a_clip_on_one_line_are_written_and_the_song_still_loads(bool detach)
    {
        RuledProject.WriteSettings(folder, string.Empty);
        string line = Path.Combine(folder, "line.amplet");
        File.WriteAllText(line, "composition \"x\" { ample 4  tempo 120  master-seed 1 }\nmidi-clip a at 1 for 1 { notes 1:0:1:60:100 1:1:1:62:100 }\n"
            + "midi-clip b { notes a.notes |> transpose(+3); bars 1; sustain 64 }\n");
        (int code, string output) = detach ? Run("bake-notes", line, "b", "--detach") : Run("bake-notes", line, "b");
        Assert.True(code == 0, output);
        string text = File.ReadAllText(line);
        Assert.Contains("1:0:1:63:100", text, StringComparison.Ordinal);
        Assert.Contains("sustain 64", text, StringComparison.Ordinal);
        (code, output) = Run("check", line);
        Assert.True(code == 0, output);
        Assert.Contains("0 error(s)", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Baking_notes_does_not_run_what_the_project_does_not_allow()
    {
        (int code, string output) = Run("bake-notes", song, RuledProject.Clip);
        Assert.NotEqual(0, code);
        Assert.Contains("`clock` is disabled by project policy", output, StringComparison.Ordinal);
        Assert.Equal(RuledProject.Song, File.ReadAllText(song));

        RuledProject.WriteSettings(folder, string.Empty);
        (code, output) = Run("bake-notes", song, RuledProject.Clip);
        Assert.True(code == 0, output);
    }
}
