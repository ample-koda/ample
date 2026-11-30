using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Ample.Language;

namespace Ample.Stairway;

/// <summary>
/// The seeds and the freeze ladder of a dynamic block in Properties (plan/native-studio-gaps.md I8, the web's <c>renderControls</c> in <c>web/app/controls.js</c>): the seeds
/// with their lock (unlock asks first and says what it breaks), a value typed or a 🎲, the last changes, the level (free, seeds, plan, take) written in the header, the
/// explainer, and Try several (the variants, I9).
/// </summary>
public static class SeedsPanel
{
    private static readonly System.Windows.Media.Brush Muted = EffectPlot.Paint(0x9D, 0x9D, 0x9D);

    /// <summary>The panel.</summary>
    /// <param name="block">The block as parsed.</param>
    /// <param name="template">Its template.</param>
    /// <param name="controls">The seeds of the project, or null when they cannot be reached.</param>
    /// <param name="setLevel">Writes a level (one change of the song).</param>
    /// <param name="say">Tells the person something.</param>
    /// <param name="variants">Opens the variants of the block (kind: variant, resing or rewrite), or null.</param>
    public static FrameworkElement Build(BlockNode block, TemplateSpec template, ISeedControls? controls, Action<string> setLevel, Action<string> say, Action<string>? variants)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(setLevel);
        ArgumentNullException.ThrowIfNull(say);
        StackPanel root = new() { Margin = new Thickness(6, 4, 6, 6) };
        AutomationProperties.SetName(root, "Seeds and freeze");
        string level = FreezeLadder.LevelOf(block);
        IReadOnlyList<string> names = FreezeLadder.SeedNames(template);
        StackPanel seeds = new();
        root.Children.Add(seeds);
        if (controls is null) seeds.Children.Add(Note("The seeds cannot be read here (no project store)."));
        else _ = FillSeedsAsync(seeds, block.Name, names, level, controls, say, () => FillSeedsAsync(seeds, block.Name, names, level, controls, say, null));

