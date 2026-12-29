using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>The audio formats an export can write.</summary>
public enum ExportFormat
{
    /// <summary>A WAV file (PCM).</summary>
    Wav,

    /// <summary>A FLAC file (lossless).</summary>
    Flac,

    /// <summary>An MP3 file.</summary>
    Mp3,
}

/// <summary>What one format is written with. The default is the highest quality: 24 bits, 320 kbps.</summary>
public sealed class ExportFormatOptions
{
    /// <summary>The bit depth of WAV and FLAC: 16 or 24. The master is 16-bit until the real float export (plan/float-ample4, step 2): 24 pads it.</summary>
    public int BitDepth { get; set; } = 24;

    /// <summary>Gets or sets whether the master limiter runs. Off keeps the values above full scale for outside mastering, and only with 32-bit float.</summary>
    public bool Limiter { get; set; } = true;

    /// <summary>Gets or sets whether the last step adds TPDF dither (16 and 24 bit).</summary>
    public bool Dither { get; set; } = true;

    /// <summary>The sample rate in Hz, or 0 for the rate of the song.</summary>
    public int SampleRate { get; set; }

    /// <summary>The bit rate of MP3 in kbps (128 to 320).</summary>
    public int Kbps { get; set; } = 320;

    /// <summary>The MP3 engine (LAME is the default).</summary>
    public Mp3Engine Engine { get; set; } = Mp3Engine.Lame;

    /// <summary>The MP3 bit rate mode: cbr (constant), vbr (variable, <see cref="VbrQuality"/>) or abr (average).</summary>
    public string Mode { get; set; } = "cbr";

    /// <summary>The quality of a variable bit rate, 0 (best) to 9.</summary>
    public int VbrQuality { get; set; }

    /// <summary>Gets or sets whether the mode is a variable bit rate (a short way to write <see cref="Mode"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Vbr
    {
        get => Mode == "vbr";
        set => Mode = value ? "vbr" : "cbr";
    }

    /// <summary>Puts every value in its range.</summary>
    /// <returns>This.</returns>
    public ExportFormatOptions Clean()
    {
        if (BitDepth is not (16 or 32)) BitDepth = 24;
        if (BitDepth != 32) Limiter = true;
        if (SampleRate is not (0 or 44100 or 48000 or 88200 or 96000)) SampleRate = 0;
        Kbps = ExportOptions.Kbps.OrderBy(k => Math.Abs(k - Kbps)).First();
        if (!Enum.IsDefined(Engine)) Engine = Mp3Engine.Lame;
        if (!ExportEngines.ModesOf(Engine).Contains(Mode)) Mode = "cbr";
        VbrQuality = Math.Clamp(VbrQuality, 0, 9);
        if (!ExportEngines.RatesOf(Engine).Contains(SampleRate)) SampleRate = 0;
        return this;
    }
}

/// <summary>The remembered export choices: the last format and the last options of each format (in the settings file).</summary>
public sealed class ExportSettings
{
    /// <summary>Gets or sets the last format (wav, flac or mp3).</summary>
    public string LastFormat { get; set; } = "wav";

    /// <summary>Gets or sets the WAV options.</summary>
    public ExportFormatOptions Wav { get; set; } = new();

    /// <summary>Gets or sets the FLAC options.</summary>
    public ExportFormatOptions Flac { get; set; } = new();

    /// <summary>Gets or sets the MP3 options.</summary>
    public ExportFormatOptions Mp3 { get; set; } = new();

    /// <summary>Gets the last format.</summary>
    /// <returns>The format (WAV when the text is not one).</returns>
    public ExportFormat Last() => ExportOptions.FormatOf("." + LastFormat) ?? ExportFormat.Wav;

    /// <summary>Gets the options of a format.</summary>
    /// <param name="format">The format.</param>
    /// <returns>The options.</returns>
    public ExportFormatOptions For(ExportFormat format) => (format switch { ExportFormat.Flac => Flac, ExportFormat.Mp3 => Mp3, _ => Wav }).Clean();

    /// <summary>Remembers a choice.</summary>
    /// <param name="format">The format.</param>
    /// <param name="options">What it was written with.</param>
    public void Remember(ExportFormat format, ExportFormatOptions options)
    {
        LastFormat = ExportOptions.Extension(format)[1..];
        ExportFormatOptions copy = new()
        {
            BitDepth = options.BitDepth,
            Limiter = options.Limiter,
            Dither = options.Dither,
            SampleRate = options.SampleRate,
            Kbps = options.Kbps,
            Engine = options.Engine,
            Mode = options.Mode,
            VbrQuality = options.VbrQuality,
        };
        switch (format)
        {
            case ExportFormat.Flac: Flac = copy.Clean(); break;
            case ExportFormat.Mp3: Mp3 = copy.Clean(); break;
            default: Wav = copy.Clean(); break;
        }
    }
}

