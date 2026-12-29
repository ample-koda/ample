using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>What the meter on a block's card shows (F5.1): nothing while the block does not run live, else the level coming out and the true reduction where the twin gives it.</summary>
/// <param name="Live">Whether the block runs live in the chain that plays now.</param>
/// <param name="LevelDb">The peak coming out, in dB (the floor of <see cref="LiveLevels"/> when idle).</param>
/// <param name="ReductionDb">The true gain reduction of a compressor or duck twin, in dB, or null.</param>
public readonly record struct CardMeterReading(bool Live, double LevelDb, double? ReductionDb)
{
    /// <summary>The meter of a block that does not run live: nothing is shown.</summary>
    public static readonly CardMeterReading Idle = new(false, LiveLevels.Floor, null);

    /// <summary>Gets the reading as UI Automation reads it in the item status of the card.</summary>
    public string Status => !Live ? "meter idle"
        : "meter live; out " + LiveLevels.Text(LevelDb) + (ReductionDb is double r ? "; reduction " + r.ToString("0.0", CultureInfo.InvariantCulture) + " dB" : string.Empty);
}

/// <summary>
/// The state behind the card meters of one board (F5.1): a reading is live only while the block's <see cref="BlockMeter"/> keeps running. A meter that stood still
/// longer than <see cref="Quiet"/> (the chain stopped or paused) is idle, and a meter that is not the one read before (a tree made again, or an old tree's meter) is
/// idle until it runs, so a card never shows a value that is no longer heard. Allocation free after a block's first reading.
/// </summary>
public sealed class CardMeterState
{
    /// <summary>How long a meter may stand still before its card goes idle.</summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(300);

    private static readonly long QuietTicks = (long)(Quiet.TotalSeconds * Stopwatch.Frequency);
    private readonly Dictionary<string, Seen> seen = new(StringComparer.Ordinal);

    /// <summary>Reads the meter of a block once.</summary>
    /// <param name="block">The block (the key of what was seen before).</param>
    /// <param name="meter">Its meter in the chain that plays now (<see cref="FuseChainHost.Meter"/>), or null when it does not run live.</param>
    /// <param name="now">The time of the reading, in <see cref="Stopwatch"/> ticks.</param>
    /// <returns>The reading.</returns>
    public CardMeterReading Read(string block, BlockMeter? meter, long now)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (meter is null)
        {
            seen.Remove(block);
            return CardMeterReading.Idle;
        }

        long frames = meter.Frames;
        if (!seen.TryGetValue(block, out Seen? s))
        {
            seen[block] = new Seen { Meter = meter, Frames = frames, MovedAt = long.MinValue };   // first sight: live once it runs
            return CardMeterReading.Idle;
        }

        if (!ReferenceEquals(s.Meter, meter))
        {
            (s.Meter, s.Frames, s.MovedAt) = (meter, frames, long.MinValue);   // another tree's meter: what the old one said is not shown
            return CardMeterReading.Idle;
        }

        if (frames != s.Frames) (s.Frames, s.MovedAt) = (frames, now);
        if (s.MovedAt == long.MinValue || now - s.MovedAt > QuietTicks) return CardMeterReading.Idle;
        return new CardMeterReading(true, LiveLevels.Db(meter.PeakOut), meter.ReductionDb is double r ? Math.Max(0, r) : null);
    }

    /// <summary>Forgets every block (the board shows another song).</summary>
    public void Clear() => seen.Clear();

    private sealed class Seen
    {
        public BlockMeter? Meter { get; set; }

        public long Frames { get; set; }

        public long MovedAt { get; set; }
    }
}

