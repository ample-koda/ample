using System.Text;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;

namespace Ample.Audio.Tests;

/// <summary>The WAV files a synth 2.0 reads: the table of spec-tests/synth-files/cases.json, which web/lib/test/voice-files.test.mjs reads too.</summary>
public sealed class SynthFileTests
{
    private static JsonElement Cases()
    {
        for (DirectoryInfo? up = new(AppContext.BaseDirectory); up is not null; up = up.Parent)
        {
            string file = Path.Combine(up.FullName, "spec-tests", "synth-files", "cases.json");
            if (File.Exists(file)) return JsonDocument.Parse(File.ReadAllText(file)).RootElement.GetProperty("cases").Clone();
        }

        throw new DirectoryNotFoundException("spec-tests/synth-files/cases.json not found");
    }

    private static int Int(JsonElement c, string name, int fallback) => c.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : fallback;

    private static bool Flag(JsonElement c, string name) => c.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.True;

    private static byte[] Build(JsonElement c)
    {
        List<byte> body = [.. Encoding.ASCII.GetBytes("WAVE")];
        void U16(List<byte> to, int v) { to.Add((byte)(v & 255)); to.Add((byte)((v >> 8) & 255)); }
        void U32(List<byte> to, long v) { for (int i = 0; i < 4; i++) to.Add((byte)((v >> (8 * i)) & 255)); }
        if (!Flag(c, "noFmt"))
        {
            body.AddRange(Encoding.ASCII.GetBytes("fmt "));
            U32(body, 16);
            U16(body, Int(c, "format", 1));
            U16(body, Int(c, "channels", 1));
            U32(body, 44100);
            U32(body, 88200);
            U16(body, 2);
            U16(body, Int(c, "bits", 16));
        }

        int list = Int(c, "list", 0);
        if (list > 0)
        {
            body.AddRange(Encoding.ASCII.GetBytes("LIST"));
            U32(body, list);
            body.AddRange(Enumerable.Repeat((byte)7, list + (list & 1)));
        }

        List<byte> data = [];
        foreach (JsonElement s in c.GetProperty("samples").EnumerateArray()) U16(data, s.GetInt32() & 0xffff);
        if (!Flag(c, "noData"))
        {
            body.AddRange(Encoding.ASCII.GetBytes("data"));
            U32(body, c.TryGetProperty("claim", out JsonElement claim) && claim.ValueKind == JsonValueKind.Number ? claim.GetInt64() : data.Count);
            body.AddRange(data);
        }

        List<byte> file = [.. Encoding.ASCII.GetBytes(c.TryGetProperty("riff", out JsonElement riff) ? riff.GetString()! : "RIFF")];
        U32(file, body.Count);
        file.AddRange(body);
        return [.. file];
    }

    [Fact]
    public void Every_case_of_the_table_is_read_or_refused_as_the_twin_does()
    {
        foreach (JsonElement c in Cases().EnumerateArray())
        {
            string name = c.GetProperty("name").GetString()!;
            byte[] bytes = Build(c);
            if (c.TryGetProperty("refused", out JsonElement refused) && refused.ValueKind == JsonValueKind.String)
            {
                AmpleException ex = Assert.Throws<AmpleException>(() => SynthRenderer.DecodeFile(bytes, "fx", "f.wav"));
                Assert.Equal("AMP5351", ex.DiagnosticCode);
                Assert.StartsWith("fx: the file f.wav", ex.Message);
                Assert.Contains(refused.GetString()!, ex.Message);
            }
            else
            {
                double[] want = [.. c.GetProperty("expect").EnumerateArray().Select(e => e.GetInt32() / 32768.0)];
                Assert.True(want.SequenceEqual(SynthRenderer.DecodeFile(bytes, "fx", "f.wav")), name);
            }
        }
    }

    [Fact]
    public void A_file_over_the_cap_is_refused_before_it_is_decoded()
    {
        byte[] big = new byte[(64 * 1024 * 1024) + 1];
        AmpleException ex = Assert.Throws<AmpleException>(() => SynthRenderer.DecodeFile(big, "fx", "big.wav"));
        Assert.Contains("larger than 64 MiB", ex.Message);
    }
}
