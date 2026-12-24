using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Ample.Audio.Tracker;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>What the module is, how sure that is, what AMPLE keeps but does not use, what is not there, and what another format would lose.</summary>
public sealed class TrackerCompatibilityPanel : TrackerPanel
{
    private readonly TextBlock what, extras;
    private readonly ComboBox hear = new() { Margin = new Thickness(0, 0, 0, 6) };
    private readonly ComboBox ticks = new() { Margin = new Thickness(0, 0, 0, 6) };
    private readonly StackPanel inBlock = new(), missing = new(), issues = new(), losses = new();
    private readonly ComboBox target = new() { Margin = new Thickness(0, 0, 0, 6) };
    private TrackerModule? shown;
    private int look;
    private bool filling;

    /// <summary>Initializes a new instance of the <see cref="TrackerCompatibilityPanel"/> class.</summary>
    /// <param name="view">The workspace.</param>
    public TrackerCompatibilityPanel(TrackerView view)
        : base(view)
    {
        what = Line(false);
        Title("Hear it as");
        AutomationProperties.SetName(hear, "Hear it as");
        hear.ToolTip = "Plays the module by the rules of another program, for the ear only. \"Play as another program\" in the Song menu writes it.";
        Children.Add(hear);
        IReadOnlyList<string> profiles = SpecProfiles();
        hear.Items.Add("What the module says");
        foreach (string profile in profiles) hear.Items.Add(profile);
        hear.SelectedIndex = 0;
        hear.SelectionChanged += (_, _) => View.HearAs(hear.SelectedIndex > 0 ? (string)hear.SelectedItem : string.Empty);
        Bar(Command("Play as another program…", "profile-set"), Command("Switch a behaviour…", "quirk-set"));
        TextBlock title = new() { Text = "Length of a tick", Margin = new Thickness(0, 6, 0, 3), FontWeight = FontWeights.SemiBold };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        AutomationProperties.SetName(ticks, "Length of a tick");
        ticks.ToolTip = "Written in the block. The module itself does not change.";
        ticks.Items.Add("Exact: in time with the song");
        ticks.Items.Add("As long as in OpenMPT");
        ticks.SelectionChanged += (_, _) => ChooseTicks();
        inBlock.Children.Add(title);
        inBlock.Children.Add(ticks);
        inBlock.Children.Add(Row("OpenMPT cuts every tick to whole frames, except with the modern tempo. Beside other blocks the module then slowly runs ahead; how much depends on the "
            + "tempo and the sample rate (137 bpm at 44100 Hz: 0.09 %, 0.1 s after 112 s).", null));
        Children.Add(inBlock);
        Title("Not here");
        Children.Add(missing);
        Title("Messages");
        Children.Add(issues);
        Title("Kept, not used");
        extras = Line();
        Title("As another format");
        AutomationProperties.SetName(target, "Format");
        foreach (string name in TrackerCells.FormatNames) target.Items.Add(name);
        target.SelectionChanged += (_, _) => _ = LossesAsync();
        Children.Add(target);
        Children.Add(losses);
    }

    /// <inheritdoc/>
    public override void Refresh()
    {
        ShowTicks();
        if (Module is not { } module || Controller.Document?.Load.Loaded is not { } loaded || ReferenceEquals(module, shown)) return;
        shown = module;
        string format = TrackerCells.FormatNames[(int)module.Profile.Format];
        TrackerSniff? sniff = loaded.Sniff;
        string origin = module.Provenance is { FileName.Length: > 0 } p ? $" It was made from {p.FileName} ({p.Dialect}){(p.Edited ? " and changed since" : string.Empty)}." : string.Empty;
        what.Text = sniff is null ? $"A text with the rules of {format}.{origin}" : $"{format}, {sniff.Dialect}. {MadeWith(sniff)}It plays by the rules \"{sniff.Profile}\".";
        ShowMissing(module, loaded.Missing);
        issues.Children.Clear();
        foreach (TrackerIssue issue in loaded.Issues.Take(100)) issues.Children.Add(Row($"{issue.Code}: {issue.Message}", issue.Place.Pattern >= 0 || issue.Place.Line >= 0 ? () =>
            View.GoTo(issue.Place) : null));
        if (loaded.Issues.Count == 0) issues.Children.Add(Row("Nothing to say.", null));
        extras.Text = module.Extras.IsDefaultOrEmpty ? "Everything in the module is used." : string.Join(", ", module.Extras.Select(e => string.Create(CultureInfo.InvariantCulture,
            $"{Printable(e.Id)} ({e.Data.Length} bytes)")));
        if (target.SelectedIndex < 0) target.SelectedIndex = (int)module.Profile.Format;
        else _ = LossesAsync();
    }

