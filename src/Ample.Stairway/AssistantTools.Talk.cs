using System.IO;
using System.Text.Json.Nodes;
using System.Windows;

namespace Ample.Stairway;

/// <summary>
/// The web's tools that talk to the person: <c>ample_thinking</c>, <c>ample_answer</c> and <c>ample_skip_build</c> show a line in the panel (the backends read it from the call,
/// <see cref="Line"/>); <c>ample_request_access</c> asks for a folder outside the project for this task only (finding 77).
/// </summary>
public sealed partial class AssistantTools
{
    private readonly List<string> taskFolders = [];

    /// <summary>Asks the person about a folder for this task (the tests answer themselves).</summary>
    public Func<string, bool> ConfirmFolder { get; set; } = question => MessageBox.Show(
        question,
        "AMPLE: a folder outside the project?",
        MessageBoxButton.YesNo,
        MessageBoxImage.Warning,
        MessageBoxResult.No,
        MessageBoxOptions.DefaultDesktopOnly) == MessageBoxResult.Yes;

    /// <summary>The line the panel shows for a call of one of the talking tools, or null for another tool.</summary>
    /// <param name="tool">The tool's name, without a server prefix.</param>
    /// <param name="arguments">The arguments of the call.</param>
    /// <returns>The kind and the text.</returns>
    public static (string Kind, string Text)? Line(string tool, JsonObject? arguments)
    {
        string Arg(string key)
        {
            string text = arguments?[key] is JsonValue value ? value.ToString() : string.Empty;
            return text.Length > 4000 ? text[..4000] + "…" : text;
        }

        return tool switch
        {
            "ample_thinking" => ("info", Arg("thinking")),
            "ample_answer" => ("assistant", string.Join("\n", new[] { Arg("title"), Arg("answer"), Arg("details") }.Where(t => t.Length > 0))),
            "ample_skip_build" => ("info", "Build not run: " + Arg("reason")),
            _ => null,
        };
    }

    private static IEnumerable<JsonObject> TalkTools() =>
    [
        Tool("ample_thinking", "Show the person in one or two short sentences what you are thinking about now.", ("thinking", "string", "The sentences.", true)),
        Tool("ample_answer", "Give the answer to a question: a short title, at most three sentences, optional details.",
            ("title", "string", "3 to 6 words.", true), ("answer", "string", "The answer.", true), ("details", "string", "More.", false)),
        Tool("ample_skip_build", "Say why you did not build, when the person asked for no build.", ("reason", "string", "Why.", true)),
        Editing(Tool("ample_request_access", "Ask for a folder outside the project to create new text files in, for this task only.",
            ("path", "string", "The full folder path.", true), ("why", "string", "Shown to the person.", true))),
    ];

    private string? CallTalkTool(string name, JsonObject arguments)
    {
        string Arg(string key) => arguments[key] is JsonValue value ? value.ToString() : string.Empty;
        return name switch
        {
            "ample_thinking" or "ample_answer" or "ample_skip_build" => "Shown to the person.",
            "ample_request_access" => RequestAccess(Arg("path"), Arg("why")),
            _ => null,
        };
    }

    private string RequestAccess(string folder, string why)
    {
        AssistantSettings allowed = Permissions();
        if (allowed.WriteOutside == AssistantSettings.OutsideNever) return "The person's setting says: never write outside the project.";
        if (!AssistantGrants.MayBeGranted(folder)) throw new ArgumentException("That folder can never be given.");
        string full = Path.GetFullPath(folder);
        // live and bare metal ask nothing
        if (allowed.Risk != KodaRisk.Safe) return "Not allowed: in live mode nothing new is permitted.";
        string question = "The assistant asks to create new files in this folder, for this task:\n\n" + full + "\n\n"
            + (why.Length > 300 ? why[..300] : why) + "\n\nAllow it?";
        if (!ConfirmFolder(question)) return "The person said no.";
        taskFolders.Add(full);
        return "Allowed for this task: " + full;
    }
}
