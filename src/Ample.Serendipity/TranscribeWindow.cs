using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Plugins;
using Ample.Plugins.Analysis;

namespace Ample.Serendipity;

/// <summary>
/// Tools > Separate audio and transcribe (R5): the native face of the web's transcription dialog. The person chooses a WAV, the route is the project's
/// (Faer, or one of the installed analysis plugins with CPU or GPU and the GPU consent), the job runs with its progress and can be stopped, and the stems
/// can be copied into the project. The work is <see cref="StudioSession.TranscribeAsync"/>, the server's own job.
/// </summary>
public sealed class TranscribeWindow : Window
{
    private readonly StudioSession session;
    private readonly TextBlock file = new() { Text = "No file chosen.", Margin = new Thickness(0, 4, 0, 8), TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox route = new() { MinWidth = 280, Margin = new Thickness(0, 4, 0, 8) };
    private readonly ComboBox device = new() { MinWidth = 160, Margin = new Thickness(0, 4, 0, 8) };
    private readonly CheckBox gpu = new() { Content = "Allow this job to use the GPU", Margin = new Thickness(0, 4, 0, 8) };
    private readonly ProgressBar bar = new() { Height = 6, Maximum = 1, Margin = new Thickness(0, 8, 0, 4), Visibility = Visibility.Collapsed };
    private readonly Controls.PathTextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
    private readonly Button run = new() { Content = "Separate", Padding = new Thickness(14, 4, 14, 4), IsDefault = true };
    private readonly Button stop = new() { Content = "Stop", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
    private readonly Button keep = new() { Content = "Copy the stems into the project", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
    private TranscriptionRoutes? routes;
    private string? chosen;
    private StoredAudioTranscription? result;
    private CancellationTokenSource? running;

    /// <summary>Initializes a new instance of the <see cref="TranscribeWindow"/> class.</summary>
    /// <param name="session">The open project.</param>
    public TranscribeWindow(StudioSession session)
    {
        this.session = session ?? throw new ArgumentNullException(nameof(session));
        Title = "Separate audio and transcribe";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12;
        System.Windows.Automation.AutomationProperties.SetName(this, Title);

        Button choose = new() { Content = "Choose a WAV…", Padding = new Thickness(10, 2, 10, 2), HorizontalAlignment = HorizontalAlignment.Left };
        choose.Click += (_, _) => Choose();
        device.Items.Add("GPU (default)");
        device.Items.Add("CPU");
        device.SelectedIndex = 0;
        System.Windows.Automation.AutomationProperties.SetName(route, "Analysis route");
        System.Windows.Automation.AutomationProperties.SetName(device, "Compute device");
        run.Click += async (_, _) => await RunAsync();
        stop.Click += (_, _) => running?.Cancel();
        keep.Click += async (_, _) => await KeepAsync();
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0), Children = { run, stop, keep } };
        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Children =
            {
                new TextBlock { Text = "Splits a song into vocals and backing (and, with a plugin that can, the notes of the voice). The result is kept in the project's analysis cache.",
                    TextWrapping = TextWrapping.Wrap },
                choose,
                file,
                new TextBlock { Text = "Route" },
                route,
                new TextBlock { Text = "Compute device" },
                device,
                gpu,
                bar,
                status,
                buttons,
            },
        };
        Loaded += async (_, _) => await LoadRoutesAsync();
    }

    private async Task LoadRoutesAsync()
    {
        try
        {
            routes = await session.TranscriptionRoutesAsync();
        }
        catch (Exception ex) when (ex is AmpleException or System.IO.IOException or UnauthorizedAccessException)
        {
            status.Text = "The routes could not be read: " + ex.Message;
            return;
        }

        route.Items.Clear();
        if (routes.Remote) route.Items.Add("Faer (remote GPU) stem separation");
        foreach (DiscoveredPlugin plugin in routes.Plugins) route.Items.Add($"{plugin.Manifest.Title} ({plugin.Manifest.Id})");
        route.SelectedIndex = route.Items.Count > 0 ? 0 : -1;
        device.IsEnabled = gpu.IsEnabled = !routes.Remote;
        if (route.Items.Count == 0) status.Text = "Install a local analysis plugin that offers transcription (in the plugins folder of AMPLE), then try again.";
        run.IsEnabled = route.Items.Count > 0;
    }

    private void Choose()
    {
        Microsoft.Win32.OpenFileDialog dialog = new() { Title = "A WAV to separate", Filter = "WAV audio (*.wav)|*.wav", CheckFileExists = true, InitialDirectory = session.ProjectRoot };
        if (dialog.ShowDialog(this) != true) return;
        chosen = dialog.FileName;
        file.Text = UserFolderText.Shown(chosen);
    }

    private async Task RunAsync()
    {
        if (chosen is null) { status.Text = "Choose a WAV first."; return; }
        if (routes is null || route.SelectedIndex < 0) return;
        string? pluginId = routes.Remote ? null : routes.Plugins[route.SelectedIndex].Manifest.Id;
        string options = routes.Remote ? "{}" : device.SelectedIndex == 1 ? "{\"computeDevice\":\"cpu\"}" : "{}";
        bool allowGpu = gpu.IsChecked == true;
        running = new CancellationTokenSource();
        run.IsEnabled = false;
        stop.Visibility = Visibility.Visible;
        keep.Visibility = Visibility.Collapsed;
        bar.Visibility = Visibility.Visible;
        bar.IsIndeterminate = true;
        Progress<ProgressReport> progress = new(p =>
        {
            status.Text = p.Step ?? string.Empty;
            bar.IsIndeterminate = p.Fraction is null;
            if (p.Fraction is double f) bar.Value = Math.Clamp(f, 0, 1);
        });
        try
        {
            string wav = chosen;
            result = await Task.Run(() => session.TranscribeAsync(wav, pluginId, options, allowGpu, progress, running.Token));
            status.Text = $"Done: {string.Join(", ", result.Files.Keys)}.";
            keep.Visibility = Visibility.Visible;
        }
        catch (OperationCanceledException)
        {
            status.Text = "Stopped. Nothing was kept.";
        }
        catch (Exception ex) when (ex is AmpleException or System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or System.IO.InvalidDataException
            or System.Text.Json.JsonException or System.Net.Http.HttpRequestException)
        {
            status.Text = "The separation did not work: " + ex.Message;
        }
        finally
        {
            stop.Visibility = Visibility.Collapsed;
            bar.Visibility = Visibility.Collapsed;
            run.IsEnabled = true;
            running.Dispose();
            running = null;
        }
    }

    private async Task KeepAsync()
    {
        if (result is null || chosen is null) return;
        try
        {
            StoredAudioTranscription done = result;
            string name = System.IO.Path.GetFileNameWithoutExtension(chosen);
            IReadOnlyList<string> kept = await Task.Run(() => session.KeepStemsAsync(done, name));
            status.Text = "Copied into the project: " + string.Join(", ", kept) + ". Drop them on the board to use them.";
            keep.IsEnabled = false;
        }
        catch (Exception ex) when (ex is AmpleException or System.IO.IOException or UnauthorizedAccessException)
        {
            status.Text = "The stems could not be copied: " + ex.Message;
        }
    }
}