        WrapPanel ladder = new() { Margin = new Thickness(0, 6, 0, 0) };
        ladder.Children.Add(new TextBlock { Text = "frozen as", Foreground = Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        ComboBox choice = new() { MinWidth = 130, ItemsSource = FreezeLadder.Levels.Select(l => l.Label).ToArray() };
        choice.SelectedIndex = FreezeLadder.Levels.Select(l => l.Level).ToList().IndexOf(level);
        AutomationProperties.SetName(choice, "Frozen as");
        choice.SelectionChanged += (_, _) =>
        {
            if (choice.SelectedIndex >= 0 && FreezeLadder.Levels[choice.SelectedIndex].Level != level) setLevel(FreezeLadder.Levels[choice.SelectedIndex].Level);
        };
        ladder.Children.Add(choice);
        root.Children.Add(ladder);
        root.Children.Add(Note(FreezeLadder.Levels.First(l => l.Level == level).Meaning));
        if (controls is not null)
        {
            StackPanel explainer = new();
            root.Children.Add(explainer);
            _ = FillExplainerAsync(explainer, block, controls);   // the store is read off the UI thread (a build may hold the project)
        }

        WrapPanel buttons = new() { Margin = new Thickness(0, 6, 0, 0) };
        buttons.Children.Add(Act("Freeze the melody now", "Store the melody codes and seeds of the last take", () => setLevel("plan"), level != "plan"));
        buttons.Children.Add(Act("Bake the take", "Store the rendered audio: final until you unbake it", () => setLevel("take"), level != "take"));
        if (variants is not null)
        {
            buttons.Children.Add(Act("Try several…", "Make several takes with different seeds and choose one", () => variants("variant"), true));
            buttons.Children.Add(Act("Re-sing…", "Variants that keep the melody (performance seed only)", () => variants("resing"), true));
            buttons.Children.Add(Act("Re-write…", "Variants with new melodies", () => variants("rewrite"), true));
        }

        root.Children.Add(buttons);
        return root;
    }

    // the seeds: read from the store (off the UI thread), drawn with their fields, lock and dice
    private static async Task FillSeedsAsync(StackPanel host, string block, IReadOnlyList<string> names, string level, ISeedControls controls, Action<string> say, Func<Task>? again)
    {
        IReadOnlyList<SeedView> seeds;
        IReadOnlyList<SeedChangeView> history;
        try
        {
            seeds = await Task.Run(() => controls.SeedsAsync(block, names)).ConfigureAwait(true);
            history = await Task.Run(() => controls.HistoryAsync(block, names)).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or Ample.Core.Abstractions.AmpleException)
        {
            host.Children.Clear();
            host.Children.Add(Note("The seeds cannot be read: " + ex.Message));
            return;
        }

        Func<Task> refill = again ?? (() => FillSeedsAsync(host, block, names, level, controls, say, null));
        host.Children.Clear();
        bool unlocked = seeds.Any(s => !s.Locked);
        host.Children.Add(Note(unlocked
            ? "Unlocked: you can edit. " + FreezeLadder.SeedWarning(level)
            : "Locked: the seeds stay as they are, so the same take comes back (same tool and computer). Unlock to change them; the old ones are kept."));
        foreach (SeedView seed in seeds)
        {
            WrapPanel line = new() { Margin = new Thickness(0, 2, 0, 0) };
            line.Children.Add(new TextBlock { Text = FreezeLadder.SeedLabel(seed.Name), MinWidth = 140, VerticalAlignment = VerticalAlignment.Center, Foreground = Muted });
            TextBox value = new() { Text = seed.Value.ToString(CultureInfo.InvariantCulture), MinWidth = 160, IsEnabled = unlocked, Margin = new Thickness(0, 0, 4, 0) };
            AutomationProperties.SetName(value, FreezeLadder.SeedLabel(seed.Name));
            string start = value.Text;
            async Task Commit()
            {
                if (value.Text.Trim() == start) return;
                if (FreezeLadder.ParseSeed(value.Text) is not ulong typed)
                {
                    say("A seed is an unsigned 64-bit whole number.");
                    value.Text = start;
                    return;
                }

                await Run(() => controls.ChangeAsync(block, seed.Name, "set", typed), say).ConfigureAwait(true);
                say($"{FreezeLadder.SeedLabel(seed.Name)} changed. {FreezeLadder.SeedWarning(level)}");
                await refill().ConfigureAwait(true);
            }

            value.LostKeyboardFocus += (_, _) => _ = Commit();
            value.KeyDown += (_, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Enter) _ = Commit();
            };
            line.Children.Add(value);
            if (unlocked)
            {
                line.Children.Add(Act("🎲", "A random seed", async () =>
                {
                    await Run(() => controls.ChangeAsync(block, seed.Name, "randomize"), say).ConfigureAwait(true);
                    say($"{FreezeLadder.SeedLabel(seed.Name)} randomized. {FreezeLadder.SeedWarning(level)}");
                    await refill().ConfigureAwait(true);
                }, true));
            }

            host.Children.Add(line);
        }

        host.Children.Add(unlocked
            ? Act("Lock the seeds", "The seeds stay as they are", async () =>
            {
                foreach (SeedView s in seeds) await Run(() => controls.ChangeAsync(block, s.Name, "lock"), say).ConfigureAwait(true);
                await refill().ConfigureAwait(true);
            }, true)
            : Act("Unlock to edit…", "Change the seeds; the old ones are kept in the seed history", async () =>
            {
                string question = FreezeLadder.SeedWarning(level) + "\n\nThe old seeds are kept in the seed history, so you can always come back to them.";
                if (MessageBox.Show(question, "Unlock the seeds of " + block + "?", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
                foreach (SeedView s in seeds) await Run(() => controls.ChangeAsync(block, s.Name, "unlock"), say).ConfigureAwait(true);
                await refill().ConfigureAwait(true);
            }, true));
        foreach (SeedChangeView h in history.TakeLast(5).Reverse())
        {
            host.Children.Add(Note(string.Create(CultureInfo.InvariantCulture, $"{FreezeLadder.SeedLabel(h.Name)}: {h.Old} → {h.New} ({h.Reason})")));
        }
    }

    // the explainer: if I change X, what happens at this level, and its warnings
    private static async Task FillExplainerAsync(StackPanel host, BlockNode block, ISeedControls controls)
    {
        (IReadOnlyList<string> Warnings, IReadOnlyList<(string Edit, string Outcome)> Effects) found;
        try
        {
            found = await Task.Run(() => controls.Explain(block)).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or Ample.Core.Abstractions.AmpleException)
        {
            host.Children.Add(Note("The explainer cannot be read: " + ex.Message));
            return;
        }

        foreach (string w in found.Warnings) host.Children.Add(Note("▲ " + w, EffectPlot.Paint(0xF4, 0x87, 0x71)));
        Grid table = new() { Margin = new Thickness(0, 4, 0, 0) };
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        AutomationProperties.SetName(table, "If I change, what happens");
        int row = 0;
        foreach ((string edit, string outcome) in found.Effects.Prepend(("if I change…", "what happens")))
        {
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            TextBlock a = new() { Text = edit, FontSize = 11 };
            TextBlock b = new() { Text = row == 0 ? outcome : FreezeLadder.OutcomeLabel(outcome), FontSize = 11 };
            if (row == 0)
            {
                a.Foreground = Muted;
                b.Foreground = Muted;
            }

            Grid.SetRow(a, row);
            Grid.SetRow(b, row);
            Grid.SetColumn(b, 1);
            table.Children.Add(a);
            table.Children.Add(b);
            row++;
        }

        host.Children.Add(table);
    }

    private static async Task Run(Func<Task> work, Action<string> say)
    {
        try
        {
            await Task.Run(work).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or ArgumentException or Ample.Core.Abstractions.AmpleException)
        {
            say(ex.Message);
        }
    }

    private static Button Act(string text, string tip, Action run, bool enabled)
    {
        Button button = new() { Content = text, ToolTip = tip, Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(0, 2, 6, 2), IsEnabled = enabled };
        AutomationProperties.SetName(button, text);
        button.Click += (_, _) => run();
        return button;
    }

    private static Button Act(string text, string tip, Func<Task> run, bool enabled) => Act(text, tip, () => { _ = run(); }, enabled);

    private static TextBlock Note(string text, System.Windows.Media.Brush? colour = null) =>
        new() { Text = text, Foreground = colour ?? Muted, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
}
