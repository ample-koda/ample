using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ample.Testing;

/// <summary>
/// Writes one performance record (plan/pulse/performance-ledger.md, section 7) as a JSON line to the file named by
/// <c>AMPLE_BENCH_OUT</c>. Does nothing when the variable is not set. The format is read by <c>tools/pulse-ledger.mjs</c>.
/// </summary>
public static class BenchLedger
{
    /// <summary>The environment variable that names the ledger file.</summary>
    public const string OutVariable = "AMPLE_BENCH_OUT";

    private static readonly Lazy<(string Commit, bool Dirty)> Git = new(ReadGit);
    private static readonly Lazy<string> Machine = new(ComputeMachine);

    /// <summary>True when a ledger file is named, so a benchmark can skip building a record.</summary>
    public static bool Enabled => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(OutVariable));

    /// <summary>Starts a record with the environment fields that can be known cheaply.</summary>
    /// <param name="series">The method version, for example <c>pulse-v1</c>.</param>
    /// <param name="scenario">The scenario id, for example <c>B1-realtime-daw</c>.</param>
    /// <param name="kind">baseline, before, after, milestone or correction.</param>
    /// <param name="cache">cold, warm, persisted or partial.</param>
    /// <param name="test">The test name.</param>
    /// <param name="testAssembly">The assembly that holds the test; its Release/Debug build is recorded.</param>
    public static Record Create(string series, string scenario, string kind, string cache, string test, Assembly? testAssembly = null)
    {
        var (commit, dirty) = Git.Value;
        var debug = testAssembly?.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled ?? false;
        var r = new Record
        {
            Id = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)
                + "-" + scenario.ToLowerInvariant() + "-" + cache + "-" + Guid.NewGuid().ToString("N")[..6],
            Series = series,
            Scenario = scenario,
            Kind = kind,
            Commit = commit,
            Dirty = dirty,
            Cache = cache,
            Test = test,
        };
        r.Env["machine"] = Machine.Value;
        r.Env["os"] = RuntimeInformation.OSDescription;
        r.Env["runtime"] = new JsonObject
        {
            ["dotnet"] = RuntimeInformation.FrameworkDescription,
            ["config"] = debug ? "Debug" : "Release",
            ["serverGc"] = System.Runtime.GCSettings.IsServerGC,
        };
        return r;
    }

    /// <summary>Appends the record as one line to the ledger file; does nothing when <c>AMPLE_BENCH_OUT</c> is not set.</summary>
    public static void Append(Record record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (Environment.GetEnvironmentVariable(OutVariable) is not { Length: > 0 } path) return;
        var line = record.ToJson().ToJsonString(new JsonSerializerOptions { WriteIndented = false });
        lock (Git) File.AppendAllText(path, line + "\n", new UTF8Encoding(false));
    }

    private static (string, bool) ReadGit()
    {
        var commit = Run("rev-parse HEAD").Trim();
        var dirty = Run("status --porcelain").Trim().Length > 0;
        return (commit.Length == 0 ? "unknown" : commit, dirty);
    }

    private static string Run(string args)
    {
        try
        {
            var psi = new ProcessStartInfo("git", args) { RedirectStandardOutput = true, RedirectStandardError = true };
            using var p = Process.Start(psi);
            if (p is null) return "";
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit(10_000);
            return p.ExitCode == 0 ? text : "";
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return "";
        }
    }

    private static string ComputeMachine()
    {
        var cpu = ReadCpuDescription();
        var ram = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        var text = cpu + "|" + Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture) + "|"
            + ram.ToString(CultureInfo.InvariantCulture);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant()[..16];
    }

    private static string ReadCpuDescription()
    {
        try
        {
            if (File.Exists("/proc/cpuinfo"))
            {
                foreach (var l in File.ReadLines("/proc/cpuinfo"))
                {
                    if (l.StartsWith("model name", StringComparison.Ordinal)) return l[(l.IndexOf(':') + 1)..].Trim();
                }
            }
        }
        catch (IOException)
        {
            // fall through to the architecture
        }
        return Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER") ?? RuntimeInformation.ProcessArchitecture.ToString();
    }

    /// <summary>One ledger record under construction.</summary>
    public sealed class Record
    {
        /// <summary>Unique, sortable id.</summary>
        public string Id { get; set; } = "";

        /// <summary>The method version.</summary>
        public string Series { get; set; } = "";

        /// <summary>The scenario id.</summary>
        public string Scenario { get; set; } = "";

        /// <summary>baseline, before, after, milestone or correction.</summary>
        public string Kind { get; set; } = "";

        /// <summary>The id of a record this one corrects.</summary>
        public string? Corrects { get; set; }

        /// <summary>The pull request number, when there is one.</summary>
        public string? Pr { get; set; }

        /// <summary>The commit that was built.</summary>
        public string Commit { get; set; } = "";

        /// <summary>True when the working tree had changes.</summary>
        public bool Dirty { get; set; }

        /// <summary>The cache state of the run.</summary>
        public string Cache { get; set; } = "";

        /// <summary>The test name.</summary>
        public string Test { get; set; } = "";

        /// <summary>Procedure version.</summary>
        public int Version { get; set; } = 1;

        /// <summary>Repetition number of this run.</summary>
        public int Repetition { get; set; } = 1;

        /// <summary>Free text; never a private path or name.</summary>
        public string? Notes { get; set; }

        /// <summary>The environment fingerprint; add audio, song, pulse and load entries here.</summary>
        public JsonObject Env { get; } = new();

        /// <summary>The Pulse settings of the run (policy, latency, ring depths, workers); runs with other settings are not comparable.</summary>
        public JsonObject Settings { get; } = new();

        /// <summary>The metrics by id.</summary>
        public JsonObject Metrics { get; } = new();

        /// <summary>The correctness block of the same run.</summary>
        public JsonObject Correctness { get; } = new();

        /// <summary>Adds a single-sample metric.</summary>
        /// <param name="id">The metric id.</param>
        /// <param name="unit">The unit; it is stored with the value and a comparison with another unit is refused.</param>
        /// <param name="value">The value.</param>
        /// <param name="kind">Where the number comes from, for example process, component, allocated or estimated; stored as a note of the metric. Null for none.</param>
        public Record Value(string id, string unit, double value, string? kind = null)
        {
            JsonObject metric = new() { ["unit"] = unit, ["n"] = 1, ["value"] = value };
            if (kind is not null) metric["kind"] = kind;
            Metrics[id] = metric;
            return this;
        }

        /// <summary>Adds a metric from samples: n, p50, min, max, mad, p95 / p99 only when n allows them, and the raw samples (for pooling).</summary>
        public Record Samples(string id, string unit, IReadOnlyList<double> samples)
        {
            if (samples.Count == 0) return this;
            var s = samples.OrderBy(x => x).ToArray();
            double Q(double q) => s[Math.Clamp((int)Math.Ceiling(q * s.Length) - 1, 0, s.Length - 1)];
            var p50 = Q(0.5);
            var mad = Median(s.Select(x => Math.Abs(x - p50)).OrderBy(x => x).ToArray());
            var m = new JsonObject { ["unit"] = unit, ["n"] = s.Length, ["p50"] = p50 };
            if (s.Length >= 20) m["p95"] = Q(0.95);
            if (s.Length >= 100) m["p99"] = Q(0.99);
            m["samples"] = new JsonArray(samples.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
            m["min"] = s[0];
            m["max"] = s[^1];
            m["mad"] = mad;
            Metrics[id] = m;
            return this;
        }

        /// <summary>Builds the JSON object of the record.</summary>
        public JsonObject ToJson()
        {
            var env = (JsonObject)Env.DeepClone();
            env["cache"] = Cache;
            var o = new JsonObject
            {
                ["id"] = Id,
                ["series"] = Series,
                ["scenario"] = Scenario,
                ["kind"] = Kind,
                ["corrects"] = Corrects,
                ["pr"] = Pr,
                ["commit"] = Commit,
                ["dirty"] = Dirty,
                ["env"] = env,
                ["settings"] = Settings.DeepClone(),   // always an object: missing settings make a record not comparable
                ["procedure"] = new JsonObject { ["test"] = Test, ["version"] = Version, ["repetition"] = Repetition },
                ["metrics"] = Metrics.DeepClone(),
                ["correctness"] = Correctness.DeepClone(),
                ["notes"] = Notes,
            };
            return o;
        }

        private static double Median(double[] sorted) =>
            sorted.Length % 2 == 1 ? sorted[sorted.Length / 2] : (sorted[(sorted.Length / 2) - 1] + sorted[sorted.Length / 2]) / 2;
    }
}
