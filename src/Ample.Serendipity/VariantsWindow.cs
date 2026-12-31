using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>What the variants window keeps of a take for the person: a score of 0 to 100 and a flag (rej, maybe, good), for this session (the web keeps them in the browser).</summary>
public static class VariantMarks
{
    private static readonly Dictionary<string, (int? Score, string Flag)> Marks = new(StringComparer.Ordinal);

    /// <summary>The mark of a take.</summary>
    /// <param name="takeId">The take.</param>
    public static (int? Score, string Flag) Of(string takeId) => Marks.TryGetValue(takeId, out (int?, string) m) ? m : (null, string.Empty);

    /// <summary>Sets the score of a take (0 to 100; a text that is no number takes it away).</summary>
    /// <param name="takeId">The take.</param>
    /// <param name="typed">The score as typed.</param>
    public static void Score(string takeId, string? typed)
    {
        (int? _, string flag) = Of(takeId);
        int? score = int.TryParse((typed ?? string.Empty).Trim(), System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out int n)
            ? Math.Clamp(n, 0, 100)
            : null;
        Marks[takeId] = (score, flag);
    }

    /// <summary>Flags a take, or takes the flag away when it has it already.</summary>
    /// <param name="takeId">The take.</param>
    /// <param name="flag">rej, maybe or good.</param>
    public static void Flag(string takeId, string flag)
    {
        (int? score, string now) = Of(takeId);
        Marks[takeId] = (score, now == flag ? string.Empty : flag);
    }

    /// <summary>The kind of variants a choice of the window stands for (the web's KINDS).</summary>
    /// <param name="vary">both, performance or melody.</param>
    public static string KindOf(string vary) => vary switch { "performance" => "resing", "melody" => "rewrite", _ => "variant" };

    /// <summary>The changes to write when a variant is applied and picked: its parameters, not its seed.</summary>
    /// <param name="variant">The variant.</param>
    public static IReadOnlyList<(string Name, string Value)> Apply(VariantView variant)
    {
        ArgumentNullException.ThrowIfNull(variant);
        return [.. variant.Changes.Where(c => c.Name != "$seed").Select(c => (c.Name, c.To))];
    }
}

