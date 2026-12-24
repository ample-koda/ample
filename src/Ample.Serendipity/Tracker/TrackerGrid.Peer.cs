using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>What a screen reader and a test see of the pattern: a table of rows and channels, and one line when the cursor moves.</summary>
public sealed partial class TrackerGrid
{
    private GridPeer? peer;
    private string announced = string.Empty;

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => peer ??= new GridPeer(this);

    // one line, and only the newest: fifty rows that fly by give one announcement
    private void Announce()
    {
        if (!IsKeyboardFocused || controller.Module is not { } module || peer is null) return;
        string line = controller.Grid.Spoken(module);
        if (line == announced) return;
        announced = line;
        peer.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, line, "tracker-cursor");
    }

    private bool WriteCell(int row, int channel, string text)
    {
        if (controller.Module is not { } module || !controller.Editable) return false;
        string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length != 4 || TrackerCells.Read(words, module.Profile.Format, out _) is not null) return false;
        // fire-and-forget-ok: the controller says in the status line what went wrong
        _ = controller.Run(new TrackerEditCommand.SetMany([new TrackerCellText(controller.Grid.Pattern, row, channel, string.Join(' ', words))]));
        return true;
    }

    private sealed class GridPeer(TrackerGrid grid) : FrameworkElementAutomationPeer(grid), IGridProvider
    {
        private readonly Dictionary<(int Row, int Channel), CellPeer> made = [];
        private readonly List<CellPeer> asked = [];

        public int RowCount => grid.layout?.Rows ?? 0;

        public int ColumnCount => grid.layout?.Channels ?? 0;

        public IRawElementProviderSimple GetItem(int row, int column)
        {
            if (row < 0 || row >= RowCount) throw new ArgumentOutOfRangeException(nameof(row));
            if (column < 0 || column >= ColumnCount) throw new ArgumentOutOfRangeException(nameof(column));
            // a provider needs a peer that hangs in the tree: the cells that were asked for are children, next to the one under the cursor
            CellPeer cell = Cell(row, column + 1);
            if (!asked.Contains(cell))
            {
                if (asked.Count >= 64) asked.RemoveAt(0);
                asked.Add(cell);
                ResetChildrenCache();
            }

            return ProviderFromPeer(cell);
        }

        public IRawElementProviderSimple Self() => ProviderFromPeer(this);

        public override object? GetPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.Grid ? this : base.GetPattern(patternInterface);

        protected override string GetClassNameCore() => nameof(TrackerGrid);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.DataGrid;

        protected override bool IsKeyboardFocusableCore() => true;

        // not every cell: a pattern can have a hundred thousand of them
        protected override List<AutomationPeer>? GetChildrenCore()
        {
            if (grid.controller.Module is null || grid.layout is null) return null;
            CellPeer cursor = Cell(grid.controller.Grid.Row, grid.controller.Grid.Channel);
            return asked.Contains(cursor) ? [.. asked] : [.. asked, cursor];
        }

        protected override string GetItemStatusCore() => grid.controller.Module is { } module ? grid.controller.Grid.Status(module) : string.Empty;

        private CellPeer Cell(int row, int channel)
        {
            if (made.Count > 2048) made.Clear();
            if (!made.TryGetValue((row, channel), out CellPeer? cell)) made[(row, channel)] = cell = new CellPeer(grid, this, row, channel);
            return cell;
        }
    }

    private sealed class CellPeer(TrackerGrid grid, GridPeer table, int row, int channel) : AutomationPeer, IGridItemProvider, IValueProvider
    {
        public int Row => row;

        public int Column => channel - 1;

        public int RowSpan => 1;

        public int ColumnSpan => 1;

        public IRawElementProviderSimple ContainingGrid => table.Self();

        public bool IsReadOnly => !grid.controller.Editable;

        public string Value => grid.controller.Module is { } module
            ? string.Join(' ', TrackerCells.Words(TrackerCells.At(module, grid.controller.Grid.Pattern, row, channel), module.Profile.Format)) : string.Empty;

        public void SetValue(string value)
        {
            if (!grid.WriteCell(row, channel, value)) throw new ArgumentException("note, instrument, volume and effect, such as C-5 01 v64 A06", nameof(value));
        }

        public override object? GetPattern(PatternInterface patternInterface) => patternInterface is PatternInterface.GridItem or PatternInterface.Value ? this : null;

        protected override string GetNameCore() => grid.controller.Module is { } module
            ? $"Row {row}, channel {channel}, {TrackerCells.Spoken(TrackerCells.At(module, grid.controller.Grid.Pattern, row, channel), module.Profile.Format)}" : string.Empty;

        protected override Rect GetBoundingRectangleCore()
        {
            Rect box = Visible;
            if (box.IsEmpty || PresentationSource.FromVisual(grid) is null) return Rect.Empty;
            return new Rect(grid.PointToScreen(box.TopLeft), grid.PointToScreen(box.BottomRight));
        }

        protected override void SetFocusCore()
        {
            grid.Focus();
            grid.controller.Do((g, m) => new TrackerGridStep(g.Click(m, new TrackerGridPlace(row, channel, TrackerColumn.Note))));
        }

        protected override string GetAutomationIdCore() => $"TrackerCell-{row}-{channel}";

        protected override string GetClassNameCore() => "TrackerCell";

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.DataItem;

        protected override bool HasKeyboardFocusCore() => grid.IsKeyboardFocused && grid.controller.Grid.Row == row && grid.controller.Grid.Channel == channel;

        protected override bool IsKeyboardFocusableCore() => true;

        protected override bool IsOffscreenCore() => Visible.IsEmpty;

        protected override bool IsEnabledCore() => grid.IsEnabled;

        protected override bool IsContentElementCore() => true;

        protected override bool IsControlElementCore() => true;

        protected override bool IsPasswordCore() => false;

        protected override bool IsRequiredForFormCore() => false;

        protected override List<AutomationPeer>? GetChildrenCore() => null;

        protected override Point GetClickablePointCore() => GetBoundingRectangleCore() is { IsEmpty: false } box
            ? new Point(box.Left + (box.Width / 2), box.Top + (box.Height / 2)) : new Point(double.NaN, double.NaN);

        protected override string GetAcceleratorKeyCore() => string.Empty;

        protected override string GetAccessKeyCore() => string.Empty;

        protected override string GetHelpTextCore() => string.Empty;

        protected override string GetItemStatusCore() => string.Empty;

        protected override string GetItemTypeCore() => "cell";

        protected override AutomationPeer? GetLabeledByCore() => null;

        protected override AutomationOrientation GetOrientationCore() => AutomationOrientation.None;

        private Rect Visible
        {
            get
            {
                if (grid.layout is not { } l) return Rect.Empty;
                Rect from = grid.BoxOf(new TrackerGridPlace(row, channel, TrackerColumn.Note)), to = grid.BoxOf(new TrackerGridPlace(row, channel, TrackerColumn.Param));
                Rect all = Rect.Union(from, to);
                all.Intersect(new Rect(l.Gutter, 0, Math.Max(0, grid.ActualWidth - l.Gutter), grid.ActualHeight));
                return all;
            }
        }
    }
}
