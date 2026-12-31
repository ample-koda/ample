using System.Runtime.InteropServices;
using Ample.Audio.IO;

namespace Ample.Serendipity;

/// <summary>How the user folder is shown in paths (one choice for the person, not in a project).</summary>
public sealed class UserFolderSettings
{
    /// <summary>The user folder is shown as ~, as a text of the person, or as it is.</summary>
    public const string Tilde = "tilde", OwnText = FolderText.ShowOwn, FullPath = FolderText.ShowFull;

    /// <summary>Gets or sets the choice: <see cref="Tilde"/>, <see cref="OwnText"/> or <see cref="FullPath"/>.</summary>
    public string Show { get; set; } = Tilde;

    /// <summary>Gets or sets the own text.</summary>
    public string Text { get; set; } = "Home";

    /// <summary>Gets the choices with their names.</summary>
    public static IReadOnlyList<(string Value, string Label)> Choices { get; } = [(Tilde, "~"), (OwnText, "Own text"), (FullPath, "Full path")];

    /// <summary>Why a text cannot stand for the user folder.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The reason, or null when it can.</returns>
    public static string? Problem(string? text) => FolderText.NameProblem(text);

    /// <summary>Holds the values to what is allowed (a value from a file may be anything).</summary>
    public void Normalize()
    {
        if (!Choices.Any(c => c.Value == Show)) Show = Tilde;
        Text = Problem(Text) is null ? Text.Trim() : "Home";
    }
}

/// <summary>Tells that the user folder is shown in another way (an object, so a control can listen without being kept).</summary>
public sealed class UserFolderChanges
{
    /// <summary>Raised on the thread of the window that changed the setting.</summary>
    public event EventHandler? Changed;

    internal void Tell() => Changed?.Invoke(this, EventArgs.Empty);
}

/// <summary>
/// The one place that says how the user folder is shown: <c>~\Music</c> and not the account name of Windows. Only for what is on the screen or read by a screen reader. What is stored,
/// copied or given to a program keeps the real path; a path that a person types goes through <see cref="Real"/>. The rule itself is <see cref="FolderText"/>.
/// </summary>
public static class UserFolderText
{
    private static readonly string[] Homes = Folders();
    private static volatile Choice now = new("~", false);

    // every text that stood for the user folder since the program started: a box filled before the setting changed still holds it
    private static readonly HashSet<string> Used = new(StringComparer.OrdinalIgnoreCase) { "~" };

    private sealed record Choice(string Name, bool Full);

    /// <summary>Gets what tells that the choice changed: what is on the screen is written again.</summary>
    public static UserFolderChanges Changes { get; } = new();

    /// <summary>Gets or sets the user folder of one test.</summary>
    [field: ThreadStatic]
    internal static string? HomeForTest { get; set; }

    /// <summary>Gets or sets what every test has in place of the folders of this computer: none, because the folder for temporary files of a test lies in one.</summary>
    internal static string[]? HomesForTests;

    private static string[] Now => HomeForTest is { } one ? [one] : HomesForTests ?? Homes;

    /// <summary>Takes the choice of the settings; what is shown follows at once.</summary>
    /// <param name="settings">The settings.</param>
    public static void Use(UserFolderSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Normalize();
        Choice next = new(settings.Show == UserFolderSettings.OwnText ? settings.Text : "~", settings.Show == UserFolderSettings.FullPath);
        lock (Used) Used.Add(next.Name);
        if (next == now) return;
        now = next;
        Changes.Tell();
    }

    /// <summary>A path as it is shown.</summary>
    /// <param name="path">The path.</param>
    /// <returns>The path; the user folder is ~, or the text of the person.</returns>
    public static string Shown(string? path)
    {
        if (string.IsNullOrEmpty(path) || now.Full) return path ?? string.Empty;
        foreach (string home in Now) if (FolderText.Rest(path, home, anyCase: true) is { } rest) return now.Name + rest;
        return path;
    }

    /// <summary>The name of a folder or a file as it is shown: the user folder itself has its name of <see cref="Shown"/>.</summary>
    /// <param name="path">The path.</param>
    /// <returns>The last name, or the whole path for a drive.</returns>
    public static string NameOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string bare = path.TrimEnd('\\', '/');
        string name = bare[(bare.LastIndexOfAny(['\\', '/']) + 1)..];
        if (!now.Full && Now.Any(home => FolderText.Rest(bare, home, anyCase: true) is "")) return now.Name;
        return name.Length > 0 && !name.EndsWith(':') ? name : path;
    }

    /// <summary>A text with a path somewhere in it (an error, a line of a log) as it is shown.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The text.</returns>
    public static string InText(string? text)
    {
        if (string.IsNullOrEmpty(text) || now.Full) return text ?? string.Empty;
        foreach (string home in Now) text = FolderText.Replace(text, home, now.Name, anyCase: true);
        return text;
    }

    /// <summary>The real path of what a person typed or left in a box: ~ and the own texts of this run are the user folder, a full path stays as it is.</summary>
    /// <param name="typed">The text of the box.</param>
    /// <returns>The path, without spaces around it.</returns>
    public static string Real(string? typed)
    {
        string text = typed?.Trim() ?? string.Empty;
        string[] names;
        lock (Used) names = [.. Used.OrderByDescending(n => n.Length)];
        foreach (string name in names)
        {
            if (!text.StartsWith(name, StringComparison.OrdinalIgnoreCase)) continue;
            string rest = text[name.Length..];
            if (rest.Length == 0 || rest[0] is '\\' or '/') return Now.Length == 0 ? text : Now[0].TrimEnd('\\', '/') + rest;
        }

        return text;
    }

    // the user folder, and its short name of eight characters: the folder for temporary files is often written with it
    private static string[] Folders()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (home.Length == 0) return [];
        if (!OperatingSystem.IsWindows()) return [home];   // tests of the models run on every system (Ample.Storage.Tests); only Windows has short names
        char[] made = new char[1024];
        uint length = GetShortPathName(home, made, (uint)made.Length);   // without the closing zero; more than the buffer when it does not fit
        string brief = length > 0 && length < made.Length ? new string(made, 0, (int)length) : home;
        return string.Equals(brief, home, StringComparison.OrdinalIgnoreCase) ? [home] : [home, brief];
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, EntryPoint = "GetShortPathNameW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetShortPathName(string path, [Out] char[] brief, uint length);
}
