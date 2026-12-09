using Ample.Engine.Pulse;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>Phase 6 of plan/pulse/segments-on-demand.md: the three execution policies as a pure evaluator over a song, the templates' contracts and the compile-time facts.</summary>
public sealed class PulseExecutionPolicyTests
{
    private const ExecutionPolicy Strict = ExecutionPolicy.StrictRealtime;
    private const ExecutionPolicy Adaptive = ExecutionPolicy.AdaptiveLive;
    private const ExecutionPolicy Exact = ExecutionPolicy.ExactPlayback;

    private const string Head = "composition \"p\" { ample 1  tempo 120  master-seed 7 }\nmidi-clip chords at 1 for 4 {\n  chords Am F C G\n}\n"
        + "piano piano pinned@2.0 at 1 for 4 {\n  from chords.notes -> notes\n}\n";

    private const string PureLive = Head + "eq e {\n  from piano.audio -> audio\n}\nvolume v {\n  from e.audio -> audio\n}\nmaster master {\n  from v.audio -> audio\n}\n";
    private const string WithReverse = Head + "reverse r {\n  from piano.audio -> audio\n}\nmaster master {\n  from r.audio -> audio\n}\n";
    private const string WithVocoder = Head + "vocoder voc {\n  from piano.audio -> carrier\n  from piano.audio -> modulator\n}\nmaster master {\n  from voc.audio -> audio\n}\n";
    private const string WithAi = Head + "ace-music ai {\n  style \"lofi\"\n}\neq e {\n  from ai.audio -> audio\n}\nmaster master {\n  from e.audio -> audio\n}\n";
    private const string WithNormalize = Head + "normalize n {\n  from piano.audio -> audio\n}\nvolume v {\n  from n.audio -> audio\n}\nmaster master {\n  from v.audio -> audio\n}\n";
    private const string WithPitch = Head + "pitch p {\n  from piano.audio -> audio\n}\nmaster master {\n  from p.audio -> audio\n}\n";
    private const string Automated = Head + "eq e {\n  enabled auto(1:on, 2:off)\n  from piano.audio -> audio\n}\nmaster master {\n  from e.audio -> audio\n}\n";
    private const string MixerOneBad = Head + "reverse r {\n  from piano.audio -> audio\n}\neq e {\n  from piano.audio -> audio\n}\n"
        + "mixer mix {\n  from e.audio -> audio1\n  from r.audio -> audio2\n}\nmaster master {\n  from mix.audio -> audio\n}\n";
    private const string MixerAllBad = Head + "reverse r1 {\n  from piano.audio -> audio\n}\nreverse r2 {\n  from piano.audio -> audio\n}\n"
        + "mixer mix {\n  from r1.audio -> audio1\n  from r2.audio -> audio2\n}\nmaster master {\n  from mix.audio -> audio\n}\n";
    private const string KeyedBad = Head + "reverse r {\n  from piano.audio -> audio\n}\ncompressor c {\n  from piano.audio -> audio\n  from r.audio -> key\n}\n"
        + "master master {\n  from c.audio -> audio\n}\n";

    private static readonly string[] AllSongs = [PureLive, WithReverse, WithVocoder, WithAi, WithNormalize, WithPitch, Automated, MixerOneBad, MixerAllBad, KeyedBad];

    internal static AmpleDocument Parse(string text) => Parser.Parse(text, EngineRig.Spec);

    private static PulseEvaluation Run(string song, ExecutionPolicy policy, IPulseFacts? facts = null, ExecutionPolicyScope? scope = null) =>
        ExecutionPolicyEvaluator.Evaluate(Parse(song), EngineRig.Spec, scope ?? new ExecutionPolicyScope { GlobalDefault = policy }, facts ?? new StreamingBlockFacts());

    private static BlockVerdict V(PulseEvaluation e, string block) => e.Of(block) ?? throw new InvalidOperationException("no block " + block);

    /// <summary>Facts for a test: effects have an exact twin unless the table says otherwise; takes are listed.</summary>
    private sealed class Facts(Dictionary<string, TwinFact>? twins = null, params string[] takes) : IPulseFacts
    {
        public TwinFact? TwinOf(BlockNode block, TemplateSpec blockSpec) => blockSpec.Category != "Effects" ? null
            : twins is not null && twins.TryGetValue(block.Name, out TwinFact? t) ? t : new TwinFact(true, true, 0, 0);

        public bool HasTake(BlockNode block) => takes.Contains(block.Name);

        public bool HasAnalysis(BlockNode block) => false;
    }