/// <summary>The rules of an export that need no window: the formats, the file dialog filter, the ffmpeg arguments and the check of the file the person chose.</summary>
public static class ExportOptions
{
    /// <summary>The MP3 bit rates the window offers.</summary>
    public static readonly int[] Kbps = [128, 160, 192, 224, 256, 320];

    /// <summary>The sample rates the window offers (0 is the rate of the song).</summary>
    public static readonly int[] Rates = [0, 44100, 48000, 88200, 96000];

    /// <summary>The filter of the save dialog, in the order of <see cref="ExportFormat"/>.</summary>
    public const string DialogFilter = "WAV audio (*.wav)|*.wav|FLAC audio (*.flac)|*.flac|MP3 audio (*.mp3)|*.mp3";

    /// <summary>The filter of the save dialog; without ffmpeg the FLAC entry says what it needs (a file dialog cannot grey an entry).</summary>
    /// <param name="flacAvailable">Whether FLAC can be written.</param>
    /// <returns>The filter text.</returns>
    public static string FilterFor(bool flacAvailable) => flacAvailable
        ? DialogFilter
        : DialogFilter.Replace("FLAC audio (*.flac)", "FLAC audio - needs ffmpeg, not found (*.flac)", StringComparison.Ordinal);

    /// <summary>Gets the extension of a format, with the dot.</summary>
    /// <param name="format">The format.</param>
    /// <returns>".wav", ".flac" or ".mp3".</returns>
    public static string Extension(ExportFormat format) => format switch { ExportFormat.Flac => ".flac", ExportFormat.Mp3 => ".mp3", _ => ".wav" };

    /// <summary>Gets the format an extension stands for.</summary>
    /// <param name="extension">The extension (with the dot, any case).</param>
    /// <returns>The format, or null for another extension.</returns>
    public static ExportFormat? FormatOf(string? extension) => (extension ?? string.Empty).ToLowerInvariant() switch
    {
        ".wav" => ExportFormat.Wav,
        ".flac" => ExportFormat.Flac,
        ".mp3" => ExportFormat.Mp3,
        _ => null,
    };

    /// <summary>Gets the format of the 1-based filter index of the save dialog.</summary>
    /// <param name="filterIndex">The index.</param>
    /// <returns>The format (WAV for an index outside the list).</returns>
    public static ExportFormat FormatOfFilter(int filterIndex) => filterIndex is 2 ? ExportFormat.Flac : filterIndex is 3 ? ExportFormat.Mp3 : ExportFormat.Wav;

    /// <summary>Gets the 1-based filter index of a format.</summary>
    /// <param name="format">The format.</param>
    /// <returns>1, 2 or 3.</returns>
    public static int FilterIndexOf(ExportFormat format) => (int)format + 1;

