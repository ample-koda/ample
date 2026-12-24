// After OpenMPT soundlib/Snd_fx.cpp and Sndmix.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Playing;

// Rows, orders, loops, speed and tempo.

internal sealed partial class Engine
{
    /// <summary>What <see cref="LookAhead"/> found: the order and the row, whether the list ends before them, whether there are any.</summary>
    internal int AheadOrder;
    internal int AheadRow;
    internal bool AheadOver;
    internal bool AheadEmpty;

    /// <summary>True when the next tick is the first of a row.</summary>
    internal bool RowEnds => options.PlayPatterns && Gi[G.Tail] == 0 && Gi[G.Tick] + 1 >= TicksOnRow;

    /// <summary>Finds the row that comes next, without playing it.</summary>
    internal void LookAhead()
    {
        int[] orders = Score.Orders;
        AheadOrder = Gi[G.NextOrder];
        AheadRow = Gi[G.NextRow];
        AheadOver = false;
        AheadEmpty = true;
        for (int steps = 0; steps <= orders.Length * 2 + 2; steps++)
        {
            if (AheadOrder >= orders.Length || orders[AheadOrder] == TrackerSequence.End)
            {
                if (AheadOver || orders.Length == 0) return;
                AheadOver = true;
                AheadOrder = RestartAfter(AheadOrder);
                continue;
            }

            int rows = Score.RowsOf(orders[AheadOrder]);
            if (rows == 0)
            {
                AheadOrder++;
                continue;
            }

            if (AheadRow >= rows) AheadRow = 0;
            AheadEmpty = false;
            return;
        }
    }

    /// <summary>Where the song goes on when it ends at an order: its restart place, else the start of the subtune, which is the first order
    /// after the last end mark. A jump past the list always goes to the restart place.</summary>
    private int RestartAfter(int order)
    {
        int[] orders = Score.Orders;
        if (Score.Restart > 0 && Score.Restart < orders.Length) return Score.Restart;
        if (order > orders.Length) return 0;
        for (int at = order - 1; at > 0; at--)
        {
            if (orders[at] == TrackerSequence.End) return at + 1;
        }

        return 0;
    }

    private void NextRow()
    {
        bool skip = quirks.Has(Quirk.ModRowDelayBreak) && Gi[G.RowDelay] > 1 && Gi[G.Broken] != 0;
        for (int round = skip ? 0 : 1; round < 2; round++)
        {
            Gi[G.Row] = Gi[G.NextRow];
            Gi[G.Order] = Gi[G.NextOrder];
            Gi[G.RowDelay] = 0;
            Gi[G.TickDelay] = 0;
            Gi[G.Tick] = 0;
            Gi[G.Broken] = 0;
            if (!FindPattern()) return;
            Gi[G.NextRow] = Gi[G.Row] + 1;
            Gi[G.NextOrder] = Gi[G.Order];
            bool turned = Gi[G.Turned] != 0;
            Gi[G.Turned] = 0;
            if (Gi[G.NextRow] >= Score.RowsOf(Gi[G.Pattern]))
            {
                Gi[G.NextOrder]++;
                Gi[G.NextRow] = 0;
                Gi[G.Turned] = 1;
                if (quirks.Has(Quirk.Ft2E60Restart))
                {
                    Gi[G.NextRow] = Gi[G.LoopStart];
                    Gi[G.LoopStart] = 0;
                }
            }

            if (turned && Score.IsS3m)
            {
                for (int c = 0; c < Score.Channels; c++) Vi[c * V.Size + V.LoopRow] = 0;
            }
        }

        TrackerPattern pattern = Score.Module.Patterns[Gi[G.Pattern]];
        for (int c = 0; c < Score.Channels; c++)
        {
            int v = c * V.Size;
            TrackerCell cell = c < pattern.Channels ? pattern.Cells[Gi[G.Row] * pattern.Channels + c] : default;
            LeaveRow(v, cell);
            SetCell(v, cell);
            ResetRow(v);
        }
    }

