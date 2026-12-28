using System.IO;
using Ample.Audio.Engine;
using Ample.Language;
using Ample.Serendipity.Plugins;

namespace Ample.Serendipity.Tests;

/// <summary>The Standard 0.1 host: versions, manifests that must be refused, and a real plugin when one is installed.</summary>
public sealed class PluginInstrumentTests
{
    [Theory]
    [InlineData("1.2.3", "", true)]
    [InlineData("1.2.3", "1", true)]
    [InlineData("1.2.3", "1.2", true)]
    [InlineData("1.2.3", "1.3", false)]
    [InlineData("1.2.3", ">=1.2", true)]
    [InlineData("1.2.3", ">=2", false)]
    [InlineData("1.2.3", "x", false)]
    [InlineData("1.2.3", "99999999999999999999", false)]
    public void A_version_requirement(string version, string wanted, bool fits) => Assert.Equal(fits, StandardPlugins.Satisfies(version, wanted));

    [Theory]
    [InlineData("\"entry\":{\"windows\":\"..\\..\\other.exe\",\"linux\":\"../../other\",\"macos\":\"../../other\"}")]
    [InlineData("\"entry\":{\"windows\":\"C:\\Windows\\notepad.exe\",\"linux\":\"/bin/sh\",\"macos\":\"/bin/sh\"}")]
    [InlineData("\"entry\":{\"windows\":\"missing.exe\",\"linux\":\"missing\",\"macos\":\"missing\"}")]
    public void A_program_outside_the_plugin_folder_is_refused(string entry)
    {
        string root = Directory.CreateTempSubdirectory("ample-plug-").FullName;
        try
        {
            string folder = Directory.CreateDirectory(Path.Combine(root, "a.b", "1.0.0")).FullName;
            File.WriteAllText(Path.Combine(root, "other.exe"), "x");
            File.WriteAllText(Path.Combine(folder, "plugin.json"), "{\"standard\":\"0.1\",\"id\":\"a.b\",\"version\":\"1.0.0\",\"kind\":\"instrument\"," + entry + "}");
            (IReadOnlyList<InstalledPlugin> plugins, IReadOnlyList<string> problems) = StandardPlugins.Discover(root);
            Assert.Empty(plugins);
            Assert.Single(problems);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void A_missing_plugin_is_named_with_the_version()
    {
        BlockNode block = new() { Type = "plugin-instrument", Name = "cat" };
        block.Parameters.Add(new Parameter("plugin", "no.such.plugin", 0));
        Exception error = Assert.ThrowsAny<Exception>(() => new StandardHost(() => Path.Combine(Path.GetTempPath(), "ample-no-plugins")).RendererFor(block));
        Assert.Contains("no.such.plugin", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_installed_cat_plays_notes_the_same_way_twice()
    {
        if (StandardPlugins.Pick(StandardPlugins.Discover(StandardPlugins.Root).Plugins, "eu.miauw.cat", "2") is not { } cat) return;   // not installed here
        using IDisposable open = Ample.Plugins.Standard.PluginApprovals.AllowAllHere();   // these tests are about the sound, not about the approval
        StudioSession? none = null;
        Assert.Null(none);
        // never the temp root: the render writes .ample/plugin-toolprints into it, and a .ample there made every song below it a project (#3154)
        string folder = Directory.CreateTempSubdirectory("ample-cat-twice-").FullName;
        BlockNode block = new() { Type = "plugin-instrument", Name = "cat" };
        block.Parameters.Add(new Parameter("preset", "Meow", 0));
        byte[] notes = System.Text.Encoding.UTF8.GetBytes("{\"notes\":[{\"bar\":1,\"pitch\":69,\"beat\":0,\"beats\":2,\"velocity\":100}]}");
        SpecData spec = Ample.Docs.SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
        RenderRequest request = new(block, spec.Templates["plugin-instrument"], 44_100, 88_200, 1, 1, new HashSet<int> { 1 },
            new Dictionary<string, byte[]> { ["notes"] = notes }, 5, folder);
        StandardRenderer renderer = new(cat);
        byte[] first = (await renderer.RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "audio").Data;
        byte[] second = (await renderer.RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "audio").Data;
        Assert.Equal(first, second);
        short[] sound = first.Length > 22 && first[22] == 2 ? StereoWav.Decode(first).Item1.Left : Wav.Decode(first).Item1;
        Assert.InRange(sound.Max(), (short)2000, short.MaxValue);
        Directory.Delete(folder, recursive: true);
    }
}

/// <summary>The avatar file of a plugin is data with limits.</summary>
public sealed class PluginAvatarTests
{
    [Fact]
    public void A_mouth_follows_the_note_and_hostile_files_are_refused()
    {

        PluginAvatar avatar = PluginAvatar.Parse("""
            {"width":100,"height":100,"layers":[{"shape":"group","when":"singing","layers":[
              {"shape":"ellipse","cx":5,"cy":5,"rx":{"base":1,"mouth":9},"ry":2,"fill":"#ff0000"}]}]}
            """);
        Assert.Equal(2, avatar.Layers);
        Assert.True(PluginAvatar.Values(new LlamaState(60, 0.5, 0.8, 0.9), 1)["mouth"] > 0.5);
        Assert.Equal(0, PluginAvatar.Values(new LlamaState(null), 1)["mouth"]);
        foreach (string bad in new[]
        {
            """{"width":100,"height":100,"layers":[{"shape":"image","href":"file:///c:/x.png"}]}""",
            """{"width":100,"height":100,"layers":[{"shape":"path","d":"M 0 0 {Binding}"}]}""",
            """{"width":100,"height":100,"layers":[{"shape":"ellipse","cx":{"secret":1}}]}""",
            """{"width":1000000,"height":100,"layers":[]}""",
            "not json",
        })
        {
            Assert.Throws<System.IO.InvalidDataException>(() => PluginAvatar.Parse(bad));
        }
    }

    [Fact]
    public void The_installed_cat_avatar_is_accepted_and_drawn()
    {
        if (StandardPlugins.Pick(StandardPlugins.Discover(StandardPlugins.Root).Plugins, "eu.miauw.cat", "2")?.AvatarPath is not { } path) return;
        Exception? failed = null;
        WpfThread.Run(() =>
        {
            try
            {
                PluginAvatar avatar = PluginAvatar.Load(path);
                foreach ((string name, LlamaState state) in new[] { ("cat-quiet", new LlamaState(null)), ("cat-sings", new LlamaState(72, 0.3, 0.9, 0.9)) })
                {
                    System.Windows.Media.DrawingVisual visual = new();
                    using (System.Windows.Media.DrawingContext dc = visual.RenderOpen())
                    {
                        dc.DrawRectangle(System.Windows.Media.Brushes.Black, null, new System.Windows.Rect(0, 0, 400, 440));
                        avatar.Draw(dc, new System.Windows.Rect(0, 0, 400, 440), state, 1.0);
                    }

                    System.Windows.Media.Imaging.RenderTargetBitmap bitmap = new(400, 440, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    bitmap.Render(visual);
                    if (Environment.GetEnvironmentVariable("AMPLE_SHOTS") is not { Length: > 0 } folder) continue;
                    System.Windows.Media.Imaging.PngBitmapEncoder png = new();
                    png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                    using System.IO.FileStream file = System.IO.File.Create(System.IO.Path.Combine(folder, name + ".png"));
                    png.Save(file);
                }
            }
            catch (Exception exception)
            {
                failed = exception;
            }
        });
        Assert.Null(failed);
    }
}

/// <summary>A plugin that misbehaves ends with a plain error, never with a hang or a crash of the host.</summary>
public sealed class PluginHostileTests
{
    private static byte[] Frame(byte kind, byte[] payload, uint? claimed = null)
    {
        byte[] frame = new byte[5 + payload.Length];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(frame, claimed ?? (uint)payload.Length);
        frame[4] = kind;
        payload.CopyTo(frame, 5);
        return frame;
    }

    private static StandardSession Answering(byte[] said) => new(new System.IO.MemoryStream(), new System.IO.MemoryStream(said), TimeSpan.FromSeconds(2));

    [Fact]
    public async Task Garbage_silence_and_oversize_are_errors()
    {
        byte[][] answers =
        [
            [],
            Frame(1, "not json"u8.ToArray()),
            Frame(1, "[1]"u8.ToArray()),
            Frame(1, [], claimed: uint.MaxValue),
            Frame(1, "{\"type\":\"error\",\"message\":\"no\"}"u8.ToArray()),
            Frame(2, new byte[8]),
        ];
        foreach (byte[] said in answers)
        {
            Exception error = await Assert.ThrowsAnyAsync<Exception>(() => Answering(said).ExpectAsync("ready", CancellationToken.None));
            Assert.Contains("The plugin failed", error.Message, StringComparison.Ordinal);
        }

        await Assert.ThrowsAnyAsync<Exception>(() => Answering(Frame(2, new byte[8])).AudioAsync(2, CancellationToken.None));
        float[] cleaned = await Answering(Frame(2, [0, 0, 192, 127, 0, 0, 0, 63])).AudioAsync(1, CancellationToken.None);
        Assert.Equal([0f, 0.5f], cleaned);   // a sample that is not a number is silence
    }
}

/// <summary>The checks of the native Studio do not warn about an installed plugin, and do about a missing one.</summary>
public sealed class PluginWarningTests
{
    /// <summary>A test that needs the standard cat plugin installed: Skipped with the reason where it is not (#2523: was a silent return).</summary>
    [AttributeUsage(AttributeTargets.Method)]
    private sealed class CatPluginFactAttribute : FactAttribute
    {
        public override string? Skip
        {
            get => base.Skip ?? (StandardPlugins.Pick(StandardPlugins.Discover(StandardPlugins.Root).Plugins, "eu.miauw.cat", "2") is null
                ? "the standard plugin eu.miauw.cat 2 is not installed here" : null);
            set => base.Skip = value;
        }
    }

    [CatPluginFact]
    public async Task Only_a_missing_plugin_is_warned_about()
    {
        using IDisposable open = Ample.Plugins.Standard.PluginApprovals.AllowAllHere();
        string root = System.IO.Directory.CreateTempSubdirectory("ample-warn-").FullName;
        try
        {
            string Song(string id) => "composition \"s\" { ample 1  tempo 100  master-seed 1 }\nmidi-clip m at 1 for 1 {\n  notes 1:0:1:60:100\n}\n"
                + "plugin-instrument cat {\n  plugin \"" + id + "\"\n  from m.notes -> notes\n}\n";
            System.IO.File.WriteAllText(System.IO.Path.Combine(root, "s.amplet"), Song("eu.miauw.cat"));
            using StudioSession session = await StudioSession.OpenAsync(root, StudioSession.FindAmpleRoot());
            Assert.DoesNotContain(session.Check(Song("eu.miauw.cat")), d => d.Code == "AMP5001");
            Assert.Contains(session.Check(Song("no.such.plugin")), d => d.Code == "AMP5001");
        }
        finally
        {
            System.IO.Directory.Delete(root, true);
        }
    }
}

/// <summary>A voice by its name.</summary>
public sealed class PluginVoiceTests
{
    [Fact]
    public void A_name_or_a_number_gives_the_value()
    {
        PluginParam voice = new("voice", "Voice", 0, 3, 0, ["Molly", "Milo", "Luna", "Bruno"]);
        Assert.True(voice.TryRead("luna", out double named));
        Assert.Equal(2, named);
        Assert.True(voice.TryRead("9", out double clamped));
        Assert.Equal(3, clamped);
        Assert.False(voice.TryRead("Garfield", out _));
    }
}

/// <summary>The places where the plugins join the Studio, filled in by the private files.</summary>
public sealed class StudioPluginSeamTests
{
    [Fact]
    public void The_studio_treats_a_plugin_block_as_a_plugin()
    {
        Assert.True(StudioPlugins.IsPluginBlock("plugin-instrument"));
        Assert.True(StudioPlugins.IsPluginBlock(MiauwPlugin.BlockType));
        Assert.False(StudioPlugins.IsPluginBlock("synth"));
        Assert.True(StudioPlugins.HiddenFromToolbox("plugin-instrument"));
        Assert.Equal("note", BlockActivity.FxKind("plugin-instrument"));
        Assert.False(BlockGraphView.HasAvatar("plugin-instrument"));   // its avatar comes from the plugin, not from a card button
    }
}