    private static readonly TwinFact None = new(false, false, 0, 0);
    private static readonly TwinFact Approx = new(true, false, 100, 0);

    [Fact]
    public void The_templates_carry_their_contracts_into_the_spec()
    {
        Assert.All(EngineRig.Spec.Templates.Values.Where(t => !t.Component), t => Assert.True(t.Pulse is { RealtimeClasses.Count: > 0 }, t.Id));
        Assert.Equal([RealtimeClass.Lookahead], EngineRig.Spec.Templates["reverse"].Pulse!.RealtimeClasses);
        Assert.Contains(RealtimeClass.Cannot, EngineRig.Spec.Templates["ace-music"].Pulse!.RealtimeClasses);
        Assert.Equal("Effects", EngineRig.Spec.Templates["reverse"].Category);
        PortSpec lane = EngineRig.Spec.Templates["mixer"].Inputs.First(p => p.Stream == "audio1");
        Assert.Equal(new PortPulse("audio", "same", true), lane.Pulse);
        Assert.Equal("key", EngineRig.Spec.Templates["compressor"].Inputs.First(p => p.Stream == "key").Pulse!.Role);
    }

    [Theory]
    [InlineData(Strict)]
    [InlineData(Adaptive)]
    [InlineData(Exact)]
    public void A_pure_live_chain_is_live_under_every_policy(ExecutionPolicy policy)
    {
        PulseEvaluation e = Run(PureLive, policy);
        Assert.All(e.Blocks, v => Assert.Equal((BranchState.Live, false, null), (v.State, v.Approximate, v.Reason)));
        Assert.Equal(["master"], e.ListeningPoints);
        Assert.Equal(["chords", "piano", "e", "v", "master"], e.Branch("master").Select(v => v.Block));
    }

    [Theory]
    [InlineData(Strict, BranchState.Excluded, PulseReasonKind.UnboundedLookahead, PulseReasonKind.InputExcluded)]
    [InlineData(Adaptive, BranchState.Prepared, PulseReasonKind.UnboundedLookahead, PulseReasonKind.InputNotLive)]
    [InlineData(Exact, BranchState.Waiting, PulseReasonKind.UnboundedLookahead, PulseReasonKind.InputNotLive)]
    public void Reverse_in_a_chain_is_excluded_prepared_or_waited_for(ExecutionPolicy policy, BranchState state, PulseReasonKind own, PulseReasonKind downstream)
    {
        PulseEvaluation e = Run(WithReverse, policy);
        Assert.Equal(BranchState.Live, V(e, "piano").State);
        BlockVerdict r = V(e, "r");
        Assert.Equal((state, state, own, false), (r.Own, r.State, r.Reason!.Kind, r.Approximate));
        BlockVerdict master = V(e, "master");
        Assert.Equal((BranchState.Live, state, downstream, "r"), (master.Own, master.State, master.Reason!.Kind, master.BlockedBy));
        Assert.Contains("needs the end of its input", r.Reason.Message);
        Assert.Contains("bounce", r.Reason.Message);
        Assert.Contains("'r'", master.Reason.Message);
    }

    [Fact]
    public void Each_policy_tells_what_to_change_in_its_own_words()
    {
        Assert.Contains("Excluded from realtime", V(Run(WithReverse, Strict), "r").Reason!.Message);
        Assert.Contains("Strict Realtime starts no preparation", V(Run(WithReverse, Strict), "r").Reason!.Message);
        Assert.Contains("bounded segments in the background", V(Run(WithReverse, Adaptive), "r").Reason!.Message);
        Assert.Contains("Exact Playback waits for its preparation", V(Run(WithReverse, Exact), "r").Reason!.Message);
        Assert.Contains("is excluded because its input 'r' is", V(Run(WithReverse, Strict), "master").Reason!.Message);
    }

    [Theory]
    [InlineData(Strict, BranchState.Excluded, false)]
    [InlineData(Adaptive, BranchState.NeedsAnalysis, true)]
    [InlineData(Exact, BranchState.NeedsAnalysis, false)]
    public void A_vocoder_with_a_voice_needs_its_analysis_until_it_is_cached(ExecutionPolicy policy, BranchState state, bool approximate)
    {
        // the real facts: the vocoder's twin is made from the scales the host measures, so it plays once that analysis exists
        BlockVerdict voc = V(Run(WithVocoder, policy), "voc");
        Assert.Equal((state, approximate, PulseReasonKind.Analysis), (voc.State, voc.Approximate, voc.Reason!.Kind));
        Assert.Equal(state, V(Run(WithVocoder, policy), "master").State);
        PulseEvaluation cached = Run(WithVocoder, policy, new StreamingBlockFacts(hasAnalysis: _ => true));
        Assert.All(cached.Blocks, v => Assert.Equal(BranchState.Live, v.State));
    }