    /// <summary>What happens to a channel between its old cell, which it still holds, and the new one.</summary>
    private void LeaveRow(int v, TrackerCell next)
    {
        int command = Vi[v + V.RowCmd], param = Vi[v + V.RowParam];
        if (quirks.Has(Quirk.St3PortaAfterArpeggio) && Vi[v + V.Command] == Arpeggiates
            && next.Effect is TrackerEffect.PortamentoUp or TrackerEffect.PortamentoDown)
        {
            Vi[v + V.Period] = PeriodOf(Vi[v + V.ArpNote], Vi[v + V.Fine], Vi[v + V.C5]);
        }

        if (quirks.Has(Quirk.ModOutOfRangeNoteDelay) && !IsNote(next.Note) && IsNote(Vi[v + V.RowNote])
            && command == (int)TrackerEffect.ModExtended && (param & 0xF0) == 0xD0 && (param & 15) >= Gi[G.Speed])
        {
            Vi[v + V.Period] = PeriodOf(Vi[v + V.RowNote], Vi[v + V.Fine], 0);
        }

        if (Vi[v + V.Opl] != 0 && Vi[v + V.PortaTarget] != 0 && RowGlides(v) && IsNote(Vi[v + V.RowNote]) && !IsNote(next.Note)
            && quirks.Has(Quirk.St3TonePortaWithAdlibNote))
        {
            // the FM note next to a glide was left alone; it sounds now
            Vi[v + V.Period] = Vi[v + V.PortaTarget];
        }

        if (quirks.Has(Quirk.ModTempoSecondTick) && !Score.Profile.VBlank && Gi[G.Speed] == 1 && command == (int)TrackerEffect.Tempo)
        {
            Gi[G.Tempo] = Math.Max(1, param) * 10000;
        }
    }

    /// <summary>Whether the cell of a channel has a tone portamento, in one column or the other.</summary>
    private bool RowGlides(int v) => Vi[v + V.RowVolCmd] == (int)VolumeCommand.TonePortamento
        || Vi[v + V.RowCmd] is (int)TrackerEffect.TonePortamento or (int)TrackerEffect.TonePortamentoVolumeSlide;

    /// <summary>Finds the pattern of the order, past skipped orders and the end of the list. False: there is nothing to play.</summary>
    private bool FindPattern()
    {
        int[] orders = Score.Orders;
        int order = Gi[G.Order];
        bool again = false;
        for (int steps = 0; steps <= orders.Length * 2 + 2; steps++)
        {
            if (order >= orders.Length || orders[order] == TrackerSequence.End)
            {
                if (again || orders.Length == 0) break;
                again = true;
                SongOver = true;
                order = RestartAfter(order);
                Gi[G.Turned] = 1;
                continue;
            }

            int pattern = orders[order];
            if (pattern == TrackerSequence.Skip || Score.RowsOf(pattern) == 0)
            {
                order++;
                continue;
            }

            Gi[G.Order] = order;
            Gi[G.Pattern] = pattern;
            if (Gi[G.Row] >= Score.RowsOf(pattern)) Gi[G.Row] = 0;
            return true;
        }

        Gi[G.Ended] = 1;
        return false;
    }

    /// <summary>Where the song goes after this row: loops, jumps and breaks of all channels together.</summary>
    private void Navigate()
    {
        bool loop = Gi[G.LoopTarget] >= 0, jump = Gi[G.JumpOrder] >= 0, wrap = Gi[G.BreakRow] >= 0;
        bool both = quirks.Has(Quirk.Ft2PatternLoopWithJumps)
            || (jump && (quirks.Has(Quirk.ItPatternLoopWithJumps) || quirks.Has(Quirk.ItPatternLoopWithJumpsOld)));
        if ((!jump && !wrap) || (loop && !both))
        {
            if (loop) LoopBack();
            return;
        }

        int order = jump ? Gi[G.JumpOrder] : Gi[G.Order] + 1, goal = order;
        if (order >= Score.Orders.Length)
        {
            // one past the end of the list and beyond: this is a jump, not an end, so it goes to the restart place
            order = Score.Orders.Length + 1;
            goal = RestartAfter(order);
        }

        if (goal != Gi[G.Order] && !quirks.Has(Quirk.ItPatternLoopBreak) && !quirks.Has(Quirk.Ft2PatternLoopWithJumps) && !Score.IsMod)
        {
            for (int c = 0; c < Score.Channels; c++) Vi[c * V.Size + V.LoopCount] = 0;
        }

        Gi[G.NextOrder] = order;
        Gi[G.NextRow] = wrap ? Gi[G.BreakRow] : 0;
        Gi[G.Turned] = 1;
        Gi[G.Broken] = 1;
    }

    private void LoopBack()
    {
        Gi[G.NextOrder] = Gi[G.Order];
        Gi[G.NextRow] = Gi[G.LoopTarget];
        Gi[G.Turned] = Gi[G.LoopTarget] == 0 ? 1 : 0;

        // FT2 and ProTracker skip the first row of the loop when the row was delayed; IT and ST3 do not
        if (Gi[G.RowDelay] != 0 && !Score.IsS3m && !(Score.IsIt && !Score.IsMptm && quirks.Has(Quirk.ItPatternLoopWithJumps))) Gi[G.NextRow]++;
        if (Gi[G.LoopTarget] < Score.RowsOf(Gi[G.Pattern])) return;
        Gi[G.NextOrder]++;
        Gi[G.NextRow] = 0;
        Gi[G.Turned] = 1;
    }

