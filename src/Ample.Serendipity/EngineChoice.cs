using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>What the native Studio knows about the ACE servers (F8): the Faer connection and the model files they list; null parts are unknown.</summary>
/// <param name="FaerConfigured">Whether this machine has a Faer connection, or null when unknown.</param>
/// <param name="FaerConnected">Whether Faer answers now, or null when unknown.</param>
/// <param name="Models">The model files with where they are, or null when unknown.</param>
public sealed record EngineServers(bool? FaerConfigured, bool? FaerConnected, IReadOnlyList<(string File, bool Local, bool Faer)>? Models);

/// <summary>
/// The engine parameter of the ACE blocks (plan/native-studio-gaps.md F8, the twin of <c>web/lib/engine-choice.mjs</c> and <c>web/app/engine-field.js</c>): a place (the project
/// default, local, Faer, Faer else local) and for ace-music and ai-voice a model (a family or a model file), written as <c>engine "route:model"</c>.
/// </summary>
public static class EngineChoice
{
    /// <summary>The block types that have the field.</summary>
    public static readonly IReadOnlyList<string> Types = ["ace-music", "ai-voice", "voice-clone"];

    /// <summary>The model families.</summary>
    public static readonly IReadOnlyList<string> Families = ["default", "turbo", "sft", "base", "xl-turbo", "xl-sft", "xl-base"];

    /// <summary>The places and their labels; the empty one is the project default.</summary>
    public static readonly IReadOnlyList<(string Route, string Label)> Routes =
        [(string.Empty, "Project default"), ("local", "Local ACE server"), ("faer", "Faer (remote GPU)"), ("faer-else-local", "Faer, else local")];

    /// <summary>Splits an engine text into its place and its model (both empty for an empty text).</summary>
    /// <param name="text">The text.</param>
    public static (string Route, string Model) Parse(string? text)
    {
        string value = (text ?? string.Empty).Trim().Trim('"').Trim();
        int colon = value.IndexOf(':', StringComparison.Ordinal);
        return colon < 0 ? (value, string.Empty) : (value[..colon].Trim(), value[(colon + 1)..].Trim());
    }

    /// <summary>The text to write: empty for the project default (the line goes), else route or route:model, in quotes.</summary>
    /// <param name="route">The place.</param>
    /// <param name="model">The model.</param>
    public static string Format(string? route, string? model)
    {
        string r = (route ?? string.Empty).Trim(), m = new string([.. (model ?? string.Empty).Trim().Where(c => c is not ('"' or '\r' or '\n'))]);
        if (r.Length == 0) return string.Empty;
        return "\"" + (m.Length > 0 ? r + ":" + m : r) + "\"";
    }

    /// <summary>Whether a block type takes a model (voice-clone does not).</summary>
    /// <param name="type">The block type.</param>
    public static bool TakesModel(string type) => type != "voice-clone";

    /// <summary>What would stop the build for a choice, from what is known of the servers; empty when nothing is known to be wrong.</summary>
    /// <param name="route">The place.</param>
    /// <param name="model">The model.</param>
    /// <param name="servers">What is known.</param>
    public static string Problem(string route, string model, EngineServers? servers)
    {
        if (string.IsNullOrEmpty(route) || servers is null) return string.Empty;
        bool faer = route == "faer";
        if (faer && servers.FaerConfigured == false) return "This machine has no Faer connection: the build stops with AMP5380 (an explicit Faer is never replaced by local).";
        if (faer && servers.FaerConnected == false) return "Faer is not reachable now: the build stops until it is.";
        if ((model ?? string.Empty).EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) && servers.Models is { } models)
        {
            (string File, bool Local, bool Faer)? entry = models.Any(m => m.File == model) ? models.First(m => m.File == model) : null;
            if (route == "local" && entry is { Local: false }) return "This model file is not on the local ACE server (AMP5382).";
            if (faer && entry is { Faer: false }) return "This model file is not on the Faer server.";
            if (entry is null && models.Count > 0) return "Neither server lists this model file.";
        }

        return string.Empty;
    }

    /// <summary>The field: a place and (for ace-music and ai-voice) a model; it hands the text to write to <paramref name="commit"/> (empty takes the line away).</summary>
    /// <param name="type">The block type.</param>
    /// <param name="value">The engine as written.</param>
    /// <param name="servers">What is known of the servers, or null.</param>
    /// <param name="commit">Writes the text.</param>
    public static FrameworkElement Field(string type, string? value, EngineServers? servers, Action<string> commit)
    {
        ArgumentNullException.ThrowIfNull(commit);
        (string route, string model) = Parse(value);
        StackPanel root = new() { Margin = new Thickness(6, 4, 6, 6) };
        AutomationProperties.SetName(root, "Engine");
        WrapPanel row = new();
        ComboBox place = new() { MinWidth = 150, Margin = new Thickness(0, 0, 6, 0), ToolTip = "Where this block is rendered; the project default when empty" };
        place.ItemsSource = Routes.Select(r => r.Label).ToArray();
        int at = Routes.Select(r => r.Route).ToList().IndexOf(route);
        place.SelectedIndex = at < 0 ? 0 : at;
        AutomationProperties.SetName(place, "Engine place");
        ComboBox models = new()
        {
            MinWidth = 150,
            IsEditable = true,
            Text = model,
            IsEnabled = place.SelectedIndex > 0,
            ToolTip = "A family (turbo, sft, base, xl-turbo, xl-sft, xl-base) or a model file the servers list",
        };
        models.ItemsSource = Families.Concat(servers?.Models?.Select(m => m.File) ?? []).Distinct(StringComparer.Ordinal).ToArray();
        AutomationProperties.SetName(models, "Engine model");
        Controls.PathTextBlock note = new() { Foreground = EffectPlot.Paint(0xF4, 0x87, 0x71), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        string Route() => Routes[Math.Max(0, place.SelectedIndex)].Route;
        void Paint()
        {
            note.Text = Problem(Route(), models.Text.Trim(), servers);
            note.Visibility = note.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        void Write()
        {
            string next = Format(Route(), TakesModel(type) ? models.Text : string.Empty);
            if (next != Format(route, TakesModel(type) ? model : string.Empty)) commit(next);
        }

        place.SelectionChanged += (_, _) =>
        {
            models.IsEnabled = place.SelectedIndex > 0;
            if (place.SelectedIndex == 0) models.Text = string.Empty;
            Paint();
            Write();
        };
        models.LostKeyboardFocus += (_, _) => Write();
        models.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter) Write();
        };
        row.Children.Add(place);
        if (TakesModel(type)) row.Children.Add(models);
        root.Children.Add(row);
        root.Children.Add(note);
        Paint();
        return root;
    }
}
