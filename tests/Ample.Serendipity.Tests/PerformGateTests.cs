using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Perform is built only where its sources are (Ample.Serendipity.csproj: EXPERIMENTAL needs Performance/PerformanceWindow.cs). The tests build the Studio with
/// Experimental=true, so Perform is on exactly when the folder is there; a copy of the sources without it must not claim Perform (its settings would show).
/// </summary>
public sealed class PerformGateTests
{
    [Fact]
    public void Perform_is_on_only_where_its_sources_are()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "src", "Ample.Serendipity", "Ample.Serendipity.csproj"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        bool sources = File.Exists(Path.Combine(dir, "src", "Ample.Serendipity", "Performance", "PerformanceWindow.cs"));
        Assert.Equal(Experimental.Perform, sources);   // Perform is a constant of the build: it goes first
    }

    [Fact]
    public void Without_Perform_the_panels_do_not_speak_of_it() => WpfThread.Run(() =>
    {
        using StudioAudioOutput output = StudioAudioOutput.ForTests();
        AudioSetupWindow without = new(new AudioSetupHost(new StudioSettings(), () => { }, output) { HasPerform = false });
        Assert.DoesNotContain("Headphone cue", Words(without));
        Assert.DoesNotContain(Words(without), w => w.Contains("Perform", StringComparison.Ordinal));
        without.Close();
        if (Experimental.Perform)
        {
            // the row of the cue is in the settings of a Studio with Perform only
            AudioSetupWindow with = new(new AudioSetupHost(new StudioSettings(), () => { }, output) { HasPerform = true });
            Assert.Contains("Headphone cue", Words(with));
            with.Close();
        }

        Assert.Contains("Perform", Words(new MappingsPanel(new MappingsHost { HasPerform = true })));
        Assert.DoesNotContain("Perform", Words(new MappingsPanel(new MappingsHost { HasPerform = false })));
    });

    private static List<string> Words(DependencyObject root)
    {
        List<string> words = [];
        void Walk(DependencyObject at)
        {
            if (at is TextBlock text) words.Add(text.Text);
            if (at is FrameworkElement { ToolTip: string tip }) words.Add(tip);
            if (at is ComboBox box) words.AddRange(box.Items.OfType<string>());
            foreach (DependencyObject child in LogicalTreeHelper.GetChildren(at).OfType<DependencyObject>()) Walk(child);
        }

        Walk(root);
        return words;
    }

    // the words that may stay in a build without Perform, and why nobody reads them there
    private static readonly string[] Unseen =
    [
        "SettingsCatalog.cs",   // its row is not listed (Experimental.PerformSettingTitles)
        "MidiLive/AudioSetupWindow.cs", "MidiLive/MidiDevicesPanel.cs", "MappingsPanel.cs",   // behind HasPerform
        "MidiLive/ClockFollower.cs",   // said only while a set plays
    ];

    // These tests build the Studio with Perform, so a use of it in a shared file compiles here and breaks the release and Ample.sln. This reads the sources instead.
    [Fact]
    public void A_shared_file_uses_and_says_nothing_of_Perform()
    {
        if (!Experimental.Perform) return;   // test-pattern-ok: a copy without the sources of Perform cannot use them
        TimeSpan limit = TimeSpan.FromSeconds(20);
        string root = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Serendipity");
        string project = File.ReadAllText(Path.Combine(root, "Ample.Serendipity.csproj"));
        string[] left = [.. Regex.Matches(project, "<Compile Remove=\"([^\"]+)\"", RegexOptions.CultureInvariant, limit).Select(m => m.Groups[1].Value)];
        Assert.Contains("Performance/**", left);
        bool IsLeft(string name) => left.Any(l => l.EndsWith("/**", StringComparison.Ordinal) ? name.StartsWith(l[..^2], StringComparison.Ordinal) : name == l);
        Dictionary<string, string> files = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Select(f => (Name: Path.GetRelativePath(root, f).Replace('\\', '/'), Path: f))
            .Where(f => !f.Name.StartsWith("obj/", StringComparison.Ordinal) && !f.Name.StartsWith("bin/", StringComparison.Ordinal))
            .ToDictionary(f => f.Name, f => Regex.Replace(
                File.ReadAllText(f.Path).ReplaceLineEndings("\n"), @"(?ms)^#if (?:EXPERIMENTAL|STUDIO_DEMOS)$.*?^#(?:else|endif)$", string.Empty, RegexOptions.CultureInvariant, limit));
        Regex type = new(@"(?m)^(?:public|internal)[\w ]* (?:class|struct|record|interface|enum) (\w+)", RegexOptions.CultureInvariant, limit);
        Regex member = new(@"(?m)^    (?:(?:private|internal|public|static|readonly|async|const) )+[^\n=;(]*?(\w+)(?: =|;|\(|$)", RegexOptions.CultureInvariant, limit);
        Regex text = new(@"\$?@?""(?:[^""\\\n]|\\.)*""", RegexOptions.CultureInvariant, limit), comment = new(@"(?m)//.*$", RegexOptions.CultureInvariant, limit);
        string Code(string source) => comment.Replace(text.Replace(source, "\"\""), string.Empty);
        HashSet<string> Names(Regex what, bool inLeft, Func<string, bool> of) =>
            [.. files.Where(f => IsLeft(f.Key) == inLeft && of(f.Key)).SelectMany(f => what.Matches(Code(f.Value)).Select(m => m.Groups[1].Value))];
        // a member of the file itself that has the name of a type of Perform
        bool IsOwn(string code, string name) => Regex.IsMatch(code, $@"(?m)^\s+(?!return |new )(?:[\w<>?\[\],.()]+ )+{name}(?: =|;|\(| \{{|<|$)", RegexOptions.CultureInvariant, limit);
        bool Window(string name) => name.StartsWith("MainWindow", StringComparison.Ordinal);
        HashSet<string> types = Names(type, true, _ => true), members = Names(member, true, Window);
        types.ExceptWith(Names(type, false, _ => true));
        members.ExceptWith(Names(member, false, Window));
        Assert.Contains("PerformanceWindow", types);
        Assert.Contains("performance", members);

        List<string> wrong = [];
        foreach ((string name, string source) in files.Where(f => !IsLeft(f.Key)))
        {
            string code = Code(source);
            HashSet<string> words = [.. Regex.Matches(code, @"(?<![\w.])\w+", RegexOptions.CultureInvariant, limit).Select(m => m.Value)];
            wrong.AddRange(types.Where(t => words.Contains(t) && !IsOwn(code, t)).Select(t => $"{name} uses {t}"));
            if (Window(name)) wrong.AddRange(members.Where(words.Contains).Select(m => $"{name} uses {m}"));
            bool space = code.Contains("Serendipity.Performance;", StringComparison.Ordinal) || Regex.IsMatch(code, @"(?<![\w.])Performance\.", RegexOptions.CultureInvariant, limit);
            if (space) wrong.Add(name + " uses the namespace of Perform");
            if (Unseen.Contains(name)) continue;
            IEnumerable<string> said = text.Matches(comment.Replace(source, string.Empty)).Select(m => m.Value);
            wrong.AddRange(said.Where(t => Regex.IsMatch(t, @"\bPerform\b", RegexOptions.CultureInvariant, limit)).Select(t => $"{name} says {t}"));
        }

        Assert.Empty(wrong);
    }
}