    /// <summary>E6x and SBx.</summary>
    private void PatternLoop(int c, int count)
    {
        int home = Score.IsS3m || quirks.Has(Quirk.St3OneLoopState) ? 0 : c, v = home * V.Size;
        if (count == 0)
        {
            Vi[v + V.LoopRow] = Gi[G.Row];
            return;
        }

        if (Vi[v + V.LoopCount] != 0)
        {
            Vi[v + V.LoopCount]--;
            if (Vi[v + V.LoopCount] == 0)
            {
                if (quirks.Has(Quirk.ItLoopTarget) || Score.IsS3m) Vi[v + V.LoopRow] = Gi[G.Row] + 1;
                return;
            }
        }
        else
        {
            if (!quirks.Has(Quirk.ItFt2PatternLoop) && !Score.IsMod && !Score.IsS3m)
            {
                for (int other = 0; other < Score.Channels; other++)
                {
                    if (Vi[other * V.Size + V.LoopCount] != 0) return;
                }
            }

            Vi[v + V.LoopCount] = count;
        }

        Gi[G.LoopStart] = Vi[v + V.LoopRow];
        Gi[G.LoopTarget] = Vi[v + V.LoopRow];

        // FT2: a loop takes the place of a break on its left
        if (Gi[G.BreakRow] >= 0 && quirks.Has(Quirk.Ft2PatternLoopWithJumps)) Gi[G.BreakRow] = Vi[v + V.LoopRow];
        // IT: a loop is stronger than a jump on its left, and a jump on its right is stronger than the loop
        if (quirks.Has(Quirk.ItPatternLoopWithJumps)) Gi[G.JumpOrder] = -1;
    }

    /// <summary>A parameter with the extension rows below its cell: the value, and the number of rows in the high part.</summary>
    private long Extended(int c, int param, int most)
    {
        long value = param;
        int rows = 0;
        if (c < Score.Channels && Gi[G.Pattern] >= 0 && options.PlayPatterns)
        {
            TrackerPattern pattern = Score.Module.Patterns[Gi[G.Pattern]];
            bool xmTempo = Score.IsXm && Vi[c * V.Size + V.RowCmd] == (int)TrackerEffect.Tempo;
            for (int row = Gi[G.Row] + 1; rows < most && row < pattern.Rows && c < pattern.Channels; row++)
            {
                TrackerCell cell = pattern.Cells[row * pattern.Channels + c];
                if (cell.Effect != TrackerEffect.ParameterExtension) break;
                if (xmTempo && value >= 32 && value < 256) value -= 32;
                value = value * 256 + (cell.Param & 255);
                rows++;
            }
        }

        return value + rows * 1099511627776L;
    }

    private void SetSpeed(int speed)
    {
        if (speed > 0) Gi[G.Speed] = speed;
        else if (Score.IsXm) Gi[G.Speed] = 65535;
        else if (Score.IsPt) Gi[G.Stopped] = 1;
        if (speed == 0 && Score.IsXm) Gi[G.Stopped] = 1;
    }

    private void SetTempo(int tempo)
    {
        bool clamp = quirks.Has(Quirk.TempoClamp);
        int low = Score.IsMod || Score.IsXm ? 1 : 32, high = clamp ? 255 : Score.IsIt && !Score.IsMptm ? 512 : 1000;
        if (tempo >= low)
        {
            if (first == quirks.Has(Quirk.ModTempoSecondTick)) return;
            Gi[G.Tempo] = Math.Min(tempo, high) * 10000;
        }
        else if (!first)
        {
            int step = (tempo & 15) * 10000;
            int next = (tempo & 0xF0) == 0x10 ? Gi[G.Tempo] + step : Gi[G.Tempo] - step;
            Gi[G.Tempo] = Math.Clamp(next, Score.IsS3m ? 330000 : 320000, high * 10000);
        }
    }

    private void JumpTo(int c, int param)
    {
        long value = Extended(c, param, 1) % 1099511627776L;
        Gi[G.JumpOrder] = (int)Math.Min(value, 65535);
        Gi[G.LoopStart] = 0;
        if (Gi[G.BreakRow] >= 0 && (Score.IsXm || quirks.Has(Quirk.ModBreakCancel))) Gi[G.BreakRow] = 0;
    }

    private void BreakTo(int c, int param)
    {
        if (Score.IsS3m && (param >> 4) * 10 + (param & 15) >= 64) return;
        Gi[G.LoopStart] = 0;
        if (Score.IsIt)
        {
            Gi[G.BreakRow] = (int)Math.Min(Extended(c, param, 1) % 1099511627776L, 65535);
            return;
        }

        int row = (param >> 4) * 10 + (param & 15);
        Gi[G.BreakRow] = row >= 64 && !Score.IsXm ? 0 : row;
    }
}
