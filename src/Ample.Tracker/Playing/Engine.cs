// After OpenMPT soundlib/Snd_fx.cpp and Sndmix.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Playing;

/// <summary>The replay engine: rows, ticks, notes, effects and envelopes. All that it remembers is in flat lists, so that a state is a copy.
/// Allocates nothing after it is made.</summary>
internal sealed partial class Engine
{
    /// <summary>What <see cref="V.Command"/> holds.</summary>
    internal const int Arpeggiates = 1;
    internal const int Tremors = 2;

    /// <summary>A whole fade.</summary>
    internal const int FullFade = 65536;

    internal readonly Score Score;

    /// <summary>The numbers of the voices, by <see cref="V"/>.</summary>
    internal readonly int[] Vi;

    /// <summary>The fractions of the voices, by <see cref="W"/>.</summary>
    internal readonly double[] Vd;

    /// <summary>The numbers of the song, by <see cref="G"/>.</summary>
    internal readonly int[] Gi = new int[G.Size];
    internal readonly TickClock Clock;
    /// <summary>The tempo of the song around it, when that changes.</summary>
    internal readonly OuterClock Outer;

    /// <summary>The FM chip, or null when no sample needs it.</summary>
    internal readonly OplBank? Opl;

    /// <summary>The sound chip of the Amiga, or null when no voice uses it or nothing is heard.</summary>
    internal readonly PaulaBank? Paula;

    /// <summary>The samples that EFx changes.</summary>
    internal readonly TurnedLoops Turned;

    /// <summary>The plugins, or null when the module uses none.</summary>
    internal readonly PluginRack? Plugins;

    /// <summary>What a program outside moves, or null.</summary>
    internal readonly ITrackerControls? Controls;

    /// <summary>The next frame, counted from the start of play.</summary>
    internal long Frame;

    /// <summary>True when the tick that just began is the first of a row.</summary>
    internal bool RowBegan;

    /// <summary>True when the row that just began follows the end of the order list.</summary>
    internal bool SongOver;

    /// <summary>The frame where the song ends and the tail begins; long.MaxValue while nobody knows it.</summary>
    internal long EndFrame = long.MaxValue;

    /// <summary>The frames where the song starts again.</summary>
    internal long[] Passes = [];

    /// <summary>How many voices were wanted and not free.</summary>
    internal int Lost;

    /// <summary>What the voices left behind that ended away from silence.</summary>
    internal readonly Rests Rests = new();

    private readonly TrackerQuirks quirks;
    private readonly TrackerPlayOptions options;
    private readonly float[] curve = new float[1];

    // the tick of the channel that is worked on: that of the row, or its own for a note from outside
    private int tick;
    private int span;      // ticks before the row starts again
    private bool first;    // the first tick, also of a repetition

    internal Engine(Score score, PluginRack? plugins, ITrackerControls? controls, bool sounds)
    {
        Score = score;
        quirks = score.Quirks;
        options = score.Options;
        Vi = new int[score.Voices * V.Size];
        Vd = new double[score.Voices * W.Size];
        Clock = new TickClock(score.Rate, score.Profile.Tempo, options.TempoFactor, options.Ticks);
        Outer = new OuterClock(options.TempoMap);
        Opl = score.HasOpl ? new OplBank(score.Rate, quirks.Has(Quirk.OplBeatingOscillators), score.Voices) : null;
        Paula = score.HasPaula && sounds ? new PaulaBank(score) : null;
        Turned = new TurnedLoops(score);
        Plugins = plugins;
        Controls = controls;
        Reset();
    }