    private void ShowTicks()
    {
        inBlock.Visibility = Controller.Host.Block is not null && Controller.Host.SetBlock is not null ? Visibility.Visible : Visibility.Collapsed;
        filling = true;
        try
        {
            ticks.SelectedIndex = View.SettingsOfBlock?.Options.Ticks == TrackerTicks.OpenMpt ? 1 : 0;
        }
        finally
        {
            filling = false;
        }
    }

    // the default is not written
    private void ChooseTicks()
    {
        if (filling || Controller.Host.SetBlock is not { } set) return;
        bool openMpt = ticks.SelectedIndex == 1;
        set([("ticks", openMpt ? "openmpt" : string.Empty)], openMpt ? "Ticks as in OpenMPT" : "Exact ticks");
    }

    private static string MadeWith(TrackerSniff sniff) => sniff.MadeWith.Length > 0
        ? $"Made with {sniff.MadeWith}: {(sniff.Certain ? "sure" : "a guess")}. "
        : "The program that made it is not known. ";

    // what a file says of itself is shown as text and nothing else; signs that cannot be printed become a full stop
    private static string Printable(string id) => string.Concat(id.Select(c => char.IsControl(c) ? '.' : c));

    private IReadOnlyList<string> SpecProfiles() => Controller.Host.Spec.Templates.TryGetValue("tracker", out Ample.Language.TemplateSpec? t)
        && t.ParameterSpecs.TryGetValue("profile", out Ample.Language.TemplateParameterSpec? p) ? [.. (p.Options ?? []).Where(o => o != "auto")] : [];

    private void ShowMissing(TrackerModule module, IReadOnlyList<TrackerMissingSample> gone)
    {
        missing.Children.Clear();
        foreach (TrackerMissingSample m in gone)
        {
            DockPanel row = new() { Margin = new Thickness(0, 0, 0, 4) };
            int number = m.Sample;
            Button pick = TrackerView.Tool("Pick the file…", $"Pick the file of sample {number.ToString(CultureInfo.InvariantCulture)}",
                "It is copied next to the module's own samples", () => _ = PickAsync(number));
            pick.IsEnabled = number > 0 && (Controller.Editable || Controller.Host.MakeEditable is not null);
            DockPanel.SetDock(pick, Dock.Right);
            row.Children.Add(pick);
            TextBlock text = new() { Text = m.Sentence, TextWrapping = TextWrapping.Wrap };
            text.SetResourceReference(TextBlock.ForegroundProperty, "Error");
            row.Children.Add(text);
            missing.Children.Add(row);
        }

        foreach (TrackerPluginNeed need in TrackerDependencies.Plugins(module)) missing.Children.Add(Row($"Slot {need.Slot} uses the plugin {need.Name} ({need.Format}).", () =>
            View.ShowPanel("Plugins")));
        if (missing.Children.Count == 0) missing.Children.Add(Row("Every sample is here, and it needs no plugin.", null));
    }

    private async Task PickAsync(int sample)
    {
        if (!View.Allowed() || await View.BrowseSampleAsync() is not { } path) return;
        await Controller.Run(new TrackerEditCommand.SampleReplace(sample, path), "Put a file in the place of the missing sample");
    }

    private async Task LossesAsync()
    {
        if (Module is not { } module || target.SelectedIndex < 0) return;
        TrackerFormat to = (TrackerFormat)target.SelectedIndex;
        int mine = ++look;
        try
        {
            TrackerWritePlan plan = await Task.Run(() => TrackerFormats.PlanWrite(module, new TrackerWriteOptions(to), CancellationToken.None));
            if (mine != look) return;
            losses.Children.Clear();
            foreach (TrackerIssue refusal in plan.Refusals) losses.Children.Add(Row("Not possible: " + refusal.Message, null));
            foreach (TrackerLoss loss in plan.Losses)
            {
                losses.Children.Add(Row(string.Create(CultureInfo.InvariantCulture, $"{loss.What} ({loss.Count}x){(loss.ChangesSound ? ", you can hear it" : string.Empty)}"),
                    loss.First.Pattern >= 0 ? () => View.GoTo(loss.First) : null));
            }

            if (plan.Refusals.Count + plan.Losses.Count == 0) losses.Children.Add(Row("Nothing is lost.", null));
        }
        catch (ArgumentException ex)
        {
            if (mine == look) losses.Children.Add(Row(ex.Message, null));
        }
    }

    private static FrameworkElement Row(string text, Action? go)
    {
        TextBlock line = new() { Text = text, TextWrapping = TextWrapping.Wrap };
        line.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        if (go is null)
        {
            line.Margin = new Thickness(0, 0, 0, 3);
            return line;
        }

        Button button = new()
        {
            Content = line,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0, 1, 0, 2),
            ToolTip = "Go to the first one"
        };
        AutomationProperties.SetName(button, text);
        button.Click += (_, _) => go();
        return button;
    }
}
