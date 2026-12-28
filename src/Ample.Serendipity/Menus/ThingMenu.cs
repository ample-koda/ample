using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>An action of a right-click menu, as the search and the command palette offer it.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Inside">The submenu or the row it is in, or empty.</param>
/// <param name="Keys">The keys that do the same, or empty.</param>
/// <param name="Hint">What it does.</param>
/// <param name="Item">The item that does it.</param>
internal sealed record MenuAction(string Name, string Inside, string Keys, string Hint, MenuItem Item);

/// <summary>
/// The look of every right-click menu. A view puts its items in a menu in any order; this puts them in the order of <see cref="MenuPlan"/>, with the submenus, the
/// rows of icon buttons, the colour row, the help of the info line and, from nine actions on, a field to search in.
/// </summary>
internal static class ThingMenu
{
    /// <summary>From how many actions a menu has a field to search in.</summary>
    public const int SearchFrom = 9;

    private const int Most = 9;

    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached("State", typeof(State), typeof(ThingMenu), new PropertyMetadata(null));

    /// <summary>Arranges a menu that was just made, and opens it.</summary>
    /// <param name="menu">The menu.</param>
    /// <param name="plan">The name of its plan.</param>
    public static void Open(ContextMenu menu, string plan)
    {
        ArgumentNullException.ThrowIfNull(menu);
        if (menu.Items.Count == 0) return;
        Arrange(menu, plan);
        menu.IsOpen = true;
    }

