using System.IO;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

// The bottom of a chain that ends at a block that plays its sound in another order (FusePlan.Timed): the chains of its sounds, and what it plays of them (TimeMap)
public sealed partial class FuseChainHost
{
    private static async Task<(TimeSource? Source, string Why)> TimeBottomAsync(
        IFuseProject current, string path, string text, AmpleDocument parsed, FusePlan plan, int rate, int channels, List<Stream> opened, IDictionary<string, string>? toTake)
    {
        BlockNode node = parsed.Blocks.First(b => b.Name == plan.Source);
        int version = AmpleVersions.Of(parsed);
        Func<string, string> values = FuseParameters.Of(node, current.Spec, songVersion: version);
        StreamTiming timing = FusePlan.From(FusePlan.TimingOf(parsed, rate), node, parsed, current.Spec, current.ProjectRoot);
        FloatMode mode = TakePrecision.ModeOf(parsed.Project?.FloatTakes == true, parsed.Project?.FloatAll == true);
        bool floats = TakePrecision.MakesFloat(node, mode);

        // it plays its sound ahead of what is heard, which only a worker may do
        if (FuseWorkers.ForStudio is null) return (null, "the workers that play its sound ahead are off.");

        // what a trim keeps and where the slices of a chop begin is found in the whole take of the sound, once
        TimeTake? measured = null;
        if (TimeMap.NeedsTake(node.Type, values))
        {
            FusePlan of = plan.Inputs![FusePlanTime.Sound];
            FromLine from = node.Froms.First(f => !f.Disabled && f.Input == FusePlanTime.Sound);
            (WaveSource? sound, string message) = await BuildLogged(current, path, text, of.Target, PortRead(current.Spec, parsed, of with { Source = of.Target, SourceOutput = from.Output }));
            if (sound is null) return (null, message);
            if (IsStandIn(sound)) return (null, $"the sound of {of.Target}, which it measures first, is not made yet.");
            measured = await Task.Run(() => TakeForTime(current, sound));
        }

        List<(FuseChainVoice Voice, long Length, int Warm)> inputs = [];
        void Retire()
        {
            foreach ((FuseChainVoice v, _, _) in inputs) v.RetireAll();
        }

        try
        {
            return await TimeOfAsync();
        }
        catch
        {
            Retire();   // the voices made so far, with their workers
            throw;
        }

        async Task<(TimeSource? Source, string Why)> TimeOfAsync()
        {
            foreach ((string port, FusePlan under) in plan.Inputs!.OrderByDescending(i => i.Key == FusePlanTime.Sound))
            {
                if (await UnplacedAsync(current, path, text, parsed, under, rate, channels, opened, toTake) is not { } voice)
                {
                    Retire();
                    return (null, $"the sound of {under.Target} could not be made live.");
                }

                long length = port == FusePlanTime.Sound && measured is not null ? measured.Left.LongLength : TimeLength.Of(current.Spec, current.ProjectRoot, parsed, under, voice, timing.DeviceRate);
                inputs.Add((voice, length, WarmUpOf(current, parsed, under, rate)));
                if (length > 0) continue;
                Retire();
                return (null, $"how long {under.Target} is, is not known.");
            }

            TimeMap? map;
            try
            {
                map = TimeMap.Of(node.Type, values, inputs[0].Length, inputs.Count > 1 ? inputs[1].Length : -1, timing, SampleMath.Of(node, version), floats, StepGrid.Word.IsLegacy(node), measured);
            }
            catch (AmpleException e)
            {
                Retire();
                return (null, e.Message);   // the build says the same when the take is made
            }

            if (map is { Length: > 0 }) return (new TimeSource(map, inputs, floats, ChannelMode.Of(node, parsed) == "mono"), string.Empty);
            Retire();
            return (null, map is null ? "its values have no live form." : "it keeps no sound.");   // a lap of no frames cannot be played
        }
    }

    /// <summary>A tracker, or a sound in another order, right under the chain of the target: a worker plays it ahead, as it does every branch.</summary>
    /// <param name="bottom">The bottom of the chain of the target.</param>
    /// <param name="mono">Whether it is mono.</param>
    /// <param name="source">Its block.</param>
    /// <returns>The bottom, in a ring when it is one of these.</returns>
    internal static IFuseInput PlayedAhead(IFuseInput bottom, bool mono, string source) =>
        (bottom is PlacedInput placed ? placed.Inner : bottom) is InstrumentInput { Instrument.BlockType: "tracker" } or TimeSource && FuseWorkers.ForStudio is { } ahead
            ? new AheadInput(new FuseChainVoice(bottom, [], workers: ahead) { MonoOut = mono, SourceBlock = source }, ahead) : bottom;

