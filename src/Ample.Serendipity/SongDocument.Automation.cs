using System.Windows;
using Ample.Language;
using NAudio.Wave;

namespace Ample.Serendipity;

/// <summary>The automation editor of a parameter (plan/native-studio-gaps.md I5) and its entry from the card menu and Properties; a fade goes to the fade editor (I6).</summary>
public sealed partial class SongDocument
{
    /// <summary>Opens the automation editor of a parameter and writes what is chosen as one change: a curve, the plain value back, or a fade.</summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    public void EditAutomation(string block, string parameter)
    {
        AmpleDocument model = Parsed ?? session.Parse(Text);
        if (model.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return;
        string? now = node.Parameters.FirstOrDefault(p => p.Name == parameter)?.Value;
        if (now is not null && Ample.Audio.Engine.Fades.Is(now))
        {
            EditFade(block, parameter);   // a fade has its own editor
            return;
        }

        Dictionary<string, string> values = node.Parameters.GroupBy(p => p.Name).ToDictionary(g => g.Key, g => g.Last().Value, StringComparer.Ordinal);
        int bars = Math.Max(16, model.Blocks.SelectMany(b => b.Parts).Select(p => p.At + p.Length - 1).DefaultIfEmpty(16).Max());
        bool fadeable = FadeModel.FadeableParameter(node.Type) == parameter;
        string? result = AutomationEditorWindow.Ask(
            Window.GetWindow(this),
            $"{block} {parameter}",
            node.Type,
            parameter,
            now,
            values,
            bars,
            fadeable,
            curve => PreviewWith(block, parameter, curve),
            value => FuseChainHost.Preview(block, parameter, value.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            line => StatusChanged?.Invoke(line));
        if (result is null) return;
        if (result == "fade")
        {
            EditFade(block, parameter);
            return;
        }

        if (result.Length > 0)
        {
            SetParameter(block, parameter, result);
            return;
        }

        string plain = (model.Spec ?? session.Spec).Templates.TryGetValue(node.Type, out TemplateSpec? template) && template.Parameters.TryGetValue(parameter, out string? d)
            ? d : string.Empty;
        if (plain.Length > 0) SetParameter(block, parameter, plain);
        else RemoveParameter(block, parameter);
    }

    /// <summary>Plays a block with one parameter replaced (a draft: the song and its file stay as they are), as the web's automation Preview.</summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    /// <param name="value">The value to hear.</param>
    public void PreviewWith(string block, string parameter, string value)
    {
        string text = Text;
        AmpleDocument doc = session.Parse(text);
        (string? next, string? error) = BlockGraph.WithParameter(doc, text, block, parameter, value);
        if (next is null)
        {
            StatusChanged?.Invoke(error ?? "That cannot be previewed.");
            return;
        }

        PreviewPlayRequested?.Invoke(block, next);
    }

    /// <summary>
    /// The sound that comes into a block (its audio input) as mono samples and their rate, built from the cache or now (F9: the sung pitch of the autotune); at most ten
    /// minutes; null when there is no input or it cannot be built.
    /// </summary>
    /// <param name="block">The block.</param>
    public async Task<(short[] Mono, int Rate)?> InputAudioAsync(string block)
    {
        BlockNode? node = Parsed?.Blocks.FirstOrDefault(b => b.Name == block);
        if ((node?.Froms.FirstOrDefault(f => f.Input is "audio" or "in") ?? node?.Froms.FirstOrDefault()) is not { } from) return null;
        string text = Text, path = Path, source = from.Block;
        try
        {
            (WaveSource? sound, string message) = await Task.Run(() => session.BuildBlockAsync(path, text, source)).ConfigureAwait(true);
            if (sound is null)
            {
                Say(message);
                return null;
            }

            return await Task.Run(() =>
            {
                using System.IO.Stream wav = session.OpenBlockSound(sound, CancellationToken.None);
                using NAudio.Wave.WaveFileReader reader = new(wav);
                NAudio.Wave.ISampleProvider samples = reader.ToSampleProvider();
                int channels = Math.Max(1, samples.WaveFormat.Channels), rate = samples.WaveFormat.SampleRate;
                long cap = (long)rate * 600;
                List<short> mono = [];
                float[] buffer = new float[rate * channels];
                int got;
                while ((got = samples.Read(buffer, 0, buffer.Length)) > 0 && mono.Count < cap)
                {
                    for (int i = 0; i + channels <= got; i += channels)
                    {
                        float sum = 0;
                        for (int ch = 0; ch < channels; ch++) sum += buffer[i + ch];
                        mono.Add((short)Math.Clamp(Math.Round(sum / channels * 32767), short.MinValue, short.MaxValue));
                    }
                }

                return ((short[] Mono, int Rate)?)([.. mono], rate);
            }).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is System.IO.IOException or InvalidOperationException or UnauthorizedAccessException or FormatException or System.IO.InvalidDataException)
        {
            Say("The input could not be read: " + ex.Message);
            return null;
        }
    }

    // the automatable parameters of a block, for the card menu
    private IEnumerable<(string Header, string Gesture, Action Run)> AutomationItems(BlockNode block)
    {
        if (!AutomationModel.Automatable.TryGetValue(block.Type, out IReadOnlyDictionary<string, AutoRange>? names)) yield break;
        foreach (string name in names.Keys)
        {
            string parameter = name;
            yield return ($"Automate {parameter}…", string.Empty, () => EditAutomation(block.Name, parameter));
        }
    }
}
