using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Ample.Setup
{
    // The page "VLC plugin": shown only when the VLC plugin feature is installed (vlc-plugin next to this wizard). The settings go to vlc-plugin.json, which the
    // host reads for every song; VLC's own preferences of the plugin win over them. The page also repairs this user's VLC_PLUGIN_PATH and copies the plugin into
    // an installed VLC for all users (administrator permission).
    internal sealed partial class Wizard
    {
        private Control vlcPage;
        private string vlcRoot;
        private VlcSettings vlcSettings;
        private readonly ComboBox vlcMode = new ComboBox();
        private readonly NumericUpDown vlcPrebuffer = new NumericUpDown();
        private readonly NumericUpDown vlcCache = new NumericUpDown();
        private readonly NumericUpDown vlcKeepAlive = new NumericUpDown();
        private readonly CheckBox vlcPath = new CheckBox();
        private readonly List<CheckBox> vlcSystem = new List<CheckBox>();

        private static readonly Color Dim = Color.FromArgb(168, 162, 196);
        private static readonly Font HintFont = new Font("Segoe UI", 8.25f);
        private readonly Label vlcModeHint = new Label();

        // what each mode does, in the line under the mode
        private static string ModeHint(string mode)
        {
            switch (mode)
            {
                case "exact": return "Only the built sound. Each part plays once it is built.";
                case "dynamic": return "An approximate sound at first, then the built sound.";
                case "song": return "The mode the song sets (pulse.mode); exact when it sets none.";
                default: return "An approximate sound all the way. Starts fastest.";
            }
        }

        private Control VlcPage(List<VlcInstall> found)
        {
            Panel p = new Panel { AutoScroll = true };
            vlcSettings = VlcSettings.Load(home);
            p.Controls.Add(new Label { Text = "VLC plugin (alpha)", Font = new Font("Segoe UI Semibold", 11f), AutoSize = true, ForeColor = Ink, Location = new Point(0, 0) });
            int y = 32;
            AddVlcRow(p, "Mode", vlcMode, ref y);
            vlcMode.DropDownStyle = ComboBoxStyle.DropDownList;
            vlcMode.Items.AddRange(VlcSettings.Modes);
            vlcMode.SelectedItem = vlcSettings.Mode;
            AddHint(p, vlcModeHint, ModeHint(vlcSettings.Mode), 0, ref y);
            vlcMode.SelectedIndexChanged += (s, e) => vlcModeHint.Text = ModeHint(vlcMode.SelectedItem as string);
            AddVlcNumber(p, "Prebuffer (seconds)", vlcPrebuffer, 0, 60, vlcSettings.PrebufferSeconds, ref y);
            AddHint(p, new Label(), "Sound held back before it plays, at the start and after a seek. 0: none.", 0, ref y);
            AddVlcNumber(p, "Cache (MB)", vlcCache, 64, 1 << 20, vlcSettings.CacheMegabytes, ref y);
            AddHint(p, new Label(), "Largest size of the saved checkpoints that make a seek or a replay start sooner.", 0, ref y);
            AddVlcNumber(p, "Keep the host for (minutes)", vlcKeepAlive, 0, 120, vlcSettings.KeepAliveMinutes, ref y);
            AddHint(p, new Label(), "How long the player process stays after the last song, so the next one starts sooner.", 0, ref y);
            y += 4;

            bool held = VlcPathValue.Holds(VlcPlugin.UserValue(), VlcPlugin.PathEntry(vlcRoot));
            vlcPath.Text = held ? "VLC_PLUGIN_PATH holds the plugin folder" : "Add the plugin folder to VLC_PLUGIN_PATH (missing)";
            vlcPath.Checked = !held; vlcPath.Enabled = !held; vlcPath.AutoSize = true; vlcPath.ForeColor = held ? Ink : Warn;
            vlcPath.Location = new Point(0, y); p.Controls.Add(vlcPath);
            y += 24;
            AddHint(p, new Label(), "VLC finds the plugin through this variable, for this Windows user only.", 18, ref y);

            foreach (VlcInstall vlc in found)
            {
                string name = "VLC " + vlc.Version + " (" + (vlc.Arch == "x64" ? "64-bit" : "32-bit") + ")";
                bool has = VlcPlugin.HasSystemCopy(vlc);
                CheckBox box = new CheckBox
                {
                    Text = "Install for all users into " + name, Checked = has, AutoSize = true, ForeColor = Ink, Location = new Point(0, y),
                    Image = shield, ImageAlign = ContentAlignment.MiddleRight, TextImageRelation = TextImageRelation.TextBeforeImage,
                    Tag = new KeyValuePair<VlcInstall, bool>(vlc, has),
                };
                vlcSystem.Add(box);
                p.Controls.Add(box);
                y += 24;
                AddHint(p, new Label(), "Copies the plugin into this VLC, for every user of this PC. Needs administrator permission.", 18, ref y);
            }

            return p;
        }

        // a short line in smaller, dimmer text under an input: what the option does
        private static void AddHint(Panel p, Label hint, string text, int indent, ref int y)
        {
            hint.Text = text; hint.Font = HintFont; hint.ForeColor = Dim; hint.AutoSize = false;
            hint.Location = new Point(indent, y - 5); hint.Size = new Size(500 - indent, 18);
            p.Controls.Add(hint);
            y += 16;
        }

        private static void AddVlcRow(Panel p, string label, Control control, ref int y)
        {
            p.Controls.Add(new Label { Text = label, AutoSize = true, ForeColor = Ink, Location = new Point(0, y + 4) });
            control.Location = new Point(220, y); control.Width = 140;
            p.Controls.Add(control);
            y += 29;
        }

        private static void AddVlcNumber(Panel p, string label, NumericUpDown box, int min, int max, int value, ref int y)
        {
            box.Minimum = min; box.Maximum = max; box.Value = Math.Max(min, Math.Min(max, value));
            AddVlcRow(p, label, box, ref y);
        }

        // the settings from the page; written when the steps run, not when the page is left
        private VlcSettings VlcChosen()
        {
            return new VlcSettings
            {
                Mode = vlcMode.SelectedItem as string ?? "quick",
                PrebufferSeconds = (int)vlcPrebuffer.Value,
                CacheMegabytes = (int)vlcCache.Value,
                KeepAliveMinutes = (int)vlcKeepAlive.Value,
            };
        }

        private List<Fix> VlcFixes()
        {
            List<Fix> fixes = new List<Fix>();
            if (vlcPage == null) return fixes;
            if (vlcPath.Enabled && vlcPath.Checked) fixes.Add(new Fix { Kind = "vlc-path", Id = "user", Title = "Add the VLC plugin folder to VLC_PLUGIN_PATH" });
            foreach (CheckBox box in vlcSystem)
            {
                KeyValuePair<VlcInstall, bool> tag = (KeyValuePair<VlcInstall, bool>)box.Tag;
                if (box.Checked == tag.Value) continue;
                string name = "VLC " + tag.Key.Version + " (" + tag.Key.Arch + ")";
                fixes.Add(new Fix
                {
                    Kind = box.Checked ? "vlc-system" : "vlc-system-remove", Id = tag.Key.FixId, Scope = "machine", Admin = true,
                    Title = box.Checked ? "Install the VLC plugin into " + name : "Remove the VLC plugin from " + name,
                });
            }

            return fixes;
        }

        private void SaveVlcSettings(VlcSettings chosen)
        {
            if (chosen == null) return;
            try { chosen.Save(home); Log("OK  VLC plugin settings"); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Log("FAILED  VLC plugin settings: " + e.Message); }
        }
    }
}
