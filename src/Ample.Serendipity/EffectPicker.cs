using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The list of every effect with a search box and stars, beside the + of a mixer strip (issues 34, 76). Arrow keys and Enter choose, Esc closes.</summary>
public sealed class EffectPicker
{
    private readonly SpecData spec;
    private readonly Action<string> choose;
    private readonly FindField search = new() { Margin = new Thickness(0, 0, 0, 4), Padding = new Thickness(4, 2, 4, 2) };
    private readonly ListBox list = new() { Height = 320, BorderThickness = new Thickness(0) };
    private readonly Popup popup;

    /// <summary>Initializes a new instance of the <see cref="EffectPicker"/> class.</summary>
    /// <param name="spec">The blocks.</param>
    /// <param name="under">The control it opens under.</param>
    /// <param name="choose">Hears the chosen block type.</param>
    public EffectPicker(SpecData spec, UIElement under, Action<string> choose)
    {
        this.spec = spec ?? throw new ArgumentNullException(nameof(spec));
        this.choose = choose ?? throw new ArgumentNullException(nameof(choose));
        AutomationProperties.SetName(search, "Search effects");
        AutomationProperties.SetName(list, "Effects");
        DockPanel.SetDock(search, Dock.Top);
        Border frame = new() { Width = 280, Padding = new Thickness(6), BorderThickness = new Thickness(1), Child = new DockPanel { Children = { search, list } } };
        frame.SetResourceReference(Border.BackgroundProperty, "Chrome");
        frame.SetResourceReference(Border.BorderBrushProperty, "Line");
        list.SetResourceReference(Control.BackgroundProperty, "Chrome");
        list.SetResourceReference(Control.ForegroundProperty, "Text");
        popup = new Popup { Child = frame, PlacementTarget = under, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true };
        MenuToggle.Of(popup);
        search.Escaped = () => popup.IsOpen = false;
        search.TextChanged += (_, _) => Fill();
        frame.PreviewKeyDown += Key;
        list.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject at && ItemsControl.ContainerFromElement(list, at) is ListBoxItem { Tag: EffectChoice fx } && !OnStar(at)) Take(fx);
        };
        Fill();
    }

    /// <summary>Gets or sets the favourite types; null before the first star. The settings keep them.</summary>
    public static List<string>? Favourites { get; set; }

    /// <summary>Raised when the stars changed, to save them.</summary>
    public static event Action? FavouritesChanged;

    /// <summary>Opens the list.</summary>
    public void Open()
    {
        popup.IsOpen = true;
        search.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(() => search.Focus()));
    }

    private static bool OnStar(DependencyObject at)
    {
        for (DependencyObject? d = at; d is not null and not ListBoxItem; d = System.Windows.Media.VisualTreeHelper.GetParent(d))
        {
            if (d is Button) return true;
        }

        return false;
    }

    private void Take(EffectChoice fx)
    {
        popup.IsOpen = false;
        choose(fx.Id);
    }

    private void Key(object sender, KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape) popup.IsOpen = false;
        else if (e.Key == System.Windows.Input.Key.Enter && (list.SelectedItem as ListBoxItem)?.Tag is EffectChoice fx) Take(fx);
        else if (e.Key is System.Windows.Input.Key.Down or System.Windows.Input.Key.Up) Step(e.Key == System.Windows.Input.Key.Down ? 1 : -1);
        else return;
        e.Handled = true;
    }

    private void Step(int by)
    {
        List<ListBoxItem> rows = [.. list.Items.OfType<ListBoxItem>().Where(i => i.Tag is EffectChoice)];
        if (rows.Count == 0) return;
        int at = list.SelectedItem is ListBoxItem now ? rows.IndexOf(now) : -1;
        ListBoxItem next = rows[(at + by + rows.Count) % rows.Count];
        list.SelectedItem = next;
        list.ScrollIntoView(next);
    }

    private void Fill()
    {
        string? kept = ((list.SelectedItem as ListBoxItem)?.Tag as EffectChoice)?.Id;
        list.Items.Clear();
        foreach ((string group, IReadOnlyList<EffectChoice> effects) in EffectList.Of(spec, search.Text, Favourites))
        {
            list.Items.Add(new ListBoxItem { Content = group, IsEnabled = false, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 0) });
            foreach (EffectChoice fx in effects) list.Items.Add(Row(fx));
        }

        if (list.Items.Count == 0) list.Items.Add(new ListBoxItem { Content = $"No effect is called \"{search.Text.Trim()}\".", IsEnabled = false });
        list.SelectedItem = list.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag is EffectChoice fx && fx.Id == kept)
            ?? list.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag is EffectChoice);
    }

    private ListBoxItem Row(EffectChoice fx)
    {
        Button star = new() { Content = fx.Starred ? "★" : "☆", Padding = new Thickness(4, 0, 4, 0), Focusable = false, ToolTip = fx.Starred ? "Remove from the favourites" : "Add to the favourites" };
        AutomationProperties.SetName(star, "Favourite: " + fx.Title);
        star.Click += (_, _) =>
        {
            List<string> now = Favourites ?? [.. EffectList.Quick.Select(q => q.Type)];
            if (!now.Remove(fx.Id)) now.Add(fx.Id);
            Favourites = now;
            FavouritesChanged?.Invoke();
            Fill();
        };
        DockPanel.SetDock(star, Dock.Right);
        ListBoxItem row = new()
        {
            Tag = fx,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            ToolTip = fx.Description.Length > 0 ? fx.Description : null,
            Content = new DockPanel { Children = { star, new TextBlock { Text = fx.Title, VerticalAlignment = VerticalAlignment.Center } } },
        };
        AutomationProperties.SetName(row, fx.Title);
        return row;
    }

    /// <summary>The menu behind a +: the four quick choices and the list of all.</summary>
    /// <param name="under">The control it opens under.</param>
    /// <param name="spec">The blocks.</param>
    /// <param name="add">Adds an effect of a type.</param>
    /// <returns>The lines.</returns>
    internal static IEnumerable<Control> Lines(UIElement under, SpecData spec, Action<string> add)
    {
        foreach ((string type, string label) in EffectList.Quick.Where(q => spec.Templates.ContainsKey(q.Type)))
        {
            MenuItem item = new() { Header = label };
            item.Click += (_, _) => add(type);
            yield return item;
        }

        yield return new Separator();
        MenuItem all = new() { Header = "All effects…" };
        all.Click += (_, _) => under.Dispatcher.BeginInvoke(new Action(() => new EffectPicker(spec, under, add).Open()));
        yield return all;
    }
}
