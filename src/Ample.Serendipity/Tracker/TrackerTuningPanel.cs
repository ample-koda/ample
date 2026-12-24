using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Ample.Tracker;
using Microsoft.Win32;

namespace Ample.Serendipity.Tracker;

/// <summary>The scales of the module: a table of cents, Scala files in and out, and which instrument uses which.</summary>
public sealed class TrackerTuningPanel : TrackerPanel
{
    private const int MostBytes = 1 << 20;
    private readonly ComboBox which;
    private readonly TextBlock none, uses;
    private readonly TrackerFieldPanel fields;
    private readonly TextBox table = new() { IsReadOnly = true, Height = 200, FontFamily = new System.Windows.Media.FontFamily("Consolas"), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly Button save;

    /// <summary>Initializes a new instance of the <see cref="TrackerTuningPanel"/> class.</summary>
    /// <param name="view">The workspace.</param>
    public TrackerTuningPanel(TrackerView view)
        : base(view)
    {
        which = Choice("Tuning", number =>
        {
            Controller.Tuning = number;
            Refresh();
        });
        save = TrackerView.Tool("Save as Scala…", "Save as a Scala file", "Writes the scale to a .scl file", Save);
        Bar(Command("Add…", "tuning-add"), TrackerView.Tool("Open a Scala file…", "Open a Scala file", "Adds the scale of a .scl file", () => _ = OpenAsync(null)), save,
            Command("Give it to the instrument…", "instrument-tuning"), More("Tuning"));
        none = Line();
        uses = Line();
        fields = new TrackerFieldPanel(Controller, "tuning");
        Children.Add(fields);
        AutomationProperties.SetName(table, "Steps in cents");
        Children.Add(table);
    }

    /// <inheritdoc/>
    public override void Refresh()
    {
        if (Module is not { } module) return;
        int n = Controller.Tuning = Math.Clamp(Controller.Tuning, 1, Math.Max(1, module.Tunings.Length));
        Fill(which, [.. module.Tunings.Select((t, i) => (i + 1, t.Name))], n);
        TrackerTuning? tuning = n <= module.Tunings.Length ? module.Tunings[n - 1] : null;
        none.Text = tuning is null ? "The module uses twelve equal steps. Add a scale, or open a Scala file." : string.Empty;
        none.Visibility = tuning is null ? Visibility.Visible : Visibility.Collapsed;
        which.Visibility = uses.Visibility = table.Visibility = tuning is null ? Visibility.Collapsed : Visibility.Visible;
        save.IsEnabled = tuning is not null;
        fields.Show(tuning is null ? -1 : n);
        if (tuning is null) return;
        int[] by = [.. Enumerable.Range(1, module.Instruments.Length).Where(i => module.Instruments[i - 1].Tuning == n)];
        uses.Text = by.Length == 0 ? "No instrument uses it." : "Used by instrument " + string.Join(", ", by.Select(TrackerCells.Number)) + ".";
        table.Text = string.Join("\n", tuning.Ratios.Take(1024).Select((r, i) => string.Create(CultureInfo.InvariantCulture, $"{i,4}  {Cents(r),10:0.000} cents  {r:0.000000}")));
    }

    /// <summary>A scale as the text of a Scala file.</summary>
    /// <param name="tuning">The scale.</param>
    /// <returns>The text.</returns>
    internal static string Scala(TrackerTuning tuning)
    {
        ArgumentNullException.ThrowIfNull(tuning);
        // a group from its first note on, closed by its own ratio; a table without groups is written as it is
        List<double> steps = tuning.GroupSize > 0 && tuning.GroupSize <= tuning.Ratios.Length
            ? [.. tuning.Ratios.Take(tuning.GroupSize).Skip(1).Select(r => (double)r / tuning.Ratios[0]), tuning.GroupRatio]
            : [.. tuning.Ratios.Skip(1).Select(r => (double)r / tuning.Ratios[0])];
        StringBuilder text = new();
        text.Append("! ").Append(FileKinds.SafeStem(tuning.Name)).Append(".scl\n!\n").Append(tuning.Name.ReplaceLineEndings(" ")).Append('\n').Append(steps.Count.ToString(
            CultureInfo.InvariantCulture)).Append("\n!\n");
        foreach (double step in steps) text.Append(' ').Append(Cents(step).ToString("0.000000", CultureInfo.InvariantCulture)).Append('\n');
        return text.ToString();
    }

    /// <summary>Adds the scale of a file; a wrong one is refused with the line by the core.</summary>
    /// <param name="file">The file, or null to ask.</param>
    /// <returns>Whether it is added.</returns>
    internal async Task<bool> OpenAsync(string? file)
    {
        if (!View.Allowed()) return false;
        if (file is null)
        {
            OpenFileDialog dialog = new() { Title = "Open a Scala file", Filter = "Scala|*.scl|All files|*.*" };
            if (dialog.ShowDialog(Window.GetWindow(View)) != true) return false;
            file = dialog.FileName;
        }

        try
        {
            string path = file;
            string text = await Task.Run(() => new FileInfo(path).Length > MostBytes ? throw new IOException("This is too large for a Scala file.") : File.ReadAllText(path));
            if (!await Controller.Run(new TrackerEditCommand.TuningAdd(Path.GetFileNameWithoutExtension(file), "scala", text), "Added a tuning")) return false;
            Controller.Tuning = Module?.Tunings.Length ?? 1;
            Refresh();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            View.Ask("Open a Scala file", ex.Message, ["OK"]);
            return false;
        }
    }

    private static double Cents(double ratio) => ratio <= 0 ? 0 : 1200 * Math.Log2(ratio);

    private void Save()
    {
        if (Module is not { } module || Controller.Tuning > module.Tunings.Length) return;
        TrackerTuning tuning = module.Tunings[Controller.Tuning - 1];
        SaveFileDialog dialog = new() { Title = "Save as Scala", Filter = "Scala|*.scl", FileName = FileKinds.SafeStem(tuning.Name.Length > 0 ? tuning.Name : "tuning") + ".scl" };
        if (dialog.ShowDialog(Window.GetWindow(View)) != true) return;
        try
        {
            Ample.Audio.IO.AtomicFile.ReplaceText(dialog.FileName, Scala(tuning));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            View.Ask("Save as Scala", ex.Message, ["OK"]);
        }
    }
}