    [Fact]
    public void A_vocoder_without_a_voice_says_what_the_engine_says()
    {
        string song = Head + "vocoder voc {\n  from piano.audio -> carrier\n}\nmaster master {\n  from voc.audio -> audio\n}\n";
        BlockVerdict voc = V(Run(song, Strict), "voc");
        Assert.Equal((BranchState.Excluded, PulseReasonKind.NoTwin), (voc.State, voc.Reason!.Kind));
        Assert.Contains("has no voice on its modulator", voc.Reason.Message);
        Assert.Equal(BranchState.Prepared, V(Run(song, Adaptive), "voc").State);
    }

    [Fact]
    public void Normalize_with_real_facts_follows_its_analysis_too()
    {
        Assert.Equal((BranchState.NeedsAnalysis, true), (V(Run(WithNormalize, Adaptive), "n").State, V(Run(WithNormalize, Adaptive), "n").Approximate));
        Assert.Equal(BranchState.Live, V(Run(WithNormalize, Strict, new StreamingBlockFacts(hasAnalysis: _ => true)), "master").State);
    }

    [Theory]
    [InlineData(Strict, BranchState.Excluded, PulseReasonKind.NoTake)]
    [InlineData(Adaptive, BranchState.Waiting, PulseReasonKind.NoTake)]
    [InlineData(Exact, BranchState.Waiting, PulseReasonKind.NoTake)]
    public void An_ai_block_without_a_take_is_excluded_or_waited_for(ExecutionPolicy policy, BranchState state, PulseReasonKind kind)
    {
        PulseEvaluation e = Run(WithAi, policy, new Facts());
        Assert.Equal((state, kind), (V(e, "ai").State, V(e, "ai").Reason!.Kind));
        Assert.Equal(state, V(e, "master").State);
        Assert.Contains("sample source", V(e, "ai").Reason!.Message);
        Assert.Equal(policy == Strict, V(e, "ai").Reason!.Message.Contains("never starts that work", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(Strict)]
    [InlineData(Adaptive)]
    [InlineData(Exact)]
    public void An_ai_block_with_an_existing_take_plays_as_a_sample_source(ExecutionPolicy policy)
    {
        PulseEvaluation e = Run(WithAi, policy, new Facts(null, "ai"));
        Assert.All(e.Blocks, v => Assert.Equal(BranchState.Live, v.State));
    }

    [Theory]
    [InlineData(Strict, BranchState.Live, BranchState.Live, BranchState.Live)]
    [InlineData(Adaptive, BranchState.Live, BranchState.Prepared, BranchState.Prepared)]
    [InlineData(Exact, BranchState.Live, BranchState.Waiting, BranchState.Waiting)]
    public void A_mixer_with_one_bad_branch_keeps_playing_in_strict_and_waits_for_it_otherwise(
        ExecutionPolicy policy, BranchState e, BranchState mix, BranchState master)
    {
        PulseEvaluation ev = Run(MixerOneBad, policy);
        Assert.Equal(e, V(ev, "e").State);
        Assert.Equal((mix, master), (V(ev, "mix").State, V(ev, "master").State));
        Assert.Equal(policy == Strict ? BranchState.Excluded : mix, V(ev, "r").State);
        if (policy != Strict) return;
        BlockVerdict m = V(ev, "mix");
        Assert.Equal(["audio2 <- r"], m.DroppedInputs);
        Assert.Equal(PulseReasonKind.InputsDropped, m.Reason!.Kind);
        Assert.Contains("plays without audio2 <- r", m.Reason.Message);
        Assert.Empty(V(ev, "master").DroppedInputs);
    }

    [Fact]
    public void A_mixer_whose_every_lane_is_excluded_is_excluded_and_a_key_is_never_dropped()
    {
        PulseEvaluation all = Run(MixerAllBad, Strict);
        Assert.Equal(BranchState.Excluded, V(all, "mix").State);
        Assert.Equal(["audio1 <- r1"], V(all, "mix").DroppedInputs);
        Assert.Equal(PulseReasonKind.InputExcluded, V(all, "mix").Reason!.Kind);

        PulseEvaluation key = Run(KeyedBad, Strict);
        Assert.Equal((BranchState.Excluded, PulseReasonKind.InputExcluded), (V(key, "c").State, V(key, "c").Reason!.Kind));
        Assert.Empty(V(key, "c").DroppedInputs);
    }

    [Theory]
    [InlineData(Strict, BranchState.Excluded, false)]
    [InlineData(Adaptive, BranchState.NeedsAnalysis, true)]
    [InlineData(Exact, BranchState.NeedsAnalysis, false)]
    public void An_analysis_is_excluded_marked_approximate_or_exact(ExecutionPolicy policy, BranchState state, bool approximate)
    {
        PulseEvaluation e = Run(WithNormalize, policy, new Facts(new() { ["n"] = None }));
        BlockVerdict n = V(e, "n");
        Assert.Equal((state, approximate, PulseReasonKind.Analysis), (n.State, n.Approximate, n.Reason!.Kind));
        Assert.Equal((state, approximate), (V(e, "master").State, V(e, "master").Approximate));
        Assert.Contains("analysis of its whole input", n.Reason.Message);
    }

    [Theory]
    [InlineData(Strict, BranchState.Excluded, false)]
    [InlineData(Adaptive, BranchState.Live, true)]
    [InlineData(Exact, BranchState.Waiting, false)]
    public void An_approximate_twin_is_excluded_marked_or_waited_for(ExecutionPolicy policy, BranchState state, bool approximate)
    {
        PulseEvaluation e = Run(WithPitch, policy, new Facts(new() { ["p"] = Approx }));
        BlockVerdict p = V(e, "p");
        Assert.Equal((state, approximate, PulseReasonKind.ApproximateTwin), (p.State, p.Approximate, p.Reason!.Kind));
        Assert.Equal(approximate, V(e, "master").Approximate);
        Assert.Equal(100, Run(WithPitch, Adaptive, new Facts(new() { ["p"] = Approx })).Of("p")!.LatencyFrames);
    }

    [Fact]
    public void A_block_whose_twin_is_null_for_its_values_says_which_values()
    {
        // the real facts: an automated enabled has no twin (StreamingEffects.Create gives null), a fixed one has
        PulseEvaluation strict = Run(Automated, Strict);
        Assert.Equal((BranchState.Excluded, PulseReasonKind.NoTwin), (V(strict, "e").State, V(strict, "e").Reason!.Kind));
        Assert.Contains("automated enabled", V(strict, "e").Reason!.Message);
        Assert.Equal(BranchState.Prepared, V(Run(Automated, Adaptive), "e").State);
        Assert.Equal(BranchState.Waiting, V(Run(Automated, Exact), "e").State);
        Assert.Equal(BranchState.Live, V(Run(PureLive, Strict), "e").State);
    }

    [Fact]
    public void Exact_blocks_never_get_an_approximation_under_adaptive_live()
    {
        Facts facts = new(new() { ["n"] = None, ["p"] = Approx });
        ExecutionPolicyScope scope = new() { ExactBlocks = new HashSet<string> { "n" } };
        PulseEvaluation e = Run(WithNormalize, Adaptive, facts, scope);
        Assert.Equal((ExecutionPolicy.ExactPlayback, BranchState.NeedsAnalysis, false), (V(e, "n").Policy, V(e, "n").State, V(e, "n").Approximate));
        Assert.Equal(ExecutionPolicy.AdaptiveLive, V(e, "v").Policy);
        Assert.False(V(e, "master").Approximate);

        PulseEvaluation without = Run(WithNormalize, Adaptive, facts);
        Assert.True(V(without, "n").Approximate);

        // under Strict Realtime the block stays strict (there is no approximation to refuse), and the default of the others does not change
        PulseEvaluation strict = Run(WithPitch, Strict, facts, new ExecutionPolicyScope { GlobalDefault = Strict, ExactBlocks = new HashSet<string> { "p" } });
        Assert.Equal(Strict, V(strict, "p").Policy);
        PulseEvaluation exactTwin = Run(WithPitch, Adaptive, facts, new ExecutionPolicyScope { ExactBlocks = new HashSet<string> { "p" } });
        Assert.Equal((BranchState.Waiting, false), (V(exactTwin, "p").State, V(exactTwin, "p").Approximate));
    }

    [Theory]
    [InlineData(Strict)]
    [InlineData(Adaptive)]
    [InlineData(Exact)]
    public void A_block_excluded_by_the_person_is_silent_under_every_policy_and_so_is_what_needs_it(ExecutionPolicy policy)
    {
        ExecutionPolicyScope scope = new() { GlobalDefault = policy, ExcludedBlocks = new HashSet<string> { "e" } };
        PulseEvaluation e = Run(PureLive, policy, null, scope);
        Assert.Equal((BranchState.Excluded, PulseReasonKind.UserExcluded), (V(e, "e").State, V(e, "e").Reason!.Kind));
        Assert.Contains("excluded from realtime by you", V(e, "e").Reason!.Message);
        Assert.Equal((BranchState.Excluded, PulseReasonKind.InputExcluded), (V(e, "master").State, V(e, "master").Reason!.Kind));
        Assert.Equal(BranchState.Live, V(e, "piano").State);
    }

    [Fact]
    public void A_mixer_lane_the_person_excluded_is_dropped_and_the_rest_plays()
    {
        ExecutionPolicyScope scope = new() { GlobalDefault = Exact, ExcludedBlocks = new HashSet<string> { "e" } };
        PulseEvaluation e = Run(MixerOneBad, Exact, null, scope);
        Assert.Equal(["audio1 <- e"], V(e, "mix").DroppedInputs);
        Assert.Equal(BranchState.Waiting, V(e, "mix").State);   // the other lane (reverse) is waited for
    }

    [Fact]
    public void A_block_without_a_contract_is_not_assumed_live()
    {
        AmpleDocument doc = Parse(PureLive);
        SpecData spec = EngineRig.Spec.WithReplaced(EngineRig.Spec.Templates["eq"] with { Pulse = null });
        BlockVerdict strict = ExecutionPolicyEvaluator.Evaluate(doc, spec, new ExecutionPolicyScope { GlobalDefault = Strict }, new Facts()).Of("e")!;
        Assert.Equal((BranchState.Excluded, PulseReasonKind.NoContract), (strict.State, strict.Reason!.Kind));
        BlockVerdict adaptive = ExecutionPolicyEvaluator.Evaluate(doc, spec, new ExecutionPolicyScope(), new Facts()).Of("e")!;
        Assert.Equal(BranchState.Waiting, adaptive.State);
    }

    [Fact]
    public void The_policies_keep_their_promises_on_every_song()
    {
        foreach (string song in AllSongs)
        {
            foreach (BlockVerdict v in Run(song, Strict, new Facts()).Blocks)
            {
                Assert.True(v.State is BranchState.Live or BranchState.Excluded, $"strict {v.Block} {v.State}");   // nothing is prepared, analysed or waited for
                Assert.False(v.Approximate);
            }

            foreach (BlockVerdict v in Run(song, Exact, new Facts()).Blocks) Assert.False(v.Approximate, $"exact {v.Block}");
            foreach (ExecutionPolicy p in new[] { Strict, Adaptive, Exact })
            {
                foreach (BlockVerdict v in Run(song, p).Blocks)
                {
                    if (v.State != BranchState.Live || v.Approximate) Assert.False(string.IsNullOrWhiteSpace(v.Reason?.Message), $"{p} {v.Block} has no reason");
                    Assert.True(v.State >= v.Own, "a branch is never better than its own block");
                }
            }
        }
    }

    [Fact]
    public void Two_projects_with_different_defaults_do_not_see_each_other()
    {
        AmpleDocument doc = Parse(WithReverse);
        ExecutionPolicyScope a = new() { GlobalDefault = Adaptive, ProjectDefault = Strict };
        ExecutionPolicyScope b = new() { GlobalDefault = Strict, ProjectDefault = Exact };
        Assert.Equal((Strict, Exact), (a.Effective, b.Effective));
        BranchState[] seen = new BranchState[400];
        Parallel.For(0, seen.Length, i =>
        {
            ExecutionPolicyScope scope = i % 2 == 0 ? a : b;
            seen[i] = ExecutionPolicyEvaluator.Evaluate(doc, EngineRig.Spec, scope, new StreamingBlockFacts()).Of("r")!.State;
        });
        for (int i = 0; i < seen.Length; i++) Assert.Equal(i % 2 == 0 ? BranchState.Excluded : BranchState.Waiting, seen[i]);

        // nothing was left behind: a third scope with nothing set is the Adaptive default, and the inputs were not changed
        Assert.Equal(BranchState.Prepared, ExecutionPolicyEvaluator.Evaluate(doc, EngineRig.Spec, new ExecutionPolicyScope(), new StreamingBlockFacts()).Of("r")!.State);
        Assert.Equal(Strict, a.Effective);
        Assert.Equal(Exact, new ExecutionPolicyScope { GlobalDefault = Strict, ProjectDefault = Exact }.PolicyFor("any"));
    }
}
