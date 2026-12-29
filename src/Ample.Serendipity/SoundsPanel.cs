using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Ample.Serendipity;

/// <summary>
/// The Sounds panel: the sounds of the project and of the installed packs in one tree with a search. A click plays a sound, dragging takes it to the channel rack, the
/// Playlist, the tracks or the board, a double click or Enter makes it a channel of the rack.
/// </summary>
public sealed class SoundsPanel : DockPanel
{
    private const int MostShown = 400;
    private readonly TreeView tree = new() { BorderThickness = default, Padding = new Thickness(2) };
    private readonly TextBlock empty = NeonParts.Label("No sounds.", "Muted", 11.5);
    private readonly Button packs = NeonParts.Small("Sound packs...", "Sound packs", "Get or remove sound packs");
    private readonly FindField search;
    private IReadOnlyList<ShelfSound> sounds = [];
    private string query = string.Empty;
    private string? root;
    private int turn;
    private bool reading;
    private (Point At, ShelfSound Sound)? held;

    /// <summary>Initializes a new instance of the <see cref="SoundsPanel"/> class.</summary>
    public SoundsPanel()
    {
        SetResourceReference(BackgroundProperty, "Panel");
        tree.SetResourceReference(Control.BackgroundProperty, "Panel");
        tree.SetResourceReference(Control.ForegroundProperty, "Text");
        AutomationProperties.SetName(this, "Sounds");
        AutomationProperties.SetName(tree, "Sounds");
        AutomationProperties.SetAutomationId(tree, "SoundsTree");
        Grid box = NeonParts.SearchBox("Search sounds..", "Search sounds", typed => Search(typed), out search);
        box.Margin = new Thickness(6, 6, 6, 4);
        empty.Margin = new Thickness(10, 4, 8, 4);
        SetDock(box, Dock.Top);
        SetDock(empty, Dock.Top);
        SetDock(packs, Dock.Top);
        packs.HorizontalAlignment = HorizontalAlignment.Left;
        packs.Margin = new Thickness(8, 4, 8, 4);
        packs.Visibility = Visibility.Collapsed;
        packs.Click += (_, _) => PacksRequested?.Invoke();
        SetDock(Audition, Dock.Bottom);
        foreach (UIElement e in new UIElement[] { box, empty, packs, Audition, tree }) Children.Add(e);
        tree.PreviewMouseLeftButtonDown += (_, e) => held = SoundAt(e.OriginalSource) is { } sound ? (e.GetPosition(tree), sound) : null;
        tree.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (held is { } press && ReferenceEquals(SoundAt(e.OriginalSource), press.Sound)) Hear(press.Sound);
            held = null;
        };
        tree.PreviewMouseMove += (_, e) =>
        {
            if (held is not { } press || e.LeftButton != MouseButtonState.Pressed) return;
            Vector moved = e.GetPosition(tree) - press.At;
            if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            held = null;
            DragDrop.DoDragDrop(tree, new DataObject(DataFormats.FileDrop, new[] { press.Sound.Path }), DragDropEffects.Copy);
        };
        tree.MouseDoubleClick += (_, e) =>
        {
            if (SoundAt(e.OriginalSource) is not { } sound) return;
            Use?.Invoke(sound.Path, SoundUse.Channel);
            e.Handled = true;
        };
        tree.PreviewMouseRightButtonDown += (_, e) =>
        {
            if (ItemOf(e.OriginalSource) is { } item) item.IsSelected = true;
        };
        tree.ContextMenuOpening += (_, e) =>
        {
            e.Handled = true;
            Menu();
        };
        tree.PreviewKeyDown += OnKey;
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) Reload();
        };
    }

    /// <summary>What a sound becomes when it is used from the panel.</summary>
    public enum SoundUse
    {
        /// <summary>A channel of the channel rack.</summary>
        Channel,

        /// <summary>A clip on the Playlist.</summary>
        Clip,
    }

    /// <summary>Raised when a sound is used without dragging it.</summary>
    public event Action<string, SoundUse>? Use;

    /// <summary>Gets the player at the foot of the panel.</summary>
    internal SoundAudition Audition { get; } = new();

    /// <summary>Gets the names of the heads and sounds that are open in the tree, from the top down.</summary>
    internal IReadOnlyList<string> Shown
    {
        get
        {
            List<string> names = [];
            void Add(ItemCollection items)
            {
                foreach (TreeViewItem item in items.OfType<TreeViewItem>())
                {
                    names.Add(AutomationProperties.GetName(item));
                    if (item.IsExpanded) Add(item.Items);
                }
            }

            Add(tree.Items);
            return names;
        }
    }

    /// <summary>Asked for by the button that stands here while no pack is installed.</summary>
    internal event Action? PacksRequested;

    /// <summary>Gets what stands in the place of the sounds, or null when there are some, for a test.</summary>
    internal string? EmptyText => empty.Visibility == Visibility.Visible ? empty.Text : null;

    /// <summary>Gets whether the button of the packs shows, for a test.</summary>
    internal bool OffersPacks => packs.Visibility == Visibility.Visible;

    /// <summary>Follows the project that is open.</summary>
    /// <param name="projectRoot">Its folder, or null.</param>
    public void Show(string? projectRoot)
    {
        if (string.Equals(root, projectRoot, StringComparison.OrdinalIgnoreCase)) return;
        root = projectRoot;
        Audition.Clear();
        if (IsVisible) Reload();
        else if (sounds.Count > 0) Fill([]);
    }

    /// <summary>Shows a list of sounds.</summary>
    /// <param name="found">The sounds.</param>
    internal void Fill(IReadOnlyList<ShelfSound> found)
    {
        if (sounds.SequenceEqual(found, SameSound.Instance) && tree.Items.Count > 0) return;   // what is open and chosen stays
        sounds = found;
        Draw();
    }

    /// <summary>Shows the sounds that match.</summary>
    /// <param name="words">The search.</param>
    internal void Search(string words)
    {
        query = words;
        Draw();
    }

    private async void Reload()
    {
        int mine = ++turn;
        string? now = root;
        reading = now is not null;
        if (sounds.Count == 0) Draw();
        IReadOnlyList<ShelfSound> found = now is null ? [] : await Task.Run(() => SoundShelf.Read(now));
        if (mine != turn) return;
        reading = false;
        Fill(found);
    }

    private void Draw()
    {
        tree.Items.Clear();
        List<ShelfSound> shown = [.. sounds.Where(s => SoundShelf.Matches(s, query))];
        empty.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        empty.Text = reading && sounds.Count == 0 ? "Reading the sounds..." : query.Length > 0 ? "No matching sounds." : "No sounds.";
        packs.Visibility = !reading && sounds.All(s => s.Group[0] == SoundShelf.Project) ? Visibility.Visible : Visibility.Collapsed;   // no pack here yet
        bool searching = query.Length > 0;
        if (searching)
        {
            // a search is a flat list: the head of a sound stands behind its name
            foreach (ShelfSound sound in shown.Take(MostShown)) tree.Items.Add(Row(sound, string.Join(" / ", sound.Group)));
            return;
        }

        Branch(tree.Items, shown, 0);
    }

    // the heads of one level; a head gets its rows when it is opened first
    private static void Branch(ItemCollection into, IReadOnlyList<ShelfSound> under, int level)
    {
        foreach (IGrouping<string, ShelfSound> head in under.Where(s => s.Group.Count > level).GroupBy(s => s.Group[level]))
        {
            List<ShelfSound> inside = [.. head];
            TreeViewItem item = new() { Header = Line(head.Key, inside.Count.ToString(System.Globalization.CultureInfo.CurrentCulture)) };
            AutomationProperties.SetName(item, head.Key);
            item.Items.Add(new TreeViewItem());
            item.Expanded += (_, _) =>
            {
                if (item.Tag is not null) return;
                item.Tag = "open";
                item.Items.Clear();
                Branch(item.Items, inside, level + 1);
            };
            into.Add(item);
        }

        foreach (ShelfSound sound in under.Where(s => s.Group.Count == level)) into.Add(Row(sound, null));
    }

    private static TreeViewItem Row(ShelfSound sound, string? from)
    {
        TreeViewItem item = new()
        {
            Header = Line(sound.Name, from),
            Tag = sound,
            ToolTip = System.IO.Path.GetFileName(sound.Path) + ": click to hear it, drag it to a channel, the Playlist or the board",
        };
        AutomationProperties.SetName(item, sound.Name);
        return item;
    }

    private static StackPanel Line(string name, string? note)
    {
        StackPanel line = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 1) };
        line.Children.Add(new TextBlock { Text = name });
        if (note is null) return line;
        TextBlock behind = NeonParts.Label(note, "Muted", 11);
        behind.Margin = new Thickness(8, 0, 0, 0);
        behind.VerticalAlignment = VerticalAlignment.Center;
        line.Children.Add(behind);
        return line;
    }

    private void Hear(ShelfSound sound) => Audition.Choose(sound.Path);

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (tree.SelectedItem is not TreeViewItem { Tag: ShelfSound sound } || Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.Key == Key.Space) Hear(sound);
        else if (e.Key == Key.Enter) Use?.Invoke(sound.Path, SoundUse.Channel);
        else return;
        e.Handled = true;
    }

    private void Menu()
    {
        ContextMenu menu = new() { PlacementTarget = tree, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        void Add(string header, Action run)
        {
            MenuItem item = new() { Header = header };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }

        if (tree.SelectedItem is TreeViewItem { Tag: ShelfSound sound })
        {
            Add("Play", () => Hear(sound));
            Add("New channel in the rack", () => Use?.Invoke(sound.Path, SoundUse.Channel));
            Add("New clip on the Playlist", () => Use?.Invoke(sound.Path, SoundUse.Clip));
            menu.Items.Add(new Separator());
            Add("Copy the path", () => Clipboard.SetText(sound.Path));
        }
        else if (tree.SelectedItem is TreeViewItem head)
        {
            Add(head.IsExpanded ? "Close" : "Open", () => head.IsExpanded = !head.IsExpanded);
        }

        Add("Search", () => search.Focus());
        Add("Read the folders again", Reload);
        ThingMenu.Open(menu, "plain");
    }

    private static ShelfSound? SoundAt(object source) => ItemOf(source)?.Tag as ShelfSound;

    private static TreeViewItem? ItemOf(object source)
    {
        DependencyObject? at = source as DependencyObject;
        while (at is not null and not TreeViewItem) at = at is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);
        return at as TreeViewItem;
    }

    private sealed class SameSound : IEqualityComparer<ShelfSound>
    {
        public static readonly SameSound Instance = new();

        public bool Equals(ShelfSound? x, ShelfSound? y) => string.Equals(x?.Path, y?.Path, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode(ShelfSound obj) => StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Path);
    }
}
