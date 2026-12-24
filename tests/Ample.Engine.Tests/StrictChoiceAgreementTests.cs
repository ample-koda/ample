using System.Text;
using Ample.Audio.Engine;
using Ample.Core.Tests.Instruments;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The words of every choice parameter of a template that checks its words (<c>strictChoices</c>), in the forms a song may write them (as listed, in another case, as a number,
/// nonsense), against the check and the build renderer: the check may be stricter than the build (a typing error is an error), but it must never accept a word the build refuses,
/// and a word it only warns about (AMP2108) must sound exactly like the word its fix writes. A new strict template without an adapter here fails
/// <see cref="Every_strict_template_has_an_adapter"/>.
/// </summary>
[Trait("Category", "Effects")]
public sealed class StrictChoiceAgreementTests : IDisposable
{
    private const int Rate = 22050;
    private static readonly string[] Notes = ["{\"notes\":[{\"bar\":1,\"beat\":0,\"beats\":1,\"pitch\":72,\"velocity\":100},{\"bar\":1,\"beat\":1,\"beats\":1,\"pitch\":69,\"velocity\":100}]}"];
    // galactic, basskit, orbitkick and tape have no choice but enabled (not tested): it only needs to be listed
    private static readonly string[] Adapters =
        ["ringmod", "miauw", "gm", "mda-piano", "mda-epiano", "mda-dx10", "galactic", "mda-leslie", "mda-loudness", "mda-subsynth",
         "basskit", "orbitkick", "macro", "modal", "physical", "tape", "marbles", "opl"];
    private readonly string folder = Directory.CreateTempSubdirectory("ample-strict-").FullName;

    public StrictChoiceAgreementTests() => File.WriteAllBytes(Path.Combine(folder, "tiny.sf2"), Sf2Fixture.Tiny());

    public void Dispose() => Directory.Delete(folder, true);

    private static IEnumerable<TemplateSpec> Strict() => EngineRig.Spec.Templates.Values.Where(t => t.StrictChoices).OrderBy(t => t.Id, StringComparer.Ordinal);

    [Fact]
    public void Every_strict_template_has_an_adapter()
    {
        // fade has its own tests (FadeLineTests: the words and the one-setting line)
        // midi, midi-render, guitar, drum-voice and tracker read their words inside a render that needs a MIDI file, a sequence or a module;
        // their words are tested by the check tests of their own
        string[] missing = [.. Strict().Select(t => t.Id).Except(Adapters).Except(["midi", "midi-render", "guitar", "drum-voice", "fade", "midi-clip", "tracker"])];
        Assert.Empty(missing);
    }

    public static TheoryData<string, string, string> Words()
    {
        TheoryData<string, string, string> data = [];
        foreach (TemplateSpec t in Strict().Where(t => Adapters.Contains(t.Id)))
        {
            foreach (TemplateParameterSpec p in t.ParameterSpecs.Values.Where(p => p.Kind == "choice" && p.Options is { Count: > 0 } && p.Name != "enabled"))
            {
                HashSet<string> forms = new(StringComparer.Ordinal);
                foreach (string option in p.Options!)
                {
                    forms.Add(option);
                    forms.Add(option.ToLowerInvariant());
                    forms.Add(option.ToUpperInvariant());
                }

                foreach (string other in new[] { "0", "1", "2", "3", "4", "5", "-1", "zzz" }) forms.Add(other);
                foreach (string legacy in p.LegacyWords.Keys) forms.Add(legacy);
                foreach (string word in forms.Order(StringComparer.Ordinal)) data.Add(t.Id, p.Name, word);
            }
        }

        return data;
    }

    private static IReadOnlyList<Diagnostic> Check(string type, string parameter, string word) => Parser.Parse(
        "composition \"x\" { ample 2  tempo 100  master-seed 1 }\n\n" + type + " b {\n  " + parameter + " " + word + "\n}\n", EngineRig.Spec).Diagnostics;

    // the render of the block with the word: the bytes, or null when the build refuses it
    private async Task<byte[]?> RenderAsync(string type, string parameter, string word)
    {
        BlockNode block = new() { Type = type, Name = "b" };
        Dictionary<string, byte[]> inputs = [];
        if (type == "gm")
        {
            block.Parameters.Add(new Parameter("file", "tiny.sf2", 0));
            block.Parameters.Add(new Parameter("bank", "0", 1));
            block.Parameters.Add(new Parameter("program", "5", 2));
            inputs["notes"] = Encoding.UTF8.GetBytes(Notes[0]);
        }
        else if (type is "miauw" or "mda-piano" or "mda-epiano" or "mda-dx10" or "macro" or "modal" or "physical" or "marbles" or "opl")
        {
            inputs["notes"] = Encoding.UTF8.GetBytes(Notes[0]);
        }
        else
        {
            inputs["in"] = Wav.Encode([.. Enumerable.Range(0, Rate).Select(i => (short)(8000 * Math.Sin(i * 0.05)))], Rate);
        }

        block.Parameters.Add(new Parameter(parameter, word, 3));
        IBlockRenderer renderer = BuiltInRenderers.All.Single(r => r.BlockType == type);
        RenderRequest request = new(block, EngineRig.Spec.Templates[type], Rate, Rate * 2, 1, 1, new HashSet<int> { 1 }, inputs, 7, folder);
        try
        {
            IReadOnlyList<RenderOutput> outputs = await renderer.RenderAsync(request, CancellationToken.None);
            return outputs[0].Data;
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return null;
        }
    }

    [Theory]
    [MemberData(nameof(Words))]
    [Trait("Speed", "Slow")]
    public async Task The_check_never_accepts_a_word_the_build_refuses_and_a_warned_word_sounds_like_its_fix(string type, string parameter, string word)
    {
        IReadOnlyList<Diagnostic> found = Check(type, parameter, word);
        bool rejected = found.Any(d => d.Code == "AMP2104");
        Diagnostic? warned = found.FirstOrDefault(d => d.Code == "AMP2108");
        byte[]? built = await RenderAsync(type, parameter, word);
        TemplateParameterSpec spec = EngineRig.Spec.Templates[type].ParameterSpecs[parameter];

        if (!rejected && warned is null)
        {
            Assert.True(built is not null, $"the check accepts {type} {parameter} {word} and the build refuses it");
            Assert.Contains(word, spec.Options!);   // an accepted word is one of the listed words
        }
        else if (warned is not null)
        {
            Assert.True(built is not null, $"the check only warns about {type} {parameter} {word} and the build refuses it");
            string canonical = spec.LegacyWords[word];
            byte[]? fixedBytes = await RenderAsync(type, parameter, canonical);
            Assert.True(fixedBytes is not null && built!.AsSpan().SequenceEqual(fixedBytes), $"{type} {parameter} {word} does not sound like {canonical}");
        }
    }
}
