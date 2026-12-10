using System.Globalization;
using System.Text.Json;
using Ample.Audio.Engine.Sfz;
using Ample.Audio.Voice;

namespace Ample.Audio.Tests;

/// <summary>The sound of an SFZ region on the sampler 2.0 (ID11): the table of spec-tests/sfz-voice/cases.json, which web/lib/test/sfz-voice.test.mjs reads too.</summary>
public sealed class SfzVoiceTests
{
    private static JsonElement Cases()
    {
        for (DirectoryInfo? up = new(AppContext.BaseDirectory); up is not null; up = up.Parent)
        {
            string file = Path.Combine(up.FullName, "spec-tests", "sfz-voice", "cases.json");
            if (File.Exists(file)) return JsonDocument.Parse(File.ReadAllText(file)).RootElement.GetProperty("cases").Clone();
        }

        throw new DirectoryNotFoundException("spec-tests/sfz-voice/cases.json not found");
    }

    private static readonly int[] TablePoints = [0, 64, 127];

    private static string Plain(double v) => double.Parse(v.ToString("G6", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture).ToString("G12", CultureInfo.InvariantCulture);

    private static Dictionary<string, object> Flat(SfzVoice v)
    {
        Dictionary<string, object> o = new() { ["filters"] = v.Voice?.Filters.Count ?? 0, ["mods"] = v.Voice?.Mods.Count ?? 0 };
        if (v.Voice?.Filters.Count > 0)
        {
            FilterDef f = v.Voice.Filters[0];
            FilterSpec s = f.Spec;
            o["filter.env"] = f.Env;
            o["filter.type"] = s.Type;
            o["filter.model"] = s.Model;
            o["filter.slope"] = s.Slope;
            o["filter.cutoff"] = s.Cutoff;
            o["filter.resonance"] = s.Resonance;
            o["filter.drive"] = s.Drive;
            o["filter.gainDb"] = s.GainDb;
            o["filter.keyTracking"] = s.KeyTracking;
            o["filter.velocity"] = s.Velocity;
            o["filter.envelopeAmount"] = s.EnvelopeAmount;
        }

        for (int k = 1; k < (v.Voice?.Filters.Count ?? 0); k++)
        {
            FilterSpec more = v.Voice!.Filters[k].Spec;
            o[$"filter{k + 1}.type"] = more.Type;
            o[$"filter{k + 1}.slope"] = more.Slope;
            o[$"filter{k + 1}.cutoff"] = more.Cutoff;
            o[$"filter{k + 1}.resonance"] = more.Resonance;
            o[$"filter{k + 1}.gainDb"] = more.GainDb;
        }

        void Env(string prefix, EnvelopeSpec e)
        {
            o[prefix + "delay"] = e.Delay;
            o[prefix + "attack"] = e.Attack;
            o[prefix + "hold"] = e.Hold;
            o[prefix + "decay"] = e.Decay;
            o[prefix + "sustain"] = e.Sustain;
            o[prefix + "release"] = e.Release;
            o[prefix + "decayCurve"] = e.DecayCurve;
        }

        if (v.Amp is { } amp) Env("amp.", amp);
        for (int i = 0; i < 8; i++)
        {
            if (v.Voice?.Envs[i]?.Adsr is { } e) Env($"env{i + 1}.", e);
            if (v.Voice?.Envs[i]?.Multi is { } multi)
            {
                o[$"env{i + 1}.points"] = multi.Points.Count;
                o[$"env{i + 1}.sustain"] = multi.SustainPoint;
                o[$"env{i + 1}.loop"] = $"{multi.LoopStart}:{multi.LoopEnd}";
                o[$"env{i + 1}.loopCount"] = multi.LoopCount;
                o[$"env{i + 1}.bipolar"] = v.Voice.Envs[i]!.Bipolar ? "bipolar" : "unipolar";
                for (int j = 0; j < multi.Points.Count; j++) o[$"env{i + 1}.point{j}"] = FormattableString.Invariant($"{multi.Points[j].Ms:G12}:{multi.Points[j].Level:G12}");
            }

            if (v.Voice?.Lfos[i] is { } l)
            {
                o[$"lfo{i + 1}.rateHz"] = l.RateHz;
                o[$"lfo{i + 1}.shape"] = l.Shape;
                o[$"lfo{i + 1}.delayMs"] = l.DelayMs;
                o[$"lfo{i + 1}.fadeInMs"] = l.FadeInMs;
                o[$"lfo{i + 1}.width"] = l.Width;
                o[$"lfo{i + 1}.phase"] = l.Phase;
            }
        }

        int m = 0;
        foreach (ModSlot slot in v.Voice?.Mods ?? [])
        {
            List<string> extra = [];
            if (slot.Via.Length > 0) extra.Add($"via={slot.Via}");
            if (slot.SmoothMs != 0) extra.Add(FormattableString.Invariant($"smooth={slot.SmoothMs}"));
            if (slot.StepCc != 0) extra.Add(FormattableString.Invariant($"step={slot.StepCc}"));
            if (slot.Table is { } points) extra.Add("table=" + string.Join(',', TablePoints.Select(k => Plain(points[k]))));
            o[$"mod{m++}"] = $"{slot.Source}>{slot.Destination}:{slot.Amount.ToString("G12", CultureInfo.InvariantCulture)}{(extra.Count > 0 ? " " + string.Join(' ', extra) : string.Empty)}";
        }

        o["moves"] = (double)(v.EnvMoves?.Count ?? 0);
        int mv = 0;
        foreach (EnvMove move in v.EnvMoves ?? [])
        {
            string step = move.Source.StepCc != 0 ? FormattableString.Invariant($" step={move.Source.StepCc}") : string.Empty;
            string moveTable = move.Source.Table is { } t ? " table=" + string.Join(',', TablePoints.Select(k => Plain(t[k]))) : string.Empty;
            o[$"move{mv++}"] = $"{move.Slot}.{move.Field}<{move.Source.Source}:{move.Source.Amount.ToString("G12", CultureInfo.InvariantCulture)}{step}{moveTable}";
        }

        foreach ((int n, double value) in v.Voice?.CcDefaults ?? new Dictionary<int, double>()) o[$"cc.default.{n}"] = value;

        if (v.VelGain is { } table)
        {
            for (int i = 0; i < table.Length; i++) o[$"velGain.{i}"] = table[i];
        }

        return o;
    }

    [Fact]
    public void Every_case_of_the_table_gives_the_voice_the_twin_gives()
    {
        foreach (JsonElement c in Cases().EnumerateArray())
        {
            string name = c.GetProperty("name").GetString()!;
            Dictionary<string, string> opcodes = [];
            foreach (JsonProperty p in c.GetProperty("opcodes").EnumerateObject()) opcodes[p.Name] = p.Value.ToString();
            int[]? curve = SfzReader.VelCurveOf(opcodes);
            List<string> warnings = [];
            IReadOnlyDictionary<int, double[]>? curves = c.TryGetProperty("curveText", out JsonElement curveText)
                ? SfzDocument.Parse(curveText.GetString() + " <region> sample=a.wav", _ => string.Empty)[0].Curves : null;
            SfzVoice? voice = SfzVoice.Of(opcodes, curve, warnings, curves);
            if (c.TryGetProperty("warnings", out JsonElement expected)) Assert.True(expected.GetInt32() == warnings.Count, $"{name}: {string.Join(" | ", warnings)}");
            if (c.GetProperty("expect").ValueKind == JsonValueKind.Null)
            {
                Assert.True(voice is null || (voice.Voice is null && voice.Amp is null), name);
                continue;
            }

            Assert.NotNull(voice);
            Dictionary<string, object> got = Flat(voice);
            foreach (JsonProperty want in c.GetProperty("expect").EnumerateObject())
            {
                Assert.True(got.ContainsKey(want.Name), $"{name}: {want.Name} is missing");
                if (want.Value.ValueKind == JsonValueKind.Number) Assert.Equal(want.Value.GetDouble(), Convert.ToDouble(got[want.Name], CultureInfo.InvariantCulture), 9);
                else Assert.Equal(want.Value.GetString(), got[want.Name].ToString());
            }
        }
    }
}
