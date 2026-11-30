using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Stairway;

/// <summary>I3: the velocity lane under the roll, the list view of the notes and the playback speed of the melody editor.</summary>
public sealed partial class MelodyEditorWindow
{
    /// <summary>The playback speeds the window offers.</summary>
    internal static readonly double[] Speeds = [0.5, 0.75, 1, 1.5, 2];

    private readonly ComboBox speedBox = new() { Width = 70, Margin = new Thickness(0, 0, 8, 4), ToolTip = "The speed of the preview (the song's tempo is not changed)" };
    private readonly ToggleButton listToggle = new() { Content = "List", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 8, 4),
        ToolTip = "Show the notes as a list instead of the roll" };
    private readonly ListView noteList = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(8, 0, 8, 0) };
    private readonly ToggleButton notationToggle = new()
    {
        Content = "Notation",
        Padding = new Thickness(10, 2, 10, 2),
        Margin = new Thickness(0, 0, 8, 4),
        ToolTip = "Show the line on a staff (to read it; the roll and the list are where you edit)",
    };
    private readonly NotationView notation = new();
    private readonly ScrollViewer notationScroll;
    private VelocityLane? lane;

    /// <summary>Shows the notes on a staff or as the roll (for a picture and a test).</summary>
    /// <param name="on">True for the staff.</param>
    internal void ShowNotation(bool on)
    {
        notationToggle.IsChecked = on;
        if (on) listToggle.IsChecked = false;
        Load();
    }

    /// <summary>Gets the notation view.</summary>
    internal NotationView NotationShown => notation;

    /// <summary>Gets the playback speed (1 is the tempo of the song).</summary>
    internal double Speed => Speeds[Math.Clamp(speedBox.SelectedIndex, 0, Speeds.Length - 1)];

    /// <summary>Shows the notes as a list or as the roll (for a picture).</summary>
    internal void ShowList(bool list)
    {
        listToggle.IsChecked = list;
        Load();
    }

    private void AddExtras(StackPanel bar)
    {
        foreach (double s in Speeds) speedBox.Items.Add(s.ToString("0.##", CultureInfo.InvariantCulture) + "x");
        speedBox.SelectedIndex = 2;
        System.Windows.Automation.AutomationProperties.SetName(speedBox, "Playback speed");
        System.Windows.Automation.AutomationProperties.SetName(listToggle, "Notes as a list");
        System.Windows.Automation.AutomationProperties.SetName(notationToggle, "Notes on a staff");
        listToggle.Click += (_, _) =>
        {
            if (listToggle.IsChecked == true) notationToggle.IsChecked = false;
            Load();
        };
        notationToggle.Click += (_, _) =>
        {
            if (notationToggle.IsChecked == true) listToggle.IsChecked = false;
            Load();
        };
        bar.Children.Add(listToggle);
        bar.Children.Add(notationToggle);
        bar.Children.Add(speedBox);
        GridView columns = new();
        foreach ((string head, string path, double width) in new[] { ("Note", nameof(NoteRow.Name), 80.0), ("Beat", nameof(NoteRow.Beat), 80.0),
            ("Length", nameof(NoteRow.Length), 80.0), ("Velocity", nameof(NoteRow.Velocity), 80.0) })
        {
            columns.Columns.Add(new GridViewColumn { Header = head, Width = width, DisplayMemberBinding = new System.Windows.Data.Binding(path) });
        }

        Style header = new(typeof(GridViewColumnHeader));
        header.Setters.Add(new Setter(BackgroundProperty, new System.Windows.DynamicResourceExtension("Chrome")));
        header.Setters.Add(new Setter(ForegroundProperty, new System.Windows.DynamicResourceExtension("Text")));
        noteList.Resources[typeof(GridViewColumnHeader)] = header;
        noteList.SetResourceReference(BackgroundProperty, "Back");
        noteList.SetResourceReference(ForegroundProperty, "Text");
        noteList.View = columns;
        System.Windows.Automation.AutomationProperties.SetName(noteList, "Notes of the line");
    }

    private void AddLane(Grid grid)
    {
        lane = new VelocityLane(this);
        Grid.SetRow(lane, 3);
        Grid.SetRow(noteList, 2);
        grid.Children.Add(lane);
        grid.Children.Add(noteList);
        Grid.SetRow(notationScroll, 2);
        grid.Children.Add(notationScroll);
        rollScroll.ScrollChanged += (_, _) => lane.Offset = rollScroll.HorizontalOffset;
    }

    // after every Load: the list or the roll, and the lane of the notes
    private void UpdateExtras()
    {
        bool melody = Mode == "melody";
        bool list = melody && listToggle.IsChecked == true, staff = melody && !list && notationToggle.IsChecked == true;
        listToggle.Visibility = melody ? Visibility.Visible : Visibility.Collapsed;
        notationToggle.Visibility = melody ? Visibility.Visible : Visibility.Collapsed;
        rollScroll.Visibility = melody && !list && !staff ? Visibility.Visible : Visibility.Collapsed;
        notationScroll.Visibility = staff ? Visibility.Visible : Visibility.Collapsed;
        if (staff) notation.Show(Melody, BeatsPerBar, TotalBeats);
        noteList.Visibility = list ? Visibility.Visible : Visibility.Collapsed;
        if (lane is not null)
        {
            lane.Visibility = melody && !list && !staff ? Visibility.Visible : Visibility.Collapsed;
            lane.Refresh();
        }

        noteList.ItemsSource = melody ? NoteRows(Melody) : null;
    }

    /// <summary>The rows of the list view: one per note, in time order.</summary>
    /// <param name="melody">The melody.</param>
    /// <returns>The rows.</returns>
    internal static IReadOnlyList<NoteRow> NoteRows(Melody melody) =>
        [.. melody.Notes.OrderBy(n => n.At).ThenBy(n => n.Midi).Select(n => new NoteRow(
            MelodyText.NameOf(n.Midi),
            MelodyText.Short(n.At + 1),
            MelodyText.Short(n.Length),
            MelodyText.EffectiveVelocity(n, melody.Marks).ToString(CultureInfo.InvariantCulture)))];

    /// <summary>One row of the list view.</summary>
    /// <param name="Name">The pitch name.</param>
    /// <param name="Beat">The beat the note starts on (1 is the first beat).</param>
    /// <param name="Length">The length in beats.</param>
    /// <param name="Velocity">The velocity that sounds.</param>
    internal sealed record NoteRow(string Name, string Beat, string Length, string Velocity);

    /// <summary>Gives the velocity for a height in the lane.</summary>
    /// <param name="y">The y position.</param>
    /// <param name="height">The height of the lane.</param>
    /// <returns>1 to 127.</returns>
    internal static int VelocityAt(double y, double height) => Math.Clamp((int)Math.Round((1 - (y / Math.Max(1, height))) * 127), 1, 127);

    /// <summary>The strip under the roll: one bar per note, as high as its velocity; drag a bar up or down to change it.</summary>
    internal sealed class VelocityLane : FrameworkElement
    {
        private static readonly Brush Back = Freeze(new SolidColorBrush(StudioTheme.Rgb(0x25, 0x25, 0x26)));
        private static readonly Brush Bar = Freeze(new SolidColorBrush(StudioTheme.Rgb(0x37, 0x94, 0xFF)));
        private static readonly Brush BarHot = Freeze(new SolidColorBrush(StudioTheme.Rgb(0x6F, 0xB8, 0xFF)));
        private readonly MelodyEditorWindow owner;
        private MelodyNote? dragNote;
        private int dragValue;
        private double offset;

        public VelocityLane(MelodyEditorWindow owner)
        {
            this.owner = owner;
            Height = 64;
            Margin = new Thickness(0, 2, 0, 0);
            HorizontalAlignment = HorizontalAlignment.Stretch;
            System.Windows.Automation.AutomationProperties.SetName(this, "Velocity lane");
            ToolTip = "Drag a bar up or down to change the velocity of a note";
        }

        /// <summary>Gets or sets how far the roll above is scrolled to the right.</summary>
        public double Offset
        {
            get => offset;
            set
            {
                offset = value;
                InvalidateVisual();
            }
        }

        public void Refresh() => InvalidateVisual();

        private Rect Box(MelodyNote n, int velocity)
        {
            double x = MelodyRoll.XOf(n.At) - Offset;
            double h = Math.Max(2, velocity / 127.0 * (Height - 4));
            return new Rect(x, Height - 2 - h, Math.Max(4, Math.Min(MelodyRoll.BeatWidth * n.Length, 14) - 1), h);
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Back, null, new Rect(0, 0, ActualWidth, Height));
            if (!owner.Melody.Ok) return;
            foreach (MelodyNote n in owner.Melody.Notes)
            {
                int v = ReferenceEquals(n, dragNote) ? dragValue : MelodyText.EffectiveVelocity(n, owner.Melody.Marks);
                dc.DrawRectangle(ReferenceEquals(n, dragNote) ? BarHot : Bar, null, Box(n, v));
            }
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (!owner.Melody.Ok) return;
            Point p = e.GetPosition(this);
            dragNote = owner.Melody.Notes.LastOrDefault(n => p.X >= Box(n, 127).X - 2 && p.X <= Box(n, 127).Right + 2);
            if (dragNote is null) return;
            dragValue = VelocityAt(p.Y, Height);
            CaptureMouse();
            e.Handled = true;
            InvalidateVisual();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragNote is null || !IsMouseCaptured) return;
            dragValue = VelocityAt(e.GetPosition(this).Y, Height);
            InvalidateVisual();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (dragNote is not { } note) return;
            ReleaseMouseCapture();
            int value = dragValue;
            dragNote = null;
            InvalidateVisual();
            owner.WriteMelody(owner.Melody.Notes.Select(n => ReferenceEquals(n, note) ? n with { Velocity = value } : n), $"{MelodyText.NameOf(note.Midi)} has velocity {value}.");
        }

        private static T Freeze<T>(T f)
            where T : Freezable
        {
            f.Freeze();
            return f;
        }
    }
}