    /// <summary>Everything as before the first row.</summary>
    internal void Reset()
    {
        Array.Clear(Vi);
        Array.Clear(Vd);
        Array.Clear(Gi);
        Clock.Reset();
        Outer.Steady = 0;
        Frame = 0;
        RowBegan = false;
        SongOver = false;
        Lost = 0;
        Gi[G.Speed] = Score.FirstSpeed;
        Gi[G.Tempo] = Score.FirstTempo;
        Gi[G.GlobalVolume] = Score.Profile.GlobalVolume;
        Gi[G.MasterFrom] = Whole;
        Gi[G.MasterGoal] = -1;
        Gi[G.Pattern] = -1;
        Gi[G.Tick] = 0x3FFFFFFF;
        Gi[G.Turned] = 1;
        Gi[G.NextOrder] = options.StartOrder;
        Gi[G.NextRow] = options.StartRow;
        Gi[G.Random] = SeedOf(options.Seed);
        for (int c = 0; c < Score.Voices; c++) ResetVoice(c);
        Opl?.Reset();
        Paula?.Reset();
        Turned.Reset();
        Rests.Count = 0;
        Plugins?.Reset();
        Array.Clear(Unplayed);
        TakeChase();
        if (Score.PlugChase is not null) Plugins?.Take(Score.PlugChase);
    }

    // the numbers of a channel in Score.Chase
    private const int ChasePart = 6;

    /// <summary>Song values that play up to the first row leaves behind, when the song starts in the middle.</summary>
    private void TakeChase()
    {
        int[] chase = Score.Chase;
        if (chase.Length == 0) return;
        Gi[G.Speed] = chase[0];
        Gi[G.Tempo] = chase[1];
        Gi[G.GlobalVolume] = chase[2];
        for (int c = 0; c < Score.Channels; c++)
        {
            Vi[c * V.Size + V.ChanVolume] = chase[c * ChasePart + 3];
            Vi[c * V.Size + V.Pan] = chase[c * ChasePart + 4];
            Vi[c * V.Size + V.Surround] = chase[c * ChasePart + 5];
            Vi[c * V.Size + V.NewInstr] = chase[c * ChasePart + 6];
            Vi[c * V.Size + V.PlugChannel] = chase[c * ChasePart + 8];
        }
    }

    /// <summary>What <see cref="TakeChase"/> takes, as it is now.</summary>
    internal int[] MakeChase()
    {
        int[] chase = new int[Score.Channels * ChasePart + 3];
        chase[0] = Gi[G.Speed];
        chase[1] = Gi[G.Tempo];
        chase[2] = Gi[G.GlobalVolume];
        for (int c = 0; c < Score.Channels; c++)
        {
            int v = c * V.Size;
            chase[c * ChasePart + 3] = Vi[v + V.ChanVolume];
            chase[c * ChasePart + 4] = Vi[v + V.KeepPan] != 0 ? Vi[v + V.KeepPan] - 1 : Vi[v + V.Pan];
            chase[c * ChasePart + 5] = Vi[v + V.KeepPan] != 0 ? Vi[v + V.KeepSurround] : Vi[v + V.Surround];

            // a note without a number takes the last one, as after a jump in OpenMPT (GetLength keeps nNewIns); a macro goes to the plugin of the one that played
            int number = Score.ByInstruments ? Vi[v + V.Instr] : Vi[v + V.Sample];
            chase[c * ChasePart + 6] = Vi[v + V.NewInstr] != 0 ? Vi[v + V.NewInstr] : number;
            chase[c * ChasePart + 7] = Vi[v + V.Instr];
            chase[c * ChasePart + 8] = Vi[v + V.PlugChannel];
        }

        return chase;
    }

    //js-skip
    internal static int SeedOf(ulong seed)
    {
        uint low = (uint)seed, high = (uint)(seed >> 32);
        uint mixed = low ^ ((high << 13) | (high >> 19)) ^ 0x9E3779B9;
        return mixed == 0 ? 1 : (int)mixed;
    }

    //js: static seedOf(seed) {
    //js:   const all = BigInt.asUintN(64, BigInt(seed)), low = Number(all & 0xFFFFFFFFn), high = Number(all >> 32n);
    //js:   const mixed = low ^ ((high << 13) | (high >>> 19)) ^ 0x9E3779B9;
    //js:   return mixed === 0 ? 1 : mixed;
    //js: }

