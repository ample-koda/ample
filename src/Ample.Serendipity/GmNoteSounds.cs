using System.IO;
using System.Globalization;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The real sound of a General MIDI note for the piano roll (the AMPLE Jam of the web does the same through <c>/api/gm/audition</c>): one note of 600 ticks rendered in-process by the
/// built-in <c>gm</c> renderer with the soundfont, bank and program of the voice, kept per voice and pitch, so a sound that was heard before plays at once. Thread-safe; a render runs
/// off the UI thread and a pitch that is being rendered is not rendered twice.
/// </summary>
/// <param name="spec">The spec of the project (the gm template).</param>
/// <param name="projectRoot">The project folder (soundfonts by project path, packs).</param>
public sealed class GmNoteSounds(SpecData spec, string projectRoot)
{
    /// <summary>The most rendered notes that are kept (each is a short WAV of about 200 KB).</summary>
    public const int MaxKept = 192;

    private readonly object gate = new();
    private readonly Dictionary<string, byte[]?> kept = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Task<byte[]?>> rendering = new(StringComparer.Ordinal);

    /// <summary>Gets the WAV of a note when it was rendered before, else null.</summary>
    /// <param name="voice">The voice.</param>
    /// <param name="pitch">The pitch.</param>
    /// <returns>The WAV, or null.</returns>
    public byte[]? Known(GmVoice voice, int pitch)
    {
        ArgumentNullException.ThrowIfNull(voice);
        lock (gate) return kept.GetValueOrDefault(voice.KeyOf(pitch));
    }

    /// <summary>Renders a note (or gives the one rendered before); null when the soundfont cannot be read or the renderer gives no sound.</summary>
    /// <param name="voice">The voice.</param>
    /// <param name="pitch">The pitch (0-127).</param>
    /// <param name="cancellationToken">Stops a render that nobody waits for any more (a render that others wait for runs on).</param>
    /// <returns>The WAV, or null.</returns>
    public Task<byte[]?> RenderAsync(GmVoice voice, int pitch, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(voice);
        string key = voice.KeyOf(Math.Clamp(pitch, 0, 127));
        lock (gate)
        {
            if (kept.TryGetValue(key, out byte[]? done)) return Task.FromResult(done);
            if (!rendering.TryGetValue(key, out Task<byte[]?>? running))
            {
                running = Task.Run(() => RenderNowAsync(voice, Math.Clamp(pitch, 0, 127)));
                rendering[key] = running;
                _ = running.ContinueWith(
                    t =>
                    {
                        lock (gate)
                        {
                            rendering.Remove(key);
                            if (kept.Count >= MaxKept) kept.Clear();   // the cache starts again instead of growing
                            kept[key] = t.IsCompletedSuccessfully ? t.Result : null;
                        }
                    },
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }

            return running.WaitAsync(cancellationToken);
        }
    }

    // one note in the first bar, as the audition route of the server renders it
    private async Task<byte[]?> RenderNowAsync(GmVoice voice, int pitch)
    {
        if (!spec.Templates.TryGetValue("gm", out TemplateSpec? template)) return null;
        BlockNode block = new() { Type = "gm", Name = "gm-note" };
        string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
        foreach ((string name, string value) in new[]
        {
            ("file", voice.File), ("bank", Number(voice.Bank)), ("program", Number(voice.Program)), ("channel", voice.Drum ? "9" : "0"), ("gain", "0"), ("limiter", "soft"),
        })
        {
            block.Parameters.Add(new Parameter(name, value, 0));
        }

        object note = new Dictionary<string, object>
        {
            ["bar"] = 1,
            ["tick"] = 0,
            ["ticks"] = 600,
            ["ppq"] = 480,
            ["pitch"] = pitch,
            ["velocity"] = 100,
            ["channel"] = voice.Drum ? 9 : 0,
        };
        byte[] input = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { notes = new[] { note } });
        RenderRequest request = new(block, template, 44_100, 88_200, 1, 2, new HashSet<int> { 1, 2 }, new Dictionary<string, byte[]> { ["notes"] = input }, 0, projectRoot);
        try
        {
            IReadOnlyList<RenderOutput> rendered = await BuiltInRenderers.All.Single(r => r.BlockType == "gm").RenderAsync(request, CancellationToken.None).ConfigureAwait(false);
            return rendered.FirstOrDefault(o => o.Role == "audio")?.Data is { Length: > 44 } wav ? wav : null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or UnauthorizedAccessException or AmpleException)
        {
            return null;   // no soundfont, or one that does not read: the roll keeps its simple voice
        }
    }
}
