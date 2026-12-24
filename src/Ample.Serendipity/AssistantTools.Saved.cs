using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Plugins;
using Ample.Storage.History;
using Ample.Storage.Projects;

namespace Ample.Serendipity;

/// <summary>
/// <c>ample_revisions</c> lists the saved points of the project (read only), while source control is on for it.
/// <c>ample_faer_status</c> asks the person's own Faer machine what it offers; the address,
/// the certificate and the token come from this machine's Faer profile, never from a project, and the token is not part of any answer. It starts no job.
/// </summary>
public sealed partial class AssistantTools
{
    /// <summary>Asks Faer for its status, or null when this machine has no Faer profile (the tests answer themselves).</summary>
    public Func<CancellationToken, Task<string?>> FaerStatus { get; set; } = async cancellationToken =>
    {
        if (FaerProfile.LoadLocal() is not { } profile) return null;
        using FaerClient client = profile.CreateClient();
        JsonElement status = await client.StatusAsync(cancellationToken).ConfigureAwait(false);
        return status.GetRawText();
    };

    /// <summary>Gets or sets the choices of this computer about source control; a test gives its own folder.</summary>
    internal SourceControlChoices SourceControlChoices { get; set; } = new(AmpleHome.DefaultPath());

    // the assistant sees what the person sees: no saved points while source control is off. Asked at every call, because it can change during a conversation.
    // These tools read AMPLE's own history, so another system does not open them.
    private string? SavedPointsOff(string projectRoot)
    {
        SourceControlProject project = new(new PhysicalFileSystem(), new SystemClock(), projectRoot, _ => throw new NotSupportedException(), () => null, OnServer: false);
        SourceControlState state = SourceControlProviders.Shipped.StateOf(SourceControlChoices.Read(projectRoot), project);
        return state.Provider?.Id == AmpleSourceControl.ProviderId ? null : "Source control is off for this project, so there are no saved points to read. The person can turn it on in the Studio.";
    }

    private static IEnumerable<JsonObject> SavedTools() =>
    [
        Tool("ample_revisions", "The saved points of the project, newest first, with the files each one changed.", ("count", "string", "How many (20).", false)),
        Tool("ample_faer_status", "What the person's own Faer machine offers now (song, voice and stem models). Read only; it starts nothing."),
    ];

    private string? CallSavedTool(string name, JsonObject arguments) => name switch
    {
        "ample_revisions" => Revisions(int.TryParse(arguments["count"]?.ToString(), out int count) ? count : 20),
        "ample_faer_status" => AskFaer(),
        _ => null,
    };

    private string Revisions(int count)
    {
        if (assetRoot is null) throw new ArgumentException("The project is not known here.");
        if (SavedPointsOff(assetRoot) is { } off) return off;
        string folder = Path.Combine(assetRoot, ProjectLayout.AmpleFolder);
        foreach (string path in (string[])[folder, Path.Combine(folder, "history.db")])
        {
            if ((File.Exists(path) || Directory.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new ArgumentException("The history folder has a link in it.");
        }

        try
        {
            IReadOnlyList<PeekedRevision> found = HistoryPeek.Newest(assetRoot, count);
            if (found.Count == 0) return "The project has no saved points yet.";
            StringBuilder answer = new();
            foreach (PeekedRevision r in found)
            {
                answer.AppendLine($"{r.At}  {r.Kind}: {r.Message}");
                answer.AppendLine("    " + (r.Changed.Count == 0 ? "no file changed" : string.Join(", ",
                    r.Changed.Take(12)) + (r.Changed.Count > 12 ? $" and {r.Changed.Count - 12} more" : string.Empty)));
            }

            return answer.ToString();
        }
        catch (Exception exception) when (exception is Microsoft.Data.Sqlite.SqliteException or JsonException)
        {
            throw new ArgumentException("The history could not be read: " + exception.Message);
        }
    }

    private string AskFaer()
    {
        try
        {
            using CancellationTokenSource limit = new(TimeSpan.FromSeconds(20));
            return Task.Run(() => FaerStatus(limit.Token)).GetAwaiter().GetResult() ?? "No Faer machine is set up on this computer.";
        }
        catch (Exception exception) when (exception is System.Net.Http.HttpRequestException or OperationCanceledException or IOException or InvalidDataException or JsonException
            or System.Security.Cryptography.CryptographicException or KeyNotFoundException or UriFormatException)
        {
            throw new ArgumentException("Faer did not answer.");
        }
    }
}