    /// <summary>The blocks of a plan that found what they play in the whole take of their sound (a trim, a chop that looks for its slices), with the plan of that sound.</summary>
    /// <param name="plan">The plan.</param>
    /// <param name="parsed">The song.</param>
    /// <param name="spec">The templates.</param>
    /// <returns>The blocks.</returns>
    internal static IEnumerable<(string Block, FusePlan Sound)> MeasuredTimes(FusePlan plan, AmpleDocument parsed, SpecData spec)
    {
        foreach (FusePlan under in (plan.Inputs?.Values ?? []).Concat(plan.Keys?.Values ?? []))
        {
            foreach ((string, FusePlan) found in MeasuredTimes(under, parsed, spec)) yield return found;
        }

        if (plan.Timed is { } type && parsed.Blocks.FirstOrDefault(b => b.Name == plan.Source) is { } node
            && TimeMap.NeedsTake(type, FuseParameters.Of(node, spec, songVersion: AmpleVersions.Of(parsed)))) yield return (plan.Source, plan.Inputs![FusePlanTime.Sound]);
    }

    // as a normalize: what was found in the take stays until Listen again when a block under it is turned, and the log says so
    private void SayMeasuredBefore(FusePlan next, FusePlan was, AmpleDocument parsed, SpecData spec)
    {
        foreach ((string block, FusePlan sound) in MeasuredTimes(next, parsed, spec))
        {
            bool turned = sound.AllLive().Any(live => values.GetValueOrDefault(live) != Fingerprint(parsed.Blocks.First(b => b.Name == live)));
            if (!turned || !stale.Add(block)) continue;
            Log("warning", $"{block}: its input changed live; it keeps what was found in the take until Listen again (the build looks again)", block);
            PublishStates(was, parsed);
        }
    }

    // an instrument was turned, or got new notes, and the tree stays: a normalize after it keeps its gain, as it does when an effect before it is turned (Edited)
    private void SayMeasuredAfter(IReadOnlyCollection<string> turned, FusePlan plays, FusePlan was, AmpleDocument parsed)
    {
        if (turned.Count == 0) return;
        foreach (string live in plays.AllLive().Distinct(StringComparer.Ordinal))
        {
            if (parsed.Blocks.FirstOrDefault(b => b.Name == live) is not { } node || !Ample.Audio.Streaming.StreamingEffects.Measured(node.Type)) continue;
            if (!KeyReadsOf(parsed, live).Overlaps(turned) || !stale.Add(live)) continue;
            Log("warning", $"{live}: its input changed live; it keeps what was measured on the take until Listen again (the build measures it again)", live);
            PublishStates(was, parsed);
        }
    }

    private static string? PrintOf(AmpleDocument? song, string block) => song?.Blocks.FirstOrDefault(b => b.Name == block) is { } node ? Fingerprint(node) : null;

    // a chain that stands at another place than the rest of the tree (as CutBottomAsync): it shares no branch with it, and a sound that is also read elsewhere has its meters there
    private static async Task<FuseChainVoice?> UnplacedAsync(
        IFuseProject current, string path, string text, AmpleDocument parsed, FusePlan under, int rate, int channels, List<Stream> opened, IDictionary<string, string>? toTake)
    {
        TreeShare.Value = current is PulseProject ? Shares.Of(under) : null;   // for this chain only: what an async method sets here does not flow back to its caller
        if (parsed.Blocks.Count(b => !b.Skipped && b.Froms.Any(f => !f.Disabled && f.Block == under.Target)) > 1) (BranchMeters.Value, HeldMeters.Value) = (null, null);
        return await MakeSubVoiceAsync(current, path, text, parsed, under, rate, channels, opened, toTake, unplaced: true);
    }

    // a take as the engine reads it for a trim or a chop: both channels on the 16-bit scale
    private static TimeTake TakeForTime(IFuseProject current, WaveSource sound)
    {
        using Stream stream = current.OpenBlockSound(sound, CancellationToken.None);
        using MemoryStream all = new();
        stream.CopyTo(all);
        return TimeTake.Of(all.ToArray());
    }
}