/// <summary>
/// The variants of a block (plan/native-studio-gaps.md I9, the web's <c>web/app/variants.js</c>): make several takes (variant, re-sing, re-write; 2, 4, 8 or 20) with
/// the chosen fields changed, listen to each, score and flag it, keep, discard, apply and pick; and A/B: two takes play from the same place and Switch swaps the one
/// that is heard at once (a short crossfade on the one output, so they stay in time).
/// </summary>
public sealed class VariantsWindow : Window
{
    private readonly SongDocument song;
    private readonly string block;
    private readonly IVariantControls controls;
    private readonly StackPanel cards = new();
    private readonly Controls.PathTextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
    private readonly WrapPanel fieldsPanel = new();
    private readonly Controls.PathTextBlock proposal = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11, Opacity = 0.8 };
    private readonly TakePlayer player = new("variants");
    private readonly List<string> fields = [];
    private Stream? playing;
    private string vary;
    private int count = 4;
    private CancellationTokenSource? running;
    private string? a;
    private string? b;
    private string heard = "A";

    /// <summary>Initializes a new instance of the <see cref="VariantsWindow"/> class.</summary>
    /// <param name="song">The song.</param>
    /// <param name="block">The block.</param>
    /// <param name="controls">The variants of the project.</param>
    /// <param name="kind">variant, resing or rewrite.</param>
    public VariantsWindow(SongDocument song, string block, IVariantControls controls, string kind)
    {
        this.song = song ?? throw new ArgumentNullException(nameof(song));
        this.block = block;
        this.controls = controls ?? throw new ArgumentNullException(nameof(controls));
        vary = kind switch { "resing" => "performance", "rewrite" => "melody", _ => "both" };
        Title = "Variants of " + block;
        Width = 760;
        Height = 620;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetName(this, "Variants of " + block);
        WrapPanel bar = new();
        Button make = new() { Content = "Make variants", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 6, 0) };
        AutomationProperties.SetName(make, "Make variants");
        make.Click += (_, _) => _ = MakeAsync();
        ComboBox varyBox = new() { ItemsSource = (string[])["Variant", "Re-sing (seed path)", "Re-write (seed path)"], Margin = new Thickness(0, 0, 6, 0) };
        string[] varies = ["both", "performance", "melody"];
        varyBox.SelectedIndex = Array.IndexOf(varies, vary);
        AutomationProperties.SetName(varyBox, "What should differ");
        varyBox.SelectionChanged += (_, _) =>
        {
            vary = varies[Math.Max(0, varyBox.SelectedIndex)];
            _ = PreviewAsync();
        };
        int[] counts = [2, 4, 8, 20];
        ComboBox countBox = new() { ItemsSource = counts.Select(c => c + " takes").ToArray(), SelectedIndex = 1, Margin = new Thickness(0, 0, 6, 0) };
        AutomationProperties.SetName(countBox, "How many takes");
        countBox.SelectionChanged += (_, _) =>
        {
            count = counts[Math.Max(0, countBox.SelectedIndex)];
            _ = PreviewAsync();
        };
        Button cancel = new() { Content = "Cancel current take", Padding = new Thickness(6, 2, 6, 2) };
        AutomationProperties.SetName(cancel, "Cancel current take");
        cancel.Click += (_, _) => running?.Cancel();
        bar.Children.Add(make);
        bar.Children.Add(varyBox);
        bar.Children.Add(countBox);
        bar.Children.Add(cancel);
        WrapPanel abBar = new() { Margin = new Thickness(0, 6, 0, 0) };
        Button playBoth = new() { Content = "▶ A/B", Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 6, 0), ToolTip = "Play A; Switch hears B at the same place" };
        AutomationProperties.SetName(playBoth, "Play A/B");
        playBoth.Click += (_, _) => _ = PlayAbAsync();
        Button swap = new() { Content = "Switch A/B", Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 6, 0) };
        AutomationProperties.SetName(swap, "Switch A/B");
        swap.Click += (_, _) => _ = SwitchAsync();
        Button stop = new() { Content = "■ Stop", Padding = new Thickness(6, 2, 6, 2) };
        AutomationProperties.SetName(stop, "Stop");
        stop.Click += (_, _) => StopPlaying();
        abBar.Children.Add(playBoth);
        abBar.Children.Add(swap);
        abBar.Children.Add(stop);
        StackPanel top = new() { Margin = new Thickness(12) };
        top.Children.Add(bar);
        top.Children.Add(status);
        top.Children.Add(new TextBlock { Text = "What should vary?", Margin = new Thickness(0, 4, 0, 2) });
        top.Children.Add(fieldsPanel);
        top.Children.Add(proposal);
        top.Children.Add(abBar);
        DockPanel root = new();
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        root.Children.Add(new ScrollViewer { Content = cards, Margin = new Thickness(12, 0, 12, 12), VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        Closed += (_, _) =>
        {
            running?.Cancel();
            StopPlaying();
            player.Dispose();
        };
        Loaded += (_, _) =>
        {
            FillFields();
            _ = RefreshAsync();
        };
    }

    private (AmpleDocument Doc, BlockNode Node, TemplateSpec Template)? Current()
    {
        if (song.Parsed is not { } doc || doc.Blocks.FirstOrDefault(n => n.Name == block) is not { } node) return null;
        return song.Session.Spec.Templates.TryGetValue(node.Type, out TemplateSpec? t) ? (doc, node, t) : null;
    }

    private void FillFields()
    {
        fieldsPanel.Children.Clear();
        if (Current() is not { } now) return;
        IReadOnlyList<VariantFieldView> offered = controls.Fields(now.Node, now.Template);
        if (fields.Count == 0) fields.AddRange(offered.Where(f => f.Kind is "seed" or "renderer-seed").Select(f => f.Name));
        foreach (VariantFieldView f in offered)
        {
            CheckBox box = new() { Content = $"{f.Label} ({f.Name})", IsChecked = fields.Contains(f.Name), Margin = new Thickness(0, 0, 10, 2) };
            box.Click += (_, _) =>
            {
                if (box.IsChecked == true) fields.Add(f.Name);
                else fields.Remove(f.Name);
                _ = PreviewAsync();
            };
            fieldsPanel.Children.Add(box);
        }

        _ = PreviewAsync();
    }

    private async Task PreviewAsync()
    {
        if (Current() is not { } now || fields.Count == 0)
        {
            proposal.Text = "Choose one or more fields; with none selected, no takes will be made.";
            return;
        }

        try
        {
            IReadOnlyList<IReadOnlyList<(string Name, string From, string To)>> list = await Task.Run(() =>
                controls.PreviewAsync(now.Doc, block, count, VariantMarks.KindOf(vary), [.. fields], now.Template)).ConfigureAwait(true);
            proposal.Text = string.Join("\n", list.Select((changes, i) => $"#{i + 1}: " + string.Join(" · ", changes.Select(c => $"{c.Name} {c.From} → {c.To}"))));
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or Ample.Core.Abstractions.AmpleException)
        {
            proposal.Text = ex.Message;
        }
    }

    private async Task MakeAsync()
    {
        if (running is not null) return;
        if (fields.Count == 0)
        {
            status.Text = "Select at least one field to vary.";
            return;
        }

        if (Current() is not { } now) return;
        string text = song.Text;
        CancellationTokenSource cancel = new();
        running = cancel;
        try
        {
            for (int i = 0; i < count && !cancel.IsCancellationRequested; i++)
            {
                if (song.Text != text) throw new InvalidOperationException("The song changed; the remaining takes were stopped. Completed takes stay in the list.");
                status.Text = $"Making take {i + 1} of {count} of {block}…";
                int index = i;
                await Task.Run(() => controls.MakeAsync(now.Doc, block, index, VariantMarks.KindOf(vary), [.. fields], now.Template, cancel.Token), cancel.Token).ConfigureAwait(true);
                await RefreshAsync().ConfigureAwait(true);
            }

            status.Text = cancel.IsCancellationRequested ? "Stopped. Completed takes remain in the list." : $"{count} takes made. Repeating this request gives the same values.";
        }
        catch (OperationCanceledException)
        {
            status.Text = "Stopped. Completed takes remain in the list.";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or Ample.Core.Abstractions.AmpleException)
        {
            status.Text = ex.Message;
        }
        finally
        {
            running = null;
            cancel.Dispose();
            await RefreshAsync().ConfigureAwait(true);
        }
    }

    private async Task RefreshAsync()
    {
        (IReadOnlyList<VariantView> variants, string? selected) list;
        try
        {
            list = await Task.Run(() => controls.VariantsAsync(block)).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or Ample.Core.Abstractions.AmpleException)
        {
            status.Text = ex.Message;
            return;
        }

        cards.Children.Clear();
        foreach (VariantView v in list.variants.Where(x => x.State != "discarded"))
        {
            cards.Children.Add(Card(v, list.selected == v.TakeId));
        }

        if (cards.Children.Count == 0) cards.Children.Add(new TextBlock { Text = "No variants yet. Make variants renders several takes with seeds derived from the master seed.", Opacity = 0.8 });
    }

    private Border Card(VariantView v, bool picked)
    {
        (int? score, string flag) = VariantMarks.Of(v.TakeId);
        StackPanel body = new();
        string id = v.TakeId.Length > 8 ? v.TakeId[..8] : v.TakeId;
        body.Children.Add(new TextBlock { Text = $"#{v.Index + 1}  {id}  {v.State}{(picked ? "  (picked)" : string.Empty)}{(flag.Length > 0 ? "  " + flag : string.Empty)}" });
        string differs = string.Join(" · ", v.Changes.Select(c => $"{c.Name}: {c.From} → {c.To}"));
        if (v.Changes.Count > 0) body.Children.Add(new TextBlock { Text = differs, FontSize = 11, Opacity = 0.8, TextWrapping = TextWrapping.Wrap });
        WrapPanel row = new() { Margin = new Thickness(0, 3, 0, 0) };
        row.Children.Add(Act("▶", $"Play take {v.Index + 1}", () => _ = PlayAsync(v.TakeId, false)));
        TextBox scoreBox = new()
        {
            Text = score?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
            Width = 40,
            Margin = new Thickness(0, 0, 6, 0),
            ToolTip = "Your score 0-100",
        };
        AutomationProperties.SetName(scoreBox, $"Score of take {v.Index + 1}");
        scoreBox.LostKeyboardFocus += (_, _) => VariantMarks.Score(v.TakeId, scoreBox.Text);
        row.Children.Add(scoreBox);
        foreach ((string f, string t) in new[] { ("rej", "✕"), ("maybe", "?"), ("good", "✓") })
        {
            row.Children.Add(Act(t, $"Mark take {v.Index + 1} {f}", () =>
            {
                VariantMarks.Flag(v.TakeId, f);
                _ = RefreshAsync();
            }));
        }

        row.Children.Add(Act(v.State == "kept" ? "kept ✓" : "keep", $"Keep take {v.Index + 1}", () => _ = ActAsync(v.TakeId, "keep")));
        row.Children.Add(Act("discard", $"Discard take {v.Index + 1}", () => _ = ActAsync(v.TakeId, "discard")));
        row.Children.Add(Act("apply & pick", $"Apply and pick take {v.Index + 1}", () =>
        {
            IReadOnlyList<(string Name, string Value)> changes = VariantMarks.Apply(v);
            if (changes.Count > 0) song.SetParameters(block, changes, $"{block}: the values of variant {v.Index + 1}");
            _ = ActAsync(v.TakeId, "select");
        }));
        row.Children.Add(Act(a == v.TakeId ? "A ✓" : "A", $"Take {v.Index + 1} as A", () =>
        {
            a = a == v.TakeId ? null : v.TakeId;
            _ = RefreshAsync();
        }));
        row.Children.Add(Act(b == v.TakeId ? "B ✓" : "B", $"Take {v.Index + 1} as B", () =>
        {
            b = b == v.TakeId ? null : v.TakeId;
            _ = RefreshAsync();
        }));
        body.Children.Add(row);
        Border card = new()
        {
            Child = body,
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 0, 0, 6),
            BorderThickness = new Thickness(picked ? 2 : 1),
            BorderBrush = picked ? EffectPlot.Paint(0x00, 0x7A, 0xCC) : EffectPlot.Paint(0x3F, 0x3F, 0x46),
            Opacity = flag == "rej" ? 0.55 : 1,
        };
        AutomationProperties.SetName(card, $"Variant {v.Index + 1}");
        return card;
    }

    private async Task ActAsync(string takeId, string action)
    {
        try
        {
            await Task.Run(() => controls.ActAsync(block, takeId, action)).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or Ample.Core.Abstractions.AmpleException)
        {
            status.Text = ex.Message;
        }

        await RefreshAsync().ConfigureAwait(true);
    }

    // a take on the window's player; swap keeps the place in the music (A/B)
    private async Task PlayAsync(string takeId, bool swap)
    {
        Stream stream;
        try
        {
            if (await Task.Run(() => controls.AudioOfAsync(takeId)).ConfigureAwait(true) is not { } data)
            {
                status.Text = "That take has no sound.";
                return;
            }

            stream = await Task.Run(() => song.Session.OpenBlockSound(new WaveSource(block, data), CancellationToken.None)).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or InvalidDataException or Ample.Core.Abstractions.AmpleException)
        {
            status.Text = "The take cannot be read: " + ex.Message;
            return;
        }

        Stream? before = playing;
        playing = stream;
        if (swap && player.Playing)
        {
            player.SwapTo(stream, TakePlayer.SwapPoint.Now, 0);
            player.ReleaseWhenDone(before);
        }
        else
        {
            player.Stop();
            before?.Dispose();
            player.Play(stream, TimeSpan.Zero);
        }
    }

    private async Task PlayAbAsync()
    {
        if (a is null || b is null)
        {
            status.Text = "Choose a take as A and one as B first.";
            return;
        }

        heard = "A";
        await PlayAsync(a, false).ConfigureAwait(true);
        status.Text = "Listening to A.";
    }

    private async Task SwitchAsync()
    {
        if (a is null || b is null || !player.Playing) return;
        heard = heard == "A" ? "B" : "A";
        await PlayAsync(heard == "A" ? a : b, true).ConfigureAwait(true);
        status.Text = "Listening to " + heard + ".";
    }

    private void StopPlaying()
    {
        player.Stop();
        playing?.Dispose();
        playing = null;
    }

    private static Button Act(string text, string name, Action run)
    {
        Button button = new() { Content = text, Padding = new Thickness(5, 0, 5, 0), Margin = new Thickness(0, 0, 4, 0) };
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => run();
        return button;
    }
}