    private void ResetVoice(int c)
    {
        int v = c * V.Size;
        Vi[v + V.C5] = 8363;
        Vi[v + V.Cutoff] = 127;
        Vi[v + V.VolRelease] = -1;
        Vi[v + V.PlugBend] = 8192;
        Vi[v + V.OwnTick] = -1;
        Vi[v + V.Pan] = 128;
        Vi[v + V.ChanVolume] = 64;
        if (Score.IsMod) Vi[v + V.InstVolume] = 8192;
        Vi[v + V.Finetune] = 0x8000;
        Vd[c * W.Size + W.VibratoFactor] = 1;
        if (quirks.Has(Quirk.ItInitialNoteMemory))
        {
            Vi[v + V.Note] = 1;
            Vi[v + V.NewNote] = 1;
        }

        if (c >= Score.Channels) return;
        TrackerChannel channel = Score.Module.Channels[c];
        Vi[v + V.Pan] = channel.Pan;
        Vi[v + V.ChanVolume] = channel.Volume;
        Vi[v + V.Surround] = channel.Surround ? 1 : 0;
        Vi[v + V.Muted] = Score.Muted[c];
    }

    /// <summary>A random number of 32 bits (xorshift).</summary>
    private int Random()
    {
        uint x = (uint)Gi[G.Random];
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        Gi[G.Random] = (int)x;
        return (int)x;
    }

    /// <summary>-64 to 63, the random wave of IT.</summary>
    private int RandomWave() => ((Random() >> 8) & 127) - 64;

    /// <summary>-128 to 127, the size of a random swing.</summary>
    private int RandomSwing() => ((Random() >> 8) & 255) - 128;

    /// <summary>The ticks of a row with its delays.</summary>
    internal int TicksOnRow => (int)Math.Min(0x3FFFFFFFL, (long)(Gi[G.Speed] + Gi[G.TickDelay]) * Math.Max(1, Gi[G.RowDelay]));

    /// <summary>Works out the next tick: the row, the effects, the voices. Afterwards <see cref="G.Left"/> holds its frames.</summary>
    internal void BeginTick()
    {
        RowBegan = false;
        SongOver = false;
        while (Gi[G.Pass] < Passes.Length && Frame >= Passes[Gi[G.Pass]]) Gi[G.Pass]++;
        if (Frame >= EndFrame && Gi[G.Tail] == 0) BeginTail();
        bool rows = options.PlayPatterns && Gi[G.Tail] == 0;
        if (rows)
        {
            Gi[G.Tick]++;
            if (Gi[G.Tick] >= TicksOnRow)
            {
                NextRow();
                RowBegan = Gi[G.Ended] == 0;
                if (Gi[G.Ended] != 0)
                {
                    Gi[G.Left] = 1;
                    return;
                }
            }
        }
        else if (++Gi[G.Tick] >= Gi[G.Speed]) Gi[G.Tick] = 0;

        span = Math.Max(1, Gi[G.Speed] + Gi[G.TickDelay]);
        Gi[G.First] = FirstTick() ? 1 : 0;
        Gi[G.BreakRow] = -1;
        Gi[G.JumpOrder] = -1;
        Gi[G.LoopTarget] = -1;
        for (int c = 0; c < Score.Voices; c++)
        {
            if (Vi[c * V.Size + V.Fading] == 2) EndFaded(c * V.Size);
        }

        if (rows)
        {
            tick = Gi[G.Tick];
            first = Gi[G.First] != 0;
            for (int c = 0; c < Score.Channels; c++) RunChannel(c);
            if (first) Navigate();
        }

        for (int c = Score.Channels; c < Score.Spare; c++) RunOutside(c);
        StrikeOutside();
        int frames = Clock.Next(Gi[G.Tempo], Math.Max(1, Gi[G.Speed]), Score.BeatOf(Gi[G.Pattern]), Score.WeightOf(Gi[G.Pattern], Gi[G.Row]));
        frames = Outer.Next(frames, Frame);
        Gi[G.Left] = frames;
        AimMaster();
        Plugins?.Tick(frames, Gi[G.Tempo]);
        tick = Gi[G.Tick];
        first = Gi[G.First] != 0;
        for (int c = 0; c < Score.Voices; c++)
        {
            if (c < Score.Spare || Vi[c * V.Size + V.Owner] != 0) MoveVoice(c);
        }
    }

