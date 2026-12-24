using Ample.Audio.Engine;
using Ample.Audio.Voice;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The allocation budget of the synth 2.0 with many voices (the voice-engine buffer review, follow-up of #1708): a render allocates its output and little
/// more, however many notes sound. Before the follow-up every voice (a chain of legato notes) made its own frame-sized buffers: the matrix offsets, the pitch,
/// the level, the oscillator outputs, the lanes, and for an FM operator of quality high six buffers at four times the rate.
/// </summary>
[Collection("Allocation budgets (one thread measures at a time)")]
public sealed class SynthAllocationTests
{
    private const int Rate = 44100;
    private const long Slack = 1024 * 1024;   // per voice: the matrix, the filter banks, the specs and lists of the voice; and the JIT

    private static SynthPatch Patch(string text)
    {
        List<SectionProblem> problems = [];
        List<SectionNode> sections = [];
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string trimmed = lines[i].TrimStart();
            if (Sections.StartOf(trimmed) is null) continue;
            (SectionNode node, int end) = Sections.Read(lines, i, lines[i].Length - trimmed.Length, problems);
            sections.Add(node);
            i = end;
        }

        Assert.Empty(problems);
        return SynthPatchReader.Read("synth", sections, EngineRig.Spec.Templates["synth"].Sections, Rate, 0, out _, SampleMath.Legacy, true);
    }

    // the pool is shared with tests that run at the same time and trims itself at a GC, so the least of several runs is what the code needs
    private static long Allocated(Action run, int attempts = 8)
    {
        run();
        long least = long.MaxValue;
        for (int attempt = 0; attempt < attempts && least > 0; attempt++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            run();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        return least;
    }

    // 16 notes of a second each, a quarter of a second apart: 16 voices, up to 5 at once
    private static readonly SynthNoteIn[] Chord = [.. Enumerable.Range(0, 16).Select(k => new SynthNoteIn(k * Rate / 4, Rate, 48 + k, 100))];

    [Theory]
    [InlineData("subtractive", "voice { voices 16 }\nosc 1 { wave saw  unison { voices 7  detune 20 } }\nosc 2 { wave square  octave -1 }\n"
        + "filter 1 { type lowpass  cutoff 1200 Hz }\nlfo 1 { rate 3 Hz }\nmod 1 { from lfo1  to filter1.cutoff  amount 30 % }\n"
        + "mod 2 { from lfo1  to osc1.pitch  amount 2 % }")]
    [InlineData("fm high", "voice { voices 16 }\nop 1 { output 100 %  quality high }\nop 2 { output 0 % }\nlfo 1 { rate 3 Hz }\n"
        + "mod 1 { from lfo1  to op1.level  amount 20 % }")]
    [Trait("Speed", "Slow")]
    public void Many_voices_allocate_the_output_and_little_more(string name, string text)
    {
        SynthPatch patch = Patch(text);
        int frames = 6 * Rate;
        long used = Allocated(() => SynthEngine.Render(patch, Chord, frames, Rate, 7));
        long output = 2L * frames * sizeof(double);
        Assert.True(used < output + Slack, $"{name}: 16 voices allocated {used / 1024} KB for 6 s (the output is {output / 1024} KB)");
    }
}