/// <summary>
/// The meters on the cards of a board (F5.1, the web's card meter): a thin bar under the tool row of every card whose block runs live in Fuse or Pulse, the level
/// coming out and, from the right, the true reduction of a compressor or duck twin. It lies over the board and takes no input, reads <see cref="FuseChainHost.Meter"/>
/// twenty times a second as the live row of the panels does (<see cref="LiveMeterStrip"/>), and draws only while a card is live. An idle card shows nothing.
/// </summary>
public sealed class CardMeterLayer : FrameworkElement
{
    private const double MaxReduction = 24;   // dB at the full width of the reduction bar
    private static readonly Brush Track = Freeze(new SolidColorBrush(StudioTheme.Argb(0xC0, 0x1B, 0x21, 0x28)));
    private static readonly Brush Level = Freeze(new SolidColorBrush(StudioTheme.Rgb(0x4E, 0xC9, 0xB0)));   // the level of LiveMeterStrip
    private static readonly Brush Hot = Freeze(new SolidColorBrush(StudioTheme.Rgb(0xF4, 0x87, 0x71)));
    private static readonly Brush Cut = Freeze(new SolidColorBrush(StudioTheme.Rgb(0xF0, 0xC8, 0x69)));   // the reduction: the amber of a waiting card

    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(50) };   // as LiveMeterStrip: twenty times a second
    private readonly CardMeterState state = new();
    private readonly Dictionary<string, CardMeterReading> readings = new(StringComparer.Ordinal);
    private readonly Func<string, BlockMeter?> meterOf;
    private BlockGraphView? board;
    private string[] blocks = [];
    private int live;

    /// <summary>Initializes a new instance of the <see cref="CardMeterLayer"/> class.</summary>
    /// <param name="meterOf">Gives the meter of a block that runs live, or null (tests; the Studio reads <see cref="FuseChainHost.Meter"/>).</param>
    public CardMeterLayer(Func<string, BlockMeter?>? meterOf = null)
    {
        this.meterOf = meterOf ?? FuseChainHost.Meter;
        IsHitTestVisible = false;
        ClipToBounds = true;
        timer.Tick += (_, _) => Tick();
        Loaded += (_, _) => timer.Start();
        Unloaded += (_, _) => timer.Stop();
    }

    /// <summary>Gets the blocks whose card shows a live meter now.</summary>
    public IReadOnlyCollection<string> LiveBlocks => [.. readings.Where(r => r.Value.Live).Select(r => r.Key)];

    /// <summary>Follows a board: the cards it lists are read, and each card's item status for UI Automation says its meter.</summary>
    /// <param name="view">The board.</param>
    public void Follow(BlockGraphView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (board is not null)
        {
            board.Drawn -= Place;
            board.CardMeterStatus = null;
        }

        board = view;
        board.Drawn += Place;
        board.CardMeterStatus = StatusOf;
        Place();
    }

    /// <summary>The reading of a block's card.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The reading (idle for a block that was not read).</returns>
    public CardMeterReading ReadingOf(string block) => readings.TryGetValue(block, out CardMeterReading r) ? r : CardMeterReading.Idle;

    /// <summary>Reads every card's meter once and draws when a card is or was live (also what the timer does).</summary>
    public void Tick()
    {
        long now = Stopwatch.GetTimestamp();
        int wasLive = live;
        live = 0;
        foreach (string block in blocks)
        {
            CardMeterReading reading = state.Read(block, meterOf(block), now);
            readings[block] = reading;
            if (reading.Live) live++;
        }

        if (live > 0 || wasLive > 0) InvalidateVisual();   // an idle board is not drawn again
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        if (board is null || live == 0) return;
        Matrix place = board.BoardTransform;
        if (place.M11 < 0.3) return;   // far out a card has no text, and no meter
        foreach (string block in blocks)
        {
            if (!readings.TryGetValue(block, out CardMeterReading r) || !r.Live || board.CardRect(block) is not { } card) continue;
            Rect bar = Rect.Transform(new Rect(card.X + 8, card.Y + BlockGraph.HeadHeight + BlockGraph.ToolbarHeight + 1, card.Width - 16, 3), place);
            double fill = LiveLevels.Fill(r.LevelDb);
            if (StudioMaterials.On) StudioMaterials.Meter(drawingContext, bar, fill, upright: false);
            else drawingContext.DrawRectangle(Track, null, bar);
            if (fill > 0 && !StudioMaterials.On) drawingContext.DrawRectangle(r.LevelDb > -1 ? Hot : Level, null, new Rect(bar.X, bar.Y, bar.Width * fill, bar.Height));
            if (r.ReductionDb is double cut && cut > 0.05)
            {
                double w = bar.Width * Math.Clamp(cut / MaxReduction, 0, 1);
                drawingContext.DrawRectangle(Cut, null, new Rect(bar.Right - w, bar.Y, w, bar.Height));
            }
        }
    }

    // after every draw of the board: the cards it lists now (a block gone from the board is forgotten)
    private void Place()
    {
        if (board is null) return;
        IReadOnlyList<string> names = board.BlockNames;
        if (!names.SequenceEqual(blocks, StringComparer.Ordinal))
        {
            blocks = [.. names];
            foreach (string gone in readings.Keys.Where(k => !names.Contains(k, StringComparer.Ordinal)).ToList()) readings.Remove(gone);
        }

        if (live > 0) InvalidateVisual();
    }

    private string? StatusOf(string block) => readings.TryGetValue(block, out CardMeterReading r) && r.Live ? r.Status : null;

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