    /// <summary>Arranges a menu that stays every time it opens, after what fills it then; what fills it finds its own items again when it is closed.</summary>
    /// <param name="menu">The menu.</param>
    /// <param name="plan">The name of its plan.</param>
    public static void Keep(ContextMenu menu, string plan)
    {
        ArgumentNullException.ThrowIfNull(menu);
        if (menu.GetValue(StateProperty) is State) return;
        State state = StateOf(menu);
        menu.Opened += (_, _) => menu.Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>   // before it is drawn, after every handler that fills it
        {
            if (!menu.IsOpen) return;
            Arrange(menu, plan);
            state.Begin();
        });
        menu.Closed += (_, _) => state.PutBack();
    }

    /// <summary>Puts the items of a menu in the order of its plan.</summary>
    /// <param name="menu">The menu.</param>
    /// <param name="plan">The name of the plan.</param>
    public static void Arrange(ContextMenu menu, string plan)
    {
        ArgumentNullException.ThrowIfNull(menu);
        State state = StateOf(menu);
        state.PutBack();
        state.Remember(menu);
        IReadOnlyList<PlanLine> lines = MenuPlan.All[plan];
        Pool pool = new(menu, state);
        List<Control> made;
        if (lines.Count == 0)
        {
            foreach (object other in menu.Items) if (other is not Control) return;   // a menu that draws something of its own
            pool.Rest();   // the names, with their keys beside them
            made = [.. menu.Items.OfType<Control>()];
        }
        else
        {
            made = Made(lines, pool);
            state.Unplanned = [.. pool.Left()];
            AddLeft(made, pool);
        }

        Tidy(made);
        menu.Items.Clear();
        foreach (Control item in made) menu.Items.Add(item);
        foreach (MenuItem item in made.OfType<MenuItem>()) Say(item);
        state.Actions = [.. Actions(menu)];
        if (state.Actions.Count < SearchFrom) return;
        MenuSearch search = new();
        search.Changed += () => state.Find(search.Text);
        state.Search = search;
        menu.Items.Insert(0, search);
    }

    /// <summary>What a menu offers, with what is in its submenus and rows.</summary>
    /// <param name="menu">The menu, arranged.</param>
    /// <returns>The actions, from top to bottom.</returns>
    public static IEnumerable<MenuAction> Actions(ItemsControl menu)
    {
        ArgumentNullException.ThrowIfNull(menu);
        return Under(menu, string.Empty);
    }

    /// <summary>The items no line of the plan names (for a test): they stand before the help.</summary>
    /// <param name="menu">The menu, arranged.</param>
    /// <returns>Their names.</returns>
    internal static IReadOnlyList<string> Unplanned(ContextMenu menu) => StateOf(menu).Unplanned;

    /// <summary>Gives a menu back the items of the view, as they were.</summary>
    /// <param name="menu">The menu.</param>
    internal static void PutBack(ContextMenu menu) => StateOf(menu).PutBack();

    /// <summary>The item that is chosen when the menu opens, or after something was typed.</summary>
    /// <param name="menu">The menu, arranged.</param>
    /// <returns>The item.</returns>
    internal static MenuItem? FirstOf(ContextMenu menu) => StateOf(menu).First();

    /// <summary>A key with a letter was pressed while the menu is open.</summary>
    /// <param name="menu">The menu.</param>
    /// <param name="text">The letter.</param>
    /// <returns>Whether it went into the field.</returns>
    internal static bool Type(ContextMenu menu, string text) => StateOf(menu).Type(text);

    /// <summary>Backspace was pressed while the menu is open.</summary>
    /// <param name="menu">The menu.</param>
    /// <param name="all">Whether everything goes (Ctrl).</param>
    /// <returns>Whether the field had something.</returns>
    internal static bool Back(ContextMenu menu, bool all) => StateOf(menu).Back(all);

    /// <summary>The field to search in, or null when the menu is short.</summary>
    /// <param name="menu">The menu, arranged.</param>
    /// <returns>The field.</returns>
    internal static MenuSearch? SearchOf(ContextMenu menu) => StateOf(menu).Search;

    /// <summary>The actions that match what was typed, the best first.</summary>
    /// <param name="all">The actions.</param>
    /// <param name="typed">What was typed.</param>
    /// <returns>The matches.</returns>
    internal static IReadOnlyList<MenuAction> Matches(IEnumerable<MenuAction> all, string typed)
    {
        string[] words = typed.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [];
        return
        [
            .. all.Select(a => (Action: a, Name: a.Name.ToLowerInvariant()))
                .Where(a => words.All(w => $"{a.Name} {a.Action.Inside.ToLowerInvariant()}".Replace("colour", "colour color", StringComparison.Ordinal).Contains(w, StringComparison.Ordinal)))
                .OrderBy(a => a.Name.StartsWith(words[0], StringComparison.Ordinal) ? 0
                    : (" " + a.Name).Contains(" " + words[0], StringComparison.Ordinal) ? 1 : a.Name.Contains(words[0], StringComparison.Ordinal) ? 2 : 3)
                .Select(a => a.Action),
        ];
    }

    private static State StateOf(ContextMenu menu)
    {
        if (menu.GetValue(StateProperty) is State has) return has;
        State state = new(menu);
        menu.SetValue(StateProperty, state);
        return state;
    }

    private static IEnumerable<MenuAction> Under(ItemsControl list, string inside)
    {
        foreach (MenuItem item in list.Items.OfType<MenuItem>())
        {
            if (item is MenuIconRow row)
            {
                foreach (MenuIconButton button in row.Buttons)
                    yield return new(button.Says, row.Label, AutomationProperties.GetAcceleratorKey(button), Hint.GetText(button) ?? string.Empty, button.Source);
            }
            else if (item.Items.Count > 0)
            {
                foreach (MenuAction action in Under(item, NameOf(item))) yield return action;
            }
            else if (NameOf(item) is { Length: > 0 } name && Caption(item) is false)
            {
                yield return new(name, inside, item.InputGestureText ?? string.Empty, Hint.GetText(item) ?? string.Empty, item);
            }
        }
    }

    private static readonly DependencyProperty CaptionProperty = DependencyProperty.RegisterAttached("Caption", typeof(bool), typeof(ThingMenu), new PropertyMetadata(false));

    private static bool Caption(MenuItem item) => (bool)item.GetValue(CaptionProperty);

    /// <summary>The name of an item as people read it.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The name, or empty.</returns>
    internal static string NameOf(MenuItem item) => item.Header switch
    {
        string text => text.Replace("__", "_", StringComparison.Ordinal),
        TextBlock { Text: { } text } => text,
        _ => AutomationProperties.GetName(item),
    };

    private static List<Control> Made(IReadOnlyList<PlanLine> lines, Pool pool)
    {
        List<Control> made = [];
        foreach (PlanLine line in lines)
        {
            switch (line.Kind)
            {
                case PlanKind.Line:
                    made.Add(new Separator());
                    break;
                case PlanKind.Item:
                    made.AddRange(pool.Take(line).Select(t => t.Item));
                    break;
                case PlanKind.Caption:
                    foreach ((MenuItem item, _) in pool.Take(line))
                    {
                        item.SetValue(CaptionProperty, true);
                        made.Add(item);
                    }

                    break;
                case PlanKind.Colour:
                    if (pool.Colour() is { } colour) made.Add(colour.Row());
                    break;
                case PlanKind.Icons:
                    made.AddRange(Icons(line, pool));
                    break;
                default:
                    made.AddRange(Submenu(line, pool));
                    break;
            }
        }

        return made;
    }

    // one button alone is an ordinary item: a row is worth its place from two on
    private static IEnumerable<Control> Icons(PlanLine line, Pool pool)
    {
        List<(MenuItem Item, PlanLine Line)> found = [.. line.Inside!.SelectMany(b => pool.Take(b).Select(t => (t.Item, b)))];
        if (found.Count < 2) return found.Select(f => (Control)f.Item);
        return
        [
            new MenuIconRow(line.From, found.Select(f => new MenuIconButton(f.Item, NameOf(f.Item), f.Item.InputGestureText ?? string.Empty, MenuIconButton.Face(f.Line.Icon!))
            {
                IsOn = f.Item.IsChecked,
            })),
        ];
    }

    // a submenu with one item is that item, with a name that says enough on its own
    private static List<Control> Submenu(PlanLine line, Pool pool)
    {
        List<(Control Control, string? Alone)> inside = [];
        foreach (PlanLine one in line.Inside!)
        {
            if (one.Kind == PlanKind.Line) inside.Add((new Separator(), null));
            else inside.AddRange(pool.Take(one).Select(t => ((Control)t.Item, t.Alone)));
        }

        List<Control> items = [.. inside.Select(i => i.Control)];
        Tidy(items);
        if (items.Count == 0) return [];
        if (items is [MenuItem only])
        {
            if (inside.First(i => ReferenceEquals(i.Control, only)).Alone is { } alone) pool.Name(only, alone);
            return [only];
        }

        MenuItem menu = new() { Header = Marked(line.From) };
        foreach (Control item in items) menu.Items.Add(item);
        return [menu];
    }

    private static void AddLeft(List<Control> made, Pool pool)
    {
        List<MenuItem> left = pool.Rest();
        if (left.Count == 0) return;
        int at = made.FindIndex(c => c is MenuItem m && NameOf(m).StartsWith("Help for", StringComparison.Ordinal));
        if (at < 0) at = made.FindLastIndex(c => c is Separator);
        if (at < 0) at = made.Count;
        made.InsertRange(at, left);
    }

    // no line at the start, at the end, or after another line
    private static void Tidy(List<Control> items)
    {
        for (int i = items.Count - 1; i >= 0; i--)
        {
            if (items[i] is Separator && (i == items.Count - 1 || i == 0 || items[i - 1] is Separator)) items.RemoveAt(i);
        }
    }

    private static void Say(MenuItem item)
    {
        if (item is MenuIconRow) return;
        if (Hint.GetText(item) is null && !Caption(item) && MenuPlan.HintOf(NameOf(item)) is { } hint) Hint.SetText(item, hint);
        foreach (MenuItem child in item.Items.OfType<MenuItem>()) Say(child);
    }

    // a name with _ in it is a name and no access key
    private static string Marked(string name) => name.Replace("_", "__", StringComparison.Ordinal);

    /// <summary>The items of a menu while they are given their places.</summary>
    private sealed class Pool
    {
        private readonly State state;
        private readonly List<Entry> all = [];

        public Pool(ItemsControl menu, State state)
        {
            this.state = state;
            Add(menu, string.Empty, null);
        }

        public MenuColourItem? Colour()
        {
            if (all.FirstOrDefault(e => !e.Gone && e.Item is MenuColourItem) is not { } found) return null;
            found.Used = true;
            return (MenuColourItem)found.Item;
        }

        public IEnumerable<(MenuItem Item, string? Alone)> Take(PlanLine line)
        {
            List<(MenuItem Item, string? Alone)> taken = [];
            foreach (Entry entry in all)
            {
                if (entry.Gone || entry.Item is MenuColourItem || MenuPlan.Match(line.From, entry.Path) is not { } stars) continue;
                entry.Used = true;
                (entry.Item.Parent as ItemsControl)?.Items.Remove(entry.Item);
                if (line.From != line.To || entry.Tidied) Name(entry.Item, MenuPlan.Named(line.To, stars), entry.Keys);
                Below(entry.Item);
                taken.Add((entry.Item, line.Alone is null ? null : MenuPlan.Named(line.Alone, stars)));
            }

            return taken;
        }

        public void Name(MenuItem item, string name, string keys = "")
        {
            state.Was(item);
            if (item.Header is string) item.Header = Marked(name);
            if (keys.Length > 0 && string.IsNullOrEmpty(item.InputGestureText)) item.InputGestureText = keys;
        }

        public IEnumerable<string> Left() => Over().Select(e => e.Path);

        // a submenu of the code whose items all have a place elsewhere is no item any more
        private IEnumerable<Entry> Over() => all.Where(e => e.Top && !e.Used && !(e.Item.Items.Count == 0 && e.Children));

        public List<MenuItem> Rest()
        {
            List<MenuItem> rest = [.. Over().Select(e => e.Item)];
            foreach (MenuItem item in rest)
            {
                (string name, string keys) = MenuPlan.Tidy(NameOf(item));
                if (item is not MenuColourItem) Name(item, name, keys);
                Below(item);
            }

            return rest;
        }

        // the names of a submenu are tidied as those of the menu are: three dots are one sign, and the keys stand beside the name
        private void Below(MenuItem item)
        {
            foreach (MenuItem child in item.Items.OfType<MenuItem>().Where(i => i is not MenuColourItem))
            {
                string raw = NameOf(child);
                (string name, string keys) = MenuPlan.Tidy(raw);
                if (name != raw) Name(child, name, keys);
                Below(child);
            }
        }

        private void Add(ItemsControl list, string path, Entry? above)
        {
            foreach (MenuItem item in list.Items.OfType<MenuItem>().Where(i => i.Visibility == Visibility.Visible))
            {
                string raw = NameOf(item);
                (string name, string keys) = MenuPlan.Tidy(raw);
                Entry entry = new(item, path + name, keys, name != raw, above) { Children = item.Items.Count > 0 };
                all.Add(entry);
                if (item.Items.Count > 0) Add(item, path + name + "/", entry);
            }
        }

        private sealed class Entry(MenuItem item, string path, string keys, bool tidied, Entry? above)
        {
            public MenuItem Item => item;

            public string Path => path;

            public string Keys => keys;

            public bool Tidied => tidied;

            public bool Top => above is null;

            public bool Children { get; init; }

            public bool Used { get; set; }

            // placed, or in a submenu that was placed as a whole
            public bool Gone => Used || above?.Gone == true;
        }
    }

    /// <summary>What a menu was before it was arranged, and what it does with the keys while it is open.</summary>
    private sealed class State
    {
        private readonly ContextMenu menu;
        private readonly List<(ItemsControl Parent, object[] Items)> places = [];
        private readonly Dictionary<MenuItem, (object Header, string Keys)> names = [];
        private readonly List<Control> found = [];
        private IInputElement? before;

        public State(ContextMenu menu)
        {
            this.menu = menu;
            menu.Opened += (_, _) =>
            {
                before = Focused();
                Begin();
            };
            menu.Closed += (_, _) => GiveBack();
            menu.PreviewTextInput += Typed;
            menu.PreviewKeyDown += Keyed;
        }

        public MenuSearch? Search { get; set; }

        public IReadOnlyList<MenuAction> Actions { get; set; } = [];

        public IReadOnlyList<string> Unplanned { get; set; } = [];

        public void Remember(ItemsControl list)
        {
            places.Add((list, [.. list.Items.Cast<object>()]));
            foreach (MenuItem item in list.Items.OfType<MenuItem>().Where(i => i.Items.Count > 0 && i.ItemsSource is null)) Remember(item);
        }

        public void Was(MenuItem item) => names.TryAdd(item, (item.Header, item.InputGestureText));

        /// <summary>Puts the items back as the view left them.</summary>
        public void PutBack()
        {
            found.Clear();
            Search = null;
            if (places.Count == 0) return;
            foreach (MenuItem made in menu.Items.OfType<MenuItem>().ToList()) Empty(made);
            menu.Items.Clear();
            foreach ((ItemsControl parent, object[] items) in places)
            {
                parent.Items.Clear();
                foreach (object item in items)
                {
                    if (item is FrameworkElement { Parent: ItemsControl other }) other.Items.Remove(item);
                    parent.Items.Add(item);
                }
            }

            foreach ((MenuItem item, (object header, string keys)) in names) (item.Header, item.InputGestureText) = (header, keys);
            places.Clear();
            names.Clear();
        }

        /// <summary>The first item is chosen when the menu opens: Enter runs it, Down goes to the second.</summary>
        public void Begin() => menu.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (menu.IsOpen) First()?.Focus();
        });

        /// <summary>Shows what matches, in the place of the menu.</summary>
        /// <param name="typed">What was typed.</param>
        public void Find(string typed)
        {
            Control[] own = [.. menu.Items.OfType<Control>().Where(c => c != Search && !found.Contains(c))], old = [.. found];
            found.Clear();
            if (typed.Trim().Length > 0)
            {
                foreach (MenuAction action in Matches(Actions, typed).Take(Most)) found.Add(Row(action));
                if (found.Count == 0) found.Add(new MenuItem { Header = "No action found", IsEnabled = false });
                foreach (Control row in found) menu.Items.Add(row);
            }

            foreach (MenuItem open in own.OfType<MenuItem>().Where(i => i.IsSubmenuOpen)) open.IsSubmenuOpen = false;
            Visibility shown = found.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (shown == Visibility.Visible) Show(own, shown);
            if (menu.IsOpen)
            {
                menu.UpdateLayout();
                First(found.Count > 0 ? found : own)?.Focus();   // before the item that has the keys goes: a menu without them closes
            }

            Show(own, shown);
            foreach (Control row in old) menu.Items.Remove(row);
        }

        private static void Show(Control[] items, Visibility shown)
        {
            foreach (Control item in items) item.Visibility = shown;
        }

        private static MenuItem Row(MenuAction action)
        {
            MenuItem row = new()
            {
                Header = Marked(action.Name),
                InputGestureText = action.Keys.Length > 0 ? action.Keys : action.Inside,
                IsEnabled = action.Item.IsEnabled,
                IsChecked = action.Item.IsChecked,
            };
            if (action.Item.Command is System.Windows.Input.RoutedCommand command) row.IsEnabled = command.CanExecute(action.Item.CommandParameter, action.Item.CommandTarget);
            Hint.SetText(row, action.Hint.Length > 0 ? action.Hint : null);
            row.Click += (_, _) => MenuMirror.Press(action.Item);
            return row;
        }

        public MenuItem? First(IEnumerable<Control>? among = null) =>
            (among ?? menu.Items.OfType<Control>()).OfType<MenuItem>().FirstOrDefault(i => i.IsEnabled && i.Visibility == Visibility.Visible && !Caption(i));

        private void Typed(object sender, TextCompositionEventArgs e)
        {
            if (Type(e.Text)) e.Handled = true;
        }

        public bool Type(string text)
        {
            if (Search is not { } field || text.Length == 0 || char.IsControl(text[0]) || (text == " " && field.Text.Length == 0)) return false;
            field.Text += text;
            return true;
        }

        public bool Back(bool all)
        {
            if (Search is not { Text.Length: > 0 } field) return false;
            field.Text = all ? string.Empty : field.Text[..^1];
            return true;
        }

        private void Keyed(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Back && Back(Keyboard.Modifiers.HasFlag(ModifierKeys.Control))) e.Handled = true;
        }

        private static void Empty(MenuItem made)
        {
            foreach (MenuItem child in made.Items.OfType<MenuItem>().ToList()) Empty(child);
            if (made.ItemsSource is null) made.Items.Clear();
        }

        // the keys were somewhere when the menu opened; a menu that is open itself has them only for a moment
        private IInputElement? Focused()
        {
            IInputElement? now = Keyboard.FocusedElement;
            for (DependencyObject? at = now as DependencyObject; at is not null; at = Above(at))
            {
                if (at is MenuBase) return before;
            }

            return now;
        }

        // WPF gives the keys back itself; this is for a view that was drawn again while the menu was open, or that never told it had them
        private void GiveBack()
        {
            if (before is not { } was) return;
            before = null;
            menu.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (Keyboard.FocusedElement is null or Window && was is UIElement { IsVisible: true, IsEnabled: true }) was.Focus();
            });
        }

        private static DependencyObject? Above(DependencyObject at) => LogicalTreeHelper.GetParent(at) ?? (at is Visual ? VisualTreeHelper.GetParent(at) : null);
    }
}

