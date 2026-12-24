using System.Text.Json;
using System.Text.Json.Serialization;
using Ample.Audio.IO;
using Ample.Engine.Library;
using Ample.Storage.Projects;

namespace Ample.Cli;

/// <summary>
/// <c>ample doctor --env --assistant --json</c>: what the environment check and the assistant check found, as JSON, for the setup wizard. Every finding that
/// has a fix AMPLE can do for the person carries it: <c>pack</c> (ample fetches and checks it itself, no administrator rights) or <c>winget</c>
/// (a package for the current user; <c>admin</c> says whether it needs administrator permission).
/// </summary>
internal static class DoctorJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>One finding.</summary>
    internal sealed record Item(string Level, string Name, string Detail, string Hint, Fix? Fix);

    /// <summary>A fix the setup wizard can run.</summary>
    internal sealed record Fix(string Kind, string Id, string Title, int SizeMb, bool Admin, string? Scope = null, bool? Preselect = null);

    /// <summary>The version of this AMPLE (without the build metadata), as the packs are named after it.</summary>
    internal static string ProgramVersion() =>
        (typeof(DoctorJson).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "0").Split('+')[0];

    /// <summary>
    /// The finding for koda-browser: missing (download), installed by an older AMPLE (update, ticked for the person: <c>Preselect</c>) or current (nothing to do). The optional
    /// Audiveris is never ticked for the person.
    /// </summary>
    internal static Item BrowserItem(string home, string current)
    {
        (string level, string text, string hint, bool update) = AssistantCheck.BrowserStatus(home, current);
        if (level == "ok") return new Item(Level(level), "assistant browser (koda-browser)", text, hint, null);
        string title = update ? "Update koda-browser (the browser driver and Chromium, a few hundred MB)" : "Download koda-browser (the browser driver and Chromium, a few hundred MB)";
        return new Item(Level(level), "assistant browser (koda-browser)", text, hint, new Fix("pack", "koda-browser", title, 400, false, null, update ? true : null));
    }

    /// <summary>Builds the findings as JSON.</summary>
    internal static string Build(string project, bool environment, bool assistant, bool packs = false)
    {
        List<Item> items = [];
        if (assistant)
        {
            (string level, string text, string fix) = AssistantCheck.Run();
            items.Add(new Item(Level(level), "assistant (Codex)", text, fix, null));
            items.Add(BrowserItem(AmpleHome.DefaultPath(), ProgramVersion()));
        }

        if (environment)
        {
            InstallEnvironment install = InstallEnvironmentDetector.Detect();
            foreach (EnvironmentFinding c in EnvironmentCheck.Run(AppContext.BaseDirectory, project, install))
            {
                bool optional = c.NoFix || c.Name.StartsWith("Audiveris", StringComparison.Ordinal) || c.Name.StartsWith("MuseScore", StringComparison.Ordinal);
                string level = c.Ok ? "ok" : optional ? "note" : "missing";
                items.Add(new Item(level, c.Name, c.Detail, c.Hint.Split('\n')[0], c.Ok || c.NoFix ? null : FixFor(c.Name, install)));
            }
        }

        if (packs) items.AddRange(SamplePackItems(AmpleHome.DefaultPath(), SamplePacks.Catalog));
        return JsonSerializer.Serialize(items, Options);
    }

    /// <summary>One finding per sample pack: an installed one is shown (ok) with a way to remove it, a missing one (a note, never a problem) with a way to download it.</summary>
    internal static List<Item> SamplePackItems(string home, IReadOnlyList<SamplePack> catalog)
    {
        List<Item> items = [];
        foreach (SamplePack p in catalog)
        {
            int mb = (int)Math.Max(1, Math.Round(p.Bytes / 1024.0 / 1024.0));
            string credit = p.Tier == "licensed" ? "; asks for a credit, the pack carries it" : string.Empty;
            if (SamplePacks.IsInstalled(home, p))
            {
                int onDisk = (int)Math.Max(1, Math.Round(SamplePacks.SizeOnDisk(home, p) / 1024.0 / 1024.0));
                items.Add(new Item("ok", "sound pack: " + p.Title, $"installed ({onDisk} MB on disk)", string.Empty, new Fix("pack-remove", p.Id, $"Remove {p.Title} from this computer ({onDisk} MB)", 0, false)));
            }
            else
            {
                string download = $"Download {p.Title} (about {mb} MB, {p.LicenseLabel}{credit})";
                items.Add(new Item("note", "sound pack: " + p.Title, $"not installed. {p.Description}", string.Empty, new Fix("pack", p.Id, download, mb, false)));
            }
        }

        return items;
    }

    private static string Level(string level) => level is "ok" or "note" ? level : "missing";

    private static Fix? FixFor(string name, InstallEnvironment install)
    {
        if (name.StartsWith("General MIDI sound font", StringComparison.Ordinal)) return new Fix("pack", "soundfont", "Download the General MIDI SoundFont (about 205 MB, checked against a fixed SHA-256)", 205, false);
        if (name.StartsWith("Audiveris", StringComparison.Ordinal) && Ample.Cli.AudiverisInstall.AssetFor(out _) is not null) return new Fix("pack", "audiveris", "Install Audiveris, the reader of sheet music (about 80 MB, optional; for importing a PDF of a score)", 80, false);
        if (install != InstallEnvironment.Windows) return null;
        if (name.StartsWith("ffmpeg", StringComparison.Ordinal)) return new Fix("winget", "Gyan.FFmpeg", "Install FFmpeg for your user with winget (mp3 export)", 100, false, "user");
        if (name.StartsWith("python", StringComparison.Ordinal)) return new Fix("winget", "Python.Python.3.12", "Install Python 3.12 for your user with winget (the voice worker)", 100, false, "user");
        return null;
    }
}
