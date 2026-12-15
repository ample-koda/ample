using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>
/// The speech panel (plan/native-studio-gaps.md I13, the web's <c>web/app/studio/panels/speech.js</c>): the text (or CMU phonemes) to speak, the voice and the mode, and
/// the knobs that belong to them; a choice of voice or mode writes the lines that go with it in one change, a typed text is written when the field is left. The draft of
/// the field that is not in use is kept per block while the Studio runs.
/// </summary>
public static partial class EffectPanels
{
    private static readonly Dictionary<string, (string Text, string Phonemes)> SpeechDrafts = new(StringComparer.Ordinal);

    private static FrameworkElement Speech(EffectPanelContext c, Dictionary<string, string> live)
    {
        string Plain(string name, string fallback) => live.TryGetValue(name, out string? v) && v.Length > 0 ? SpeechModel.Unquote(v).Trim('"') : fallback;
        string key = c.Block ?? string.Empty;
        string mode = Plain("mode", "text"), engine = Plain("engine", "humanico"), voice = Plain("voice", "kal16");
        string text = live.TryGetValue("text", out string? t) ? SpeechModel.Unquote(t) : string.Empty;
        string phonemes = live.TryGetValue("phonemes", out string? ph) ? SpeechModel.Unquote(ph) : string.Empty;
        (string Text, string Phonemes) kept = SpeechDrafts.GetValueOrDefault(key, (string.Empty, string.Empty));
        if (text.Length == 0 && kept.Text.Length > 0) text = kept.Text;
        if (phonemes.Length == 0 && kept.Phonemes.Length > 0) phonemes = kept.Phonemes;
        bool usePhonemes = live.ContainsKey("phonemes") && mode == "text";
        bool flite = engine == "flite", clustergen = flite && SpeechModel.ClustergenVoices.Contains(voice);
        void Keep() => SpeechDrafts[key] = (text, phonemes);

        TextBox area = new()
        {
            Text = usePhonemes ? phonemes : text,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 70,
            Margin = new Thickness(0, 2, 0, 2),
            ToolTip = usePhonemes ? "CMU phonemes with stress digits, separated by spaces (HH AH0 L OW1)" : "Plain English text: what the voice says",
        };
        AutomationProperties.SetName(area, usePhonemes ? "Phonemes to speak" : "Text to speak");
        TextBlock problem = Note(string.Empty);
        problem.Foreground = EffectPlot.Paint(0xF4, 0x87, 0x71);
        void Check()
        {
            string? found = flite && !clustergen && usePhonemes ? SpeechModel.FliteProblem(area.Text) : null;
            problem.Text = found ?? string.Empty;
            problem.Visibility = found is null ? Visibility.Collapsed : Visibility.Visible;
        }

        area.TextChanged += (_, _) => Check();
        area.LostKeyboardFocus += (_, _) =>
        {
            string now = area.Text;
            if (usePhonemes) phonemes = now;
            else text = now;
            Keep();
            string written = live.TryGetValue(usePhonemes ? "phonemes" : "text", out string? w) ? SpeechModel.Unquote(w) : string.Empty;
            if (now != written) c.Commit(SpeechModel.FieldChanges(usePhonemes, now));
        };
        Check();
        CheckBox usePh = new() { Content = "Write phonemes instead of text", IsChecked = usePhonemes, Margin = new Thickness(0, 2, 0, 2) };
        usePh.Visibility = mode == "words" || (clustergen && !usePhonemes) ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(usePh, "Write phonemes instead of text");
        usePh.Click += (_, _) =>
        {
            if (usePhonemes) phonemes = area.Text;
            else text = area.Text;
            Keep();
            bool next = usePh.IsChecked == true;
            string value = next ? phonemes : text;
            if (value.Length > 0)
            {
                c.Commit(SpeechModel.FieldChanges(next, value));
                return;
            }

            // the other field is still empty: nothing is written until something is typed in it
            usePhonemes = next;
            area.Text = string.Empty;
            AutomationProperties.SetName(area, next ? "Phonemes to speak" : "Text to speak");
            Check();
        };
        WrapPanel phoneKeys = new() { Visibility = flite && !clustergen && usePhonemes ? Visibility.Visible : Visibility.Collapsed };
        foreach (string phone in SpeechModel.FlitePhonemes)
        {
            Button k = new() { Content = phone, Padding = new Thickness(3, 0, 3, 0), Margin = new Thickness(0, 0, 2, 2), ToolTip = "Insert " + phone };
            AutomationProperties.SetName(k, "Insert phoneme " + phone);
            k.Click += (_, _) =>
            {
                int at = area.CaretIndex;
                string before = area.Text[..at], after = area.Text[at..];
                string left = before.Length == 0 || char.IsWhiteSpace(before[^1]) ? string.Empty : " ";
                string right = after.Length > 0 && !char.IsWhiteSpace(after[0]) ? " " : string.Empty;
                area.Text = before + left + phone + right + after;
                area.CaretIndex = (before + left + phone + right).Length;
            };
            phoneKeys.Children.Add(k);
        }

        ComboBox Choice(string label, IReadOnlyList<(string Key, string Label)> items, string current, Action<string> chosen)
        {
            ComboBox box = new() { ItemsSource = items.Select(i => i.Label).ToArray(), MinWidth = 170, Margin = new Thickness(0, 0, 8, 2) };
            box.SelectedIndex = Math.Max(0, items.Select(i => i.Key).ToList().IndexOf(current));
            AutomationProperties.SetName(box, label);
            box.SelectionChanged += (_, _) =>
            {
                if (box.SelectedIndex >= 0 && items[box.SelectedIndex].Key != current) chosen(items[box.SelectedIndex].Key);
            };
            return box;
        }

        WrapPanel choices = new();
        choices.Children.Add(Choice("Voice", SpeechModel.Voices, SpeechModel.VoiceKey(engine, voice), k =>
            c.Commit(SpeechModel.VoiceChanges(k, live, usePhonemes, text))));
        choices.Children.Add(Choice("Mode", SpeechModel.Modes, mode, m => c.Commit(SpeechModel.ModeChanges(m, usePhonemes, text))));
        List<UIElement> parts = [Note(usePhonemes ? "Phonemes" : "Text"), area, problem, phoneKeys, usePh, choices];
        if (mode == "words")
        {
            parts.Add(Note("Connect a Notes block or a MIDI clip: each note speaks the next word, and its pitch sets the voice pitch."));
            string policy = Plain("duration_policy", "natural");
            parts.Add(Choice("Duration", SpeechModel.Policies, policy, p => c.Commit([("duration_policy", SpeechModel.Quote(p))])));
            List<UIElement> knobs = [];
            if (policy == "fit") knobs.Add(Control(c, live, "fit_max_rate", "Fit ceiling", 0.1, 2, string.Empty, false));
            knobs.Add(Control(c, live, "reference_midi", "Reference note", 0, 127, string.Empty, false));
            knobs.Add(Control(c, live, "reference_hz", "Reference pitch", 45, 700, "Hz", true));
            parts.Add(Knobs([.. knobs]));
            if (flite)
            {
                (int low, int high) = SpeechModel.FliteWordsRange.GetValueOrDefault(voice, SpeechModel.FliteWordsRange["kal16"]);
                parts.Add(Note($"Flite sings a pitch from {low} to {high} Hz: a note outside that range is sung an octave or more away. Every word is sung at one steady pitch."));
            }
        }
        else
        {
            parts.Add(Knobs(
                Control(c, live, "pitch_hz", "Voice pitch", 45, 700, "Hz", true),
                flite ? Control(c, live, "pitch_range", "Pitch range", 0, 200, "Hz", false) : Control(c, live, "rate", "Rate", 0.1, 2, string.Empty, false)));
            if (flite)
            {
                parts.Add(Choice("Leading silence", SpeechModel.LeadTrims, Plain("lead_trim", "off"), v => c.Commit([("lead_trim", SpeechModel.Quote(v))])));
                parts.Add(Knobs(Control(c, live, "pause_scale", "Pause length", 0, 4, string.Empty, false), Control(c, live, "brightness", "Brightness", 0, 12, "dB", false)));
            }
        }

        bool rateAbove = mode == "text" && !flite;
        parts.Add(rateAbove
            ? Knobs(Control(c, live, "gain", "Gain", -60, 12, "dB", false))
            : Knobs(Control(c, live, "rate", "Rate", 0.1, 2, string.Empty, false), Control(c, live, "gain", "Gain", -60, 12, "dB", false)));
        parts.Add(Choice("Loudness", SpeechModel.Levels, Plain("level", "matched"), v => c.Commit([("level", SpeechModel.Quote(v))])));
        return Frame([.. parts]);
    }
}