    /// <summary>
    /// Checks the file the person chose and settles the format. The extension that is typed wins (a known one); otherwise the filter picks the format and its extension is added.
    /// The path must be a plain file path: rooted, no device or stream name, a file name that is valid, and not an existing folder.
    /// </summary>
    /// <param name="chosen">The path from the save dialog.</param>
    /// <param name="filterIndex">The filter that was chosen.</param>
    /// <returns>The full path and the format, or null when it is not a plain file path.</returns>
    public static (string Path, ExportFormat Format)? Target(string? chosen, int filterIndex)
    {
        if (string.IsNullOrWhiteSpace(chosen) || chosen.IndexOfAny(System.IO.Path.GetInvalidPathChars()) >= 0) return null;
        if (chosen.StartsWith(@"\\.\", StringComparison.Ordinal) || chosen.StartsWith(@"\\?\", StringComparison.Ordinal) || !System.IO.Path.IsPathRooted(chosen)) return null;
        string full = System.IO.Path.GetFullPath(chosen);
        string name = System.IO.Path.GetFileName(full);
        if (name.Length == 0 || name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 || name.Contains(':', StringComparison.Ordinal)) return null;
        if (Directory.Exists(full)) return null;
        ExportFormat format = FormatOf(System.IO.Path.GetExtension(full)) ?? FormatOfFilter(filterIndex);
        if (FormatOf(System.IO.Path.GetExtension(full)) is null) full += Extension(format);
        return (full, format);
    }

    /// <summary>The ffmpeg arguments (one by one, no shell) that turn the WAV of the build into the file.</summary>
    /// <param name="wavPath">The WAV of the build.</param>
    /// <param name="target">The file to write (its extension is not looked at; the format says what it is).</param>
    /// <param name="format">The format.</param>
    /// <param name="options">The options.</param>
    /// <returns>The arguments.</returns>
    public static IReadOnlyList<string> FfmpegArguments(string wavPath, string target, ExportFormat format, ExportFormatOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        List<string> args = ["-v", "error", "-nostdin", "-y", "-protocol_whitelist", "file", "-i", wavPath, "-vn"];
        if (options.SampleRate > 0) args.AddRange(["-ar", options.SampleRate.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        switch (format)
        {
            case ExportFormat.Wav:
                // security-ok: what is encoded is the WAV of our own build, not a packed file of somebody else
                args.AddRange(["-c:a", options.BitDepth switch { 16 => "pcm_s16le", 32 => "pcm_f32le", _ => "pcm_s24le" }, "-f", "wav"]);
                break;
            case ExportFormat.Flac:
                args.AddRange(options.BitDepth == 16 ? ["-c:a", "flac", "-sample_fmt", "s16", "-f", "flac"] : ["-c:a", "flac", "-sample_fmt", "s32", "-bits_per_raw_sample", "24", "-f", "flac"]);
                break;
            default:
                args.AddRange(["-c:a", "libmp3lame"]);
                args.AddRange(ExportEngines.FfmpegMp3Rate(options));
                args.AddRange(["-f", "mp3"]);
                break;
        }

        args.Add(target);
        return args;
    }
}

/// <summary>
/// The small window that asks how to write the audio, before anything is built: bit depth and rate for WAV and FLAC; for MP3 the engine (an engine that is missing is greyed with
/// why) and what that engine offers (mode, bit rate or quality, rate). FLAC without ffmpeg shows a note and cannot be exported.
/// </summary>
public sealed class ExportDialog : Window
{
    private readonly ComboBox depth = new();
    private readonly ComboBox limiter = new();
    private readonly ComboBox dither = new();
    private readonly ComboBox rate = new();
    private readonly ComboBox kbps = new();
    private readonly ComboBox mode = new();
    private readonly ComboBox quality = new();
    private readonly ComboBox engine = new();
    private readonly ExportFormat format;
    private readonly IReadOnlyList<EngineStatus> statuses;
    private readonly Button ok;
    private readonly StackPanel root = new() { Margin = new Thickness(16) };
    private readonly Dictionary<UIElement, DockPanel> rows = [];
    private readonly bool flacMissing;

    internal ExportDialog(ExportFormat format, ExportFormatOptions options, IReadOnlyList<EngineStatus>? statuses = null, bool ffmpegThere = true)
    {
        this.format = format;
        this.statuses = statuses ?? ExportEngines.Statuses(true, true, "ffmpeg");
        flacMissing = format == ExportFormat.Flac && !ffmpegThere;
        Title = "Export " + ExportOptions.Extension(format)[1..].ToUpperInvariant();
        SizeToContent = SizeToContent.WidthAndHeight;
        MinWidth = 420;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12;

        if (format == ExportFormat.Mp3)
        {
            Mp3Engine chosen = ExportEngines.Choose(this.statuses, options.Engine) ?? options.Engine;
            Row("Engine", engine, [.. this.statuses.Select(s => s.Available ? ExportEngines.NameOf(s.Engine) : ExportEngines.NameOf(s.Engine) + " (missing: " + s.Why + ")")], (int)chosen);
            for (int i = 0; i < this.statuses.Count; i++) ((ComboBoxItem)engine.Items[i]!).IsEnabled = this.statuses[i].Available;
            Row("Mode", mode, [], 0);
            Row("Bit rate", kbps, [.. ExportOptions.Kbps.Select(k => k + " kbps")], Array.IndexOf(ExportOptions.Kbps, options.Kbps));
            Row("Quality", quality, [.. Enumerable.Range(0, 10).Select(q => "V" + q + (q == 0 ? " (best)" : q == 9 ? " (smallest)" : string.Empty))], options.VbrQuality);
            Row("Sample rate", rate, [], 0);
            engine.SelectionChanged += (_, _) => EngineChanged(options);
            mode.SelectionChanged += (_, _) => ModeChanged();
            EngineChanged(options);
        }
        else
        {
            string[] depths = format == ExportFormat.Wav ? ["16 bit", "24 bit", "32 bit float"] : ["16 bit", "24 bit"];
            Row("Bit depth", depth, depths, options.BitDepth == 16 ? 0 : options.BitDepth == 32 && depths.Length > 2 ? 2 : 1);
            Row("Limiter", limiter, ["On", "Off (32 bit float only)"], options.Limiter ? 0 : 1);
            Row("Dither", dither, ["TPDF", "Off"], options.Dither ? 0 : 1);
            Row("Sample rate", rate, [.. ExportOptions.Rates.Select(RateText)], Array.IndexOf(ExportOptions.Rates, options.SampleRate));
            if (flacMissing)
            {
                TextBlock note = new() { Text = ExportEngines.FlacNote, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 380 };
                note.SetResourceReference(TextBlock.ForegroundProperty, "Error");
                root.Children.Add(note);
            }
        }

        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        bool canExport = !flacMissing && (format != ExportFormat.Mp3 || this.statuses.Any(s => s.Available));
        ok = new Button { Content = "Export", Padding = new Thickness(14, 4, 14, 4), IsDefault = true, IsEnabled = canExport };
        Button cancel = new() { Content = "Cancel", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
        ok.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);
        Content = root;
    }

    private static string RateText(int r) => r == 0 ? "Rate of the song" : r + " Hz";

    private Mp3Engine CurrentEngine => (Mp3Engine)Math.Max(0, engine.SelectedIndex);

    // the engine decides the modes and the rates it offers
    private void EngineChanged(ExportFormatOptions options)
    {
        Mp3Engine e = CurrentEngine;
        string wanted = mode.SelectedItem is ComboBoxItem { Tag: string t } ? t : options.Mode;
        mode.Items.Clear();
        foreach (string m in ExportEngines.ModesOf(e)) mode.Items.Add(new ComboBoxItem { Content = m switch { "vbr" => "Variable (VBR)", "abr" => "Average (ABR)", _ => "Constant (CBR)" }, Tag = m });
        mode.SelectedIndex = Math.Max(0, ExportEngines.ModesOf(e).ToList().IndexOf(wanted));
        int keep = rate.SelectedIndex >= 0 && rate.Items.Count > 0 && rate.SelectedItem is ComboBoxItem { Tag: int previous } ? previous : options.SampleRate;
        rate.Items.Clear();
        foreach (int r in ExportEngines.RatesOf(e)) rate.Items.Add(new ComboBoxItem { Content = RateText(r), Tag = r });
        rate.SelectedIndex = Math.Max(0, ExportEngines.RatesOf(e).ToList().IndexOf(keep));
        ModeChanged();
    }

    private void ModeChanged()
    {
        string m = mode.SelectedItem is ComboBoxItem { Tag: string t } ? t : "cbr";
        Show(kbps, m != "vbr");
        Show(quality, m == "vbr");
    }

    private void Show(UIElement box, bool visible)
    {
        if (rows.TryGetValue(box, out DockPanel? row)) row.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Gets what the person chose.</summary>
    public ExportFormatOptions Chosen => new()
    {
        BitDepth = depth.SelectedIndex == 0 ? 16 : depth.SelectedIndex == 2 ? 32 : 24,
        Limiter = limiter.SelectedIndex != 1,
        Dither = dither.SelectedIndex != 1,
        SampleRate = format == ExportFormat.Mp3 ? (rate.SelectedItem is ComboBoxItem { Tag: int r } ? r : 0) : ExportOptions.Rates[Math.Max(0, rate.SelectedIndex)],
        Kbps = ExportOptions.Kbps[Math.Max(0, kbps.SelectedIndex < 0 ? ExportOptions.Kbps.Length - 1 : kbps.SelectedIndex)],
        Engine = format == ExportFormat.Mp3 ? CurrentEngine : Mp3Engine.Lame,
        Mode = mode.SelectedItem is ComboBoxItem { Tag: string m } ? m : "cbr",
        VbrQuality = Math.Max(0, quality.SelectedIndex),
    };

    /// <summary>Asks how to write the format.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="format">The format.</param>
    /// <param name="options">What the last export used.</param>
    /// <returns>The choice, or null when the person cancelled.</returns>
    public static ExportFormatOptions? Ask(Window? owner, ExportFormat format, ExportFormatOptions options)
    {
        ExportDialog dialog = new(format, options, ExportEngines.Here(), ExportEngines.FlacAvailable(SongExport.FindFfmpeg())) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.Chosen : null;
    }

    private void Row(string label, ComboBox box, IReadOnlyList<string> items, int selected)
    {
        DockPanel row = new() { Margin = new Thickness(0, 4, 0, 4) };
        TextBlock text = new() { Text = label, Width = 100, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(text);
        box.MinWidth = 250;
        foreach (string item in items) box.Items.Add(new ComboBoxItem { Content = item });
        box.SelectedIndex = Math.Max(0, selected);
        System.Windows.Automation.AutomationProperties.SetName(box, label);
        row.Children.Add(box);
        root.Children.Add(row);
        rows[box] = row;
    }
}
