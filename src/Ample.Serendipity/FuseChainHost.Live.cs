using System.IO;
using Ample.Language;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>The tree of a live note (plan M25, round 2): the same planner, the same twins and the same sums as a song, with the keyboard where the song has the block.</summary>
public sealed partial class FuseChainHost
{
    // set while the tree of a live note is made: the source of a block that the keyboard plays (or that stands for silence), by the output that is read
    private static readonly AsyncLocal<Func<string, string?, (IFuseInput Input, bool Mono)?>?> LiveSource = new();

    /// <summary>Gets the project that is open, for the live notes.</summary>
    internal IFuseProject? OpenProject => session();

    /// <summary>
    /// Makes the tree of a live note. Everything runs on the audio thread (a ring would add its own delay). A block without a live form is passed by; so is one that
    /// hears ahead when <paramref name="lookAhead"/> is false.
    /// </summary>
    /// <param name="project">The project: its templates and its takes (a normalize is measured on them).</param>
    /// <param name="path">The song.</param>
    /// <param name="text">Its text.</param>
    /// <param name="song">The part of the song the note goes through (<see cref="LiveSong.Of"/>).</param>
    /// <param name="target">The block that is listened to.</param>
    /// <param name="source">Gives the input of the instrument and of the silence, by block and output.</param>
    /// <param name="rate">The rate of the song.</param>
    /// <param name="lookAhead">Whether effects that delay the sound are kept.</param>
    /// <returns>The tree, or null when no effect is left; the song it plays; what was passed by, with the reason; and the delay in milliseconds that saves.</returns>
    internal static async Task<(FuseChainVoice? Tree, AmpleDocument Song, IReadOnlyList<LiveLeftOut> LeftOut, double SavesMs)> LiveTreeAsync(
        IFuseProject project, string path, string text, AmpleDocument song, string target, Func<string, string?, (IFuseInput Input, bool Mono)?> source, int rate, bool lookAhead)
    {
        List<LiveLeftOut> skipped = [];
        int? whole = null;   // the delay of the way with every effect in it: what runs side by side counts once
        double Saves(FuseChainVoice? tree) => whole is { } all ? Math.Max(0, all - (tree?.TreeLatencyFrames ?? 0)) * 1000.0 / rate : 0;
        void PassBy(string block, double ms, string why) =>
            skipped.Add(new LiveLeftOut(block, song.Blocks.FirstOrDefault(b => b.Name == block)?.Type ?? block, ms, why));
        (AmpleDocument Song, string Target)? at = (song, target);
        // a plugin effect runs once and belongs to the song: a second sound through it would be heard in the song, or the song in it
        // also while the song stands still: nobody can promise that the plugin forgets the keys. The glue's reset clears a CLAP and a VST2 plugin in place, as far as the
        // plugin itself does it (the phase of an LFO, a random generator, what it learnt from the sound may stay); a VST3 plugin has no reset here, so it is started again,
        // which is a reload, and with its window open nothing is cleared at all. The song could then sound different after playing the keys.
        foreach (BlockNode effect in song.Blocks.Where(b => b.Type == "plugin-effect").ToList())
        {
            if (at is not { } left || left.Song.Blocks.All(b => b.Name != effect.Name)) continue;
            PassBy(effect.Name, 0, LiveReasons.PluginOfSong);
            at = LiveSong.Without(left.Song, project.Spec, effect.Name, left.Target);
        }

        LiveSource.Value = source;
        BranchMeters.Value = null;
        HeldMeters.Value = null;
        using IDisposable inline = FuseWorkers.Inline();
        while (at is { } now)
        {
            FusePolicy policy = new() { ProjectRoot = project.ProjectRoot };
            if (FusePlan.For(now.Song, project.Spec, now.Target, null, rate, policy) is not { } plan) return (null, song, skipped, Saves(null));
            if (Stopped(plan, source) is { } stop)
            {
                PassBy(stop.Block, 0, LiveReasons.OnlyInSong);
                at = LiveSong.Without(now.Song, project.Spec, stop.Block, now.Target);
                continue;
            }

            TreeShare.Value = Shares.Of(plan);
            List<Stream> opened = [];
            FuseChainVoice? tree = await SubVoiceAsync(project, path, text, now.Song, plan, rate, 2, opened).ConfigureAwait(false);
            foreach (Stream s in opened) await s.DisposeAsync().ConfigureAwait(false);   // no take is under a live note
            if (tree is null)
            {
                // a block that must be measured first (a normalize, a vocoder) and cannot be: the last block of the way that needs it is passed by
                string? needs = plan.AllLive().LastOrDefault(b => now.Song.Blocks.Any(n => n.Name == b && Ample.Audio.Streaming.StreamingEffects.Measured(n.Type)));
                if (needs is null) return (null, song, skipped, Saves(null));
                PassBy(needs, 0, LiveReasons.NeedsSong);
                at = LiveSong.Without(now.Song, project.Spec, needs, now.Target);
                continue;
            }

            (string Block, int Frames)[] ahead = lookAhead ? [] : [.. tree.LookAheads().Where(a => a.Frames * 1000.0 / rate > LiveEffectChoices.FreeMs)];
            if (ahead.Length == 0) return (tree, now.Song, skipped, Saves(tree));
            whole ??= tree.TreeLatencyFrames;
            foreach ((string block, int frames) in ahead)
            {
                if (at is not { } left) break;
                PassBy(block, frames * 1000.0 / rate, LiveReasons.Adds(frames * 1000.0 / rate));
                at = LiveSong.Without(left.Song, project.Spec, block, left.Target);
            }
        }

        return (null, song, skipped, Saves(null));
    }

    // the first block a plan plays from its take: every branch must end at a source of the live note
    private static (string Block, string Why)? Stopped(FusePlan plan, Func<string, string?, (IFuseInput Input, bool Mono)?> source)
    {
        foreach (FusePlan under in (plan.Inputs?.Values ?? []).Concat(plan.Keys?.Values ?? []))
        {
            if (Stopped(under, source) is { } found) return found;
        }

        // it plays its sound in another order: a note that is played now has no future to play first
        if (plan.Timed is not null) return (plan.Source, $"{plan.Source} plays its sound in another order.");
        return plan.Inputs is { Count: > 0 } || source(plan.Source, plan.SourceOutput) is not null ? null : (plan.Source, plan.Why);
    }
}