/// <summary>The field on top of a long menu: what is typed while the menu is open is in it, and the menu shows what matches. The keys stay on the items.</summary>
internal sealed class MenuSearch : Separator
{
    /// <summary>What was typed.</summary>
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text),
        typeof(string),
        typeof(MenuSearch),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((MenuSearch)d).Changed?.Invoke()));

    /// <summary>Initializes a new instance of the <see cref="MenuSearch"/> class.</summary>
    public MenuSearch()
    {
        SetResourceReference(StyleProperty, "MenuSearchStyle");
        Hint.SetText(this, "Type to find an action");
        AutomationProperties.SetName(this, "Find an action");
    }

    /// <summary>Raised when the text changed.</summary>
    public event Action? Changed;

    /// <summary>Gets or sets what was typed.</summary>
    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }
}

/// <summary>The colour of a thing in its menu: a sample that opens the colour picker, and a button that puts the colour of its kind back.</summary>
internal sealed class MenuColourItem : MenuItem
{
    private readonly Color? now;
    private readonly bool own;
    private readonly Action<string?> set;

    /// <summary>Initializes a new instance of the <see cref="MenuColourItem"/> class.</summary>
    /// <param name="now">The colour it has now, or null when it is not one colour.</param>
    /// <param name="own">Whether that is a colour of its own, that can go.</param>
    /// <param name="set">Gives it a colour (<c>#rrggbb</c>), or null for that of its kind.</param>
    public MenuColourItem(Color? now, bool own, Action<string?> set)
    {
        (this.now, this.own, this.set) = (now, own, set);
        Header = "Colour…";
        Click += (_, _) => Pick();
    }

    /// <summary>The row of the menu.</summary>
    /// <returns>The row.</returns>
    public MenuIconRow Row()
    {
        MenuItem reset = new() { Header = "Reset colour", IsEnabled = IsEnabled && own };
        reset.Click += (_, _) => set(null);
        return new MenuIconRow("Colour", [new(this, "Colour…", string.Empty, MenuIconButton.Sample(now)), new(reset, "Reset colour", string.Empty, MenuIconButton.Face("reset"))]);
    }

    private void Pick()
    {
        Window? owner = Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current?.MainWindow;
        if (ColourPickerWindow.Ask(owner, now) is { } colour) set(colour);
    }
}
