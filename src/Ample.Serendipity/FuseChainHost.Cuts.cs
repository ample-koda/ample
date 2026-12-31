using System.Collections.Concurrent;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <content>
/// The sound under a placed block (<see cref="CutSource"/>), by play mode (owner, 2026-12-30). A live chain is warmed up for at most two seconds before
/// the bars that are read, and a long echo or reverb needs more than that to sound as the build has it. So a sound that remembers that long plays from its
/// take: in Fuse always, in Pulse for as long as there is a take of this text. After a change Pulse takes the live chain, and nobody waits.
/// </content>
public sealed partial class FuseChainHost
{
    /// <summary>What a tree does with the sounds under its placed blocks.</summary>
    /// <param name="turned">The blocks that were turned since the text was written: a take cannot have that value, so what they feed plays live.</param>
    internal sealed class CutTakes(IReadOnlyCollection<string> turned)
    {
        private readonly ConcurrentDictionary<string, byte> taken = new(StringComparer.Ordinal);

        /// <summary>Gets the sounds that play from their take.</summary>
        public ICollection<string> Taken => taken.Keys;

        /// <summary>Notes that a sound plays from its take.</summary>
        /// <param name="target">The sound.</param>
        public void Take(string target) => taken.TryAdd(target, 0);

        /// <summary>Whether a block that was turned lies in a sound.</summary>
        /// <param name="song">The song.</param>
        /// <param name="target">The sound.</param>
        /// <returns>True when its take is not what is asked.</returns>
        public bool Turned(AmpleDocument song, string target) => turned.Count > 0 && FusePolicy.HotUnder(song, target, turned);

        /// <summary>Whether a block lies in a sound that plays from its take: a turn of it is not heard there.</summary>
        /// <param name="song">The song.</param>
        /// <param name="block">The block.</param>
        /// <returns>True when it does.</returns>
        public bool Holds(AmpleDocument song, string block) => Taken.Any(t => FusePolicy.HotUnder(song, t, [block]));

        /// <summary>Whether an edit changes a sound that plays from its take: the tree is made again then.</summary>
        /// <param name="before">The song that plays, or null when it is not known.</param>
        /// <param name="now">The song as it is written now.</param>
        /// <returns>The sound, or null.</returns>
        public string? Changed(AmpleDocument? before, AmpleDocument now) =>
            Taken.FirstOrDefault(t => before is null || PrintUnder(before, t) != PrintUnder(now, t));
    }

    // set while a tree is made: where CutBottomAsync asks and notes which sounds play from their take (null: a tree without turns that nobody follows)
    private static readonly AsyncLocal<CutTakes?> TreeCuts = new();

    // set while a tree is made: what is turned in it, for its branches that come in later
    private static readonly AsyncLocal<TreeTurns?> TurnsOfTree = new();

    private readonly HashSet<string> turnedSinceText = new(StringComparer.Ordinal);
    private readonly HashSet<string> turnsAsked = new(StringComparer.Ordinal);   // the turned blocks a tree is on its way for: asked once, not at every move
    private string? turnedText;
    private CutTakes cutTakes = new([]);   // of the tree that plays

    // everything in the song that a sound is made of, as text
    private static string PrintUnder(AmpleDocument song, string target)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        Stack<string> open = new([target]);
        List<string> parts = [];
        while (open.TryPop(out string? name))
        {
            if (!seen.Add(name) || song.Blocks.FirstOrDefault(b => b.Name == name) is not { } node) continue;
            parts.Add(string.Join(
                '\n',
                [
                    name, node.Type, node.Skipped ? "skipped" : string.Empty, Fingerprint(node),
                    .. node.Parts.Select(p => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"@{p.At}+{p.Length}")),
                    .. node.Froms.Select(f => f.Block + "." + f.Output + ">" + f.Input + (f.Disabled ? "-" : string.Empty)),
                    .. node.ControlRefs.Select(r => r.Parameter + "~" + r.Block),
                ]));
            foreach (FromLine from in node.Froms) open.Push(from.Block);
            foreach (FromLine link in ChokeGroup.Links(node, song.Blocks)) open.Push(link.Block);   // what cuts it is no cable
            foreach (ControlRef control in node.ControlRefs) open.Push(control.Block);
        }

        return string.Join("\n\n", parts);
    }

    /// <summary>The plan of the sound under a placed block as it is made now: its take where a live chain is not the build's, else the chain.</summary>
    /// <param name="current">The project; a <see cref="PulseProject"/> never waits for a take.</param>
    /// <param name="path">The song's path.</param>
    /// <param name="text">The song's text.</param>
    /// <param name="parsed">The parsed song.</param>
    /// <param name="under">The plan of the sound.</param>
    /// <param name="rate">The rate of the tree.</param>
    /// <param name="cuts">The choices of the tree, or null.</param>
    /// <returns>The plan.</returns>
    internal static async Task<FusePlan> UnderCutAsync(
        IFuseProject current, string path, string text, AmpleDocument parsed, FusePlan under, int rate, CutTakes? cuts)
    {
        ArgumentNullException.ThrowIfNull(under);
        // a memory shorter than the warm-up gives the build's bars live
        if (MemoryAlong(current, parsed, under, rate) < 2L * rate || cuts?.Turned(parsed, under.Target) == true) return under;
        FusePlan take = new(under.Target, under.Target, [], under.Why, SourceOutput: under.Reads?.GetValueOrDefault(under.Target) ?? under.SourceOutput);
        if (current is PulseProject
            && await LookAsync(current, path, text, under.Target, PortRead(current.Spec, parsed, take)) is null)
        {
            return under;   // changed, or never built
        }

        cuts?.Take(under.Target);
        return take;
    }

    // the choices of the tree that is made now; what was turned counts until the text changes
    private CutTakes CutsFor(string now)
    {
        if (now != turnedText) turnedSinceText.Clear();
        turnedText = now;
        return new CutTakes([.. turnedSinceText]);
    }

    // a turn of a block in a sound that plays from its take: that sound is made live and the turn is given to it. True when it is on its way.
    // The tree that plays decides, not whether this is the first turn since the text: a tree that was on its way already knows nothing of the turn
    private bool TurnUnderCut(IFuseProject current, string block, IReadOnlyList<(string Name, string Value)> values)
    {
        turnedSinceText.Add(block);
        if (cutTakes.Taken.Count == 0 || !cutTakes.Holds(Heard(current), block)) return false;
        foreach ((string name, string value) in values) turnedMeanwhile[(block, name)] = value;
        if (turnsAsked.Add(block)) RelistenForDrag(block);
        return true;
    }

    // a tree plays: what was asked for it is answered, and a turn it does not know is asked for again
    private void CutsLand(CutTakes cuts)
    {
        cutTakes = cuts;
        turnsAsked.Clear();
    }

    // Stop: a turn that was not written is over
    private void ForgetTurns()
    {
        turnedSinceText.Clear();
        turnsAsked.Clear();
    }

    // How long a sound remembers: the blocks of a chain one after the other hold the sound of each other, so their memories add up; of the chains that
    // come together (a mixer, a key) the longest counts. (A warm-up, WarmUpOf, takes the longest block: it has a cap of two seconds anyway.)
    private static long MemoryAlong(IFuseProject current, AmpleDocument parsed, FusePlan plan, int rate) =>
        plan.Live.Sum(name => (long)MemoryOf(current, parsed, plan, name, rate))
        + (plan.Inputs?.Values ?? []).Concat(plan.Keys?.Values ?? []).Select(sub => MemoryAlong(current, parsed, sub, rate)).DefaultIfEmpty(0).Max();
}