    /// <summary>A voice that glided to nothing at the end of its fade: it is over as a sample that ran out is, and stands at its start again.</summary>
    private void EndFaded(int v)
    {
        if (Vi[v + V.Length] == 0) return;
        Vi[v + V.Length] = 0;
        Vi[v + V.Backward] = 0;
        GoTo(v, 0);
    }

    private bool FirstTick()
    {
        int now = Gi[G.Tick];
        if (now == 0) return true;
        if (Score.IsXm || (Score.IsMod && !Score.IsPt)) return false;
        return now < TicksOnRow && now % span == 0;
    }

    /// <summary>After the last row: keys go up, and what would sound for ever is cut.</summary>
    private void BeginTail()
    {
        Gi[G.Tail] = 1;
        Gi[G.Tick] = Gi[G.Speed];

        // without the patterns there are only notes from outside, and their own ends release them
        if (!options.PlayPatterns) return;
        for (int c = 0; c < Score.Voices; c++)
        {
            int v = c * V.Size;
            ClearCell(v);
            Vi[v + V.Porta] = 0;
            Vi[v + V.Vibrato] = 0;
            Vi[v + V.Tremolo] = 0;
            Vi[v + V.Panbrello] = 0;
            Vi[v + V.Command] = 0;
            if (Vi[v + V.PlugNote] != 0) PlugOff(c);
            if (Vi[v + V.Length] == 0 && Vi[v + V.Opl] == 0) continue;
            KeyUp(c);
            // it fades now, or when its envelope has run out (S78 can turn one on that has no points: that never ends)
            ScoreInstrument mine = Score.Instruments[Vi[v + V.Instr]];
            bool runs = Vi[v + V.VolOn] != 0 && mine.Volume.Ticks.Length > 0;
            bool ends = (Vi[v + V.Fading] != 0 || runs) && Vi[v + V.Instr] != 0 && mine.Source.Fadeout > 0;
            if (Vi[v + V.Opl] != 0) Opl?.Off(c);
            else if (!ends && Vi[v + V.Loop] != 0) StopVoice(v);
        }

        Plugins?.AllNotesOff();
    }

    private void ClearCell(int v)
    {
        Vi[v + V.RowNote] = 0;
        Vi[v + V.RowInstr] = 0;
        Vi[v + V.RowVolCmd] = 0;
        Vi[v + V.RowVol] = 0;
        Vi[v + V.RowCmd] = 0;
        Vi[v + V.RowParam] = 0;
    }

    /// <summary>Lets a voice glide to silence at this tick and frees it.</summary>
    private void StopVoice(int v)
    {
        Vi[v + V.Fade] = 0;
        Vi[v + V.Fading] = 1;
        Vi[v + V.Quick] = 1;
    }

    /// <summary>Notes from outside that lie at the frame of this tick or before it.</summary>
    private void StrikeOutside()
    {
        while (Gi[G.Outside] < options.Notes.Length && options.Notes[Gi[G.Outside]].Frame <= Frame)
        {
            TrackerOutsideNote note = options.Notes[Gi[G.Outside]];
            Gi[G.Outside]++;
            if (!Bends(note)) Strike(Score.Channels + note.Channel - 1, note.Cell, note.Off, note.Cents);
        }
    }

    /// <summary>The frame of the next note from outside, or long.MaxValue.</summary>
    internal long NextOutside => Gi[G.Outside] < options.Notes.Length ? options.Notes[Gi[G.Outside]].Frame : long.MaxValue;

    /// <summary>Strikes the notes from outside that are due inside a tick, and works out their voices at once.</summary>
    internal void StrikeInside()
    {
        while (Gi[G.Outside] < options.Notes.Length && options.Notes[Gi[G.Outside]].Frame <= Frame)
        {
            TrackerOutsideNote note = options.Notes[Gi[G.Outside]];
            Gi[G.Outside]++;
            if (!Bends(note)) StrikeNow(Score.Channels + note.Channel - 1, note.Cell, note.Off, note.Cents);
        }
    }

    /// <summary>Gives the note on a channel only another bend: the next tick plays it.</summary>
    private bool Bends(TrackerOutsideNote note)
    {
        if (note.Off || !note.Cell.IsEmpty) return false;
        Vi[(Score.Channels + note.Channel - 1) * V.Size + V.Bent] = note.Cents;
        return true;
    }

    /// <summary>Strikes one note on a virtual channel between two ticks.</summary>
    internal void StrikeNow(int c, TrackerCell cell, bool off, int cents)
    {
        // a note for the ear is no strike of the song: a state is the same with and without it
        int strikes = Gi[G.Strikes], moved = Gi[G.LastMoved];
        Strike(c, cell, off, cents);
        if (c >= Score.Ear)
        {
            Gi[G.Strikes] = strikes;
            Gi[G.LastMoved] = moved;
        }

        tick = 0;
        first = true;
        MoveVoice(c);
        for (int b = Score.Spare; b < Score.Voices; b++)
        {
            if (Vi[b * V.Size + V.Owner] == c + 1 && Vi[b * V.Size + V.Quick] != 0) MoveVoice(b);
        }

        tick = Gi[G.Tick];
        first = Gi[G.First] != 0;
    }

    private void Strike(int c, TrackerCell cell, bool off, int cents)
    {
        int v = c * V.Size;
        ResetRow(v);
        if (off)
        {
            ClearCell(v);
            Vi[v + V.RowNote] = TrackerNote.Off;
        }
        else SetCell(v, cell);

        Vi[v + V.OwnTick] = 0;
        tick = 0;
        first = true;
        span = Math.Max(1, Gi[G.Speed]);
        RunChannel(c);
        Vi[v + V.OwnTick] = 1;
        // after the row: the note before it may go on as a voice of its own, with its own bend
        if (!off) Vi[v + V.Bent] = cents;

        // without an instrument nothing ends a sample that repeats, and nobody writes a cut after it
        if (off && Vi[v + V.Instr] == 0 && Vi[v + V.Loop] != 0) StopVoice(v);
    }

    /// <summary>The next tick of a note from outside: its effect lasts one row of the module's speed.</summary>
    private void RunOutside(int c)
    {
        int v = c * V.Size;
        if (Vi[v + V.OwnTick] < 0) return;
        tick = Vi[v + V.OwnTick];
        span = Math.Max(1, Gi[G.Speed]);
        if (tick >= span)
        {
            ResetRow(v);
            ClearCell(v);
            Vi[v + V.OwnTick] = -1;
            return;
        }

        first = false;
        Vi[v + V.Quick] = 0;
        RunChannel(c);
        Vi[v + V.OwnTick] = tick + 1;
    }

    private void SetCell(int v, TrackerCell cell)
    {
        Vi[v + V.RowNote] = cell.Note;
        Vi[v + V.RowInstr] = cell.Instrument;
        Vi[v + V.RowVolCmd] = (int)cell.VolumeCommand;
        Vi[v + V.RowVol] = cell.Volume;
        Vi[v + V.RowCmd] = (int)cell.Effect;
        Vi[v + V.RowParam] = cell.Param;
    }

    /// <summary>What a new row takes away from a channel.</summary>
    private void ResetRow(int v)
    {
        Vi[v + V.Vibrato] = 0;
        Vi[v + V.Tremolo] = 0;
        Vi[v + V.Panbrello] = 0;
        Vi[v + V.Command] = 0;
        Vi[v + V.TuneSlide] = 0;
        if (!quirks.Has(Quirk.ItWaves)) Vi[v + V.PanbrelloOffset] = 0;
    }

    private static bool IsNote(int note) => note >= 1 && note <= 120;

    private bool HasInstrument(int v) => Vi[v + V.Instr] != 0;

    private bool Plays(int v) => Vi[v + V.Length] != 0 && Steps(v);

    /// <summary>Whether a voice has a step, also when its sound was moved to the background in this tick.</summary>
    private bool Steps(int v) => Vi[v + V.Inc] != 0 || Vd[v / V.Size * W.Size + W.IncFrac] != 0;
}
