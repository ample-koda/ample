using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Ample.Setup
{
    /// <summary>
    /// The wizard window. Modes: <c>fresh</c> (after a first install), <c>update</c> (after an upgrade) and <c>reconfigure</c> (from the Start menu or the tray hub).
    /// Pages: welcome, sign-in (off, on, or a new user name and password), a health check with fixes, what to do now, and the result with live progress.
    /// </summary>
    internal sealed partial class Wizard : Form
    {
        /// <summary>Gets or sets whether the window is shown without taking the focus (the --shot pictures).</summary>
        internal bool Quiet { get; set; }

        /// <inheritdoc/>
        protected override bool ShowWithoutActivation => Quiet;

        private static readonly Color Back = Color.FromArgb(24, 22, 38);
        private static readonly Color Card = Color.FromArgb(36, 33, 56);
        private static readonly Color Ink = Color.FromArgb(235, 232, 248);
        private static readonly Color Accent = Color.FromArgb(138, 91, 255);
        private static readonly Color Good = Color.FromArgb(94, 212, 140);
        private static readonly Color Warn = Color.FromArgb(255, 209, 102);
        private static readonly Color Bad = Color.FromArgb(255, 107, 129);

        private readonly string mode;
        private readonly bool runtimeOk;           // a .NET 9 Desktop Runtime the programs can use now: the installed one, or the runtime bundle next to them
        private readonly bool globalRuntimeOk;     // the .NET 9 Desktop Runtime that is installed on the computer
        private readonly bool bundlePresent;       // the runtime bundle (the folder runtime) is installed next to the programs
        private readonly string installFolder;
        private readonly string ample;
        private readonly string hubPath;
        private readonly bool hubPresent;
        private readonly bool webPresent;      // the web studio (the web folder next to this setup): without it there is nothing to sign in to and nothing for AMPLE to serve
        private readonly bool nativePresent;    // the Windows studio (Serendipity, Ample.Serendipity.exe next to this setup)
        private readonly string home;
        private readonly bool hasCredentials;
        private readonly bool loginOn;
        private readonly List<Control> pages = new List<Control>();
        private Control signInPage;
        private Control healthPage;
        private Control actionsPage;
        private Control resultPage;
        private readonly Button back = new ThemedButton();
        private readonly Button next = new ThemedButton();
        private readonly Button cancel = new ThemedButton();
        private readonly RadioButton signInOff = new RadioButton();
        private readonly RadioButton signInStored = new RadioButton();
        private readonly RadioButton signInNew = new RadioButton();
        private readonly TextBox user = new TextBox();
        private readonly TextBox password = new TextBox();
        private readonly TextBox again = new TextBox();
        private readonly Label healthStatus = new Label();
        private readonly ProgressBar healthBar = new ProgressBar();
        private readonly FlowLayoutPanel healthRows = new FlowLayoutPanel();
        private readonly FlowLayoutPanel extraRows = new FlowLayoutPanel();
        private Control extrasPage;
        private readonly List<CheckBox> fixBoxes = new List<CheckBox>();
        private readonly CheckBox startAmple = new CheckBox();
        private readonly RadioButton openInBrowser = new RadioButton();     // with both studios installed: where "open the studio" opens it
        private readonly RadioButton openInSerendipity = new RadioButton();
        private readonly CheckBox startHub = new CheckBox();
        private readonly CheckBox trayAtLogin = new CheckBox();   // the Tune-up switch: the tray starts when I sign in (the Run value and hub.json)
        private readonly bool trayAtLoginWas;
        private readonly Label stepLabel = new Label();
        private readonly ProgressBar stepBar = new ProgressBar();
        private readonly TextBox results = new TextBox();
        private readonly Bitmap shield;
        private int page;
        private bool finished;
        private bool healthStarted;
        private bool healthBusy;
        private bool? restartRecommendation;
        private readonly Label restartNote = new Label();
        private readonly Button recheck = new ThemedButton();
        private readonly Button copyReport = new ThemedButton();
        private readonly StringBuilder healthReport = new StringBuilder();
        private HashSet<string> lastOpen;
        private volatile bool stopRequested;
        private bool running;
        private System.Threading.CancellationTokenSource runCancel;

        internal Wizard(string mode, bool runtimeOk)
        {
            this.mode = mode;
            installFolder = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar);   // Ample.Setup.exe sits next to ample.exe
            // the runtime bundle (the folder runtime next to the programs, made by "ample packs install dotnet-runtime") is searched by Serendipity and the hub before the installed .NET
            bundlePresent = File.Exists(Path.Combine(installFolder, "runtime", "bundle.json"));
            globalRuntimeOk = runtimeOk;
            this.runtimeOk = runtimeOk || bundlePresent;
            ample = Path.Combine(installFolder, "ample.exe");
            hubPath = Path.Combine(installFolder, "hub", "Ample.Hub.exe");
            hubPresent = File.Exists(hubPath);
            nativePresent = File.Exists(Path.Combine(installFolder, "Ample.Serendipity.exe"));
            webPresent = Directory.Exists(Path.Combine(installFolder, "web")) || !nativePresent;   // no Windows studio: it is the web side as it always was (also a folder without a web folder)
            home =Environment.GetEnvironmentVariable("AMPLE_HOME");
            if (string.IsNullOrEmpty(home)) home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ample");
            hasCredentials = File.Exists(Path.Combine(home, "auth.json"));
            loginOn = hasCredentials && ReadLogin();
            trayAtLoginWas = hubPresent && new RunEntryRegistry().Read() != null;
            shield = new Bitmap(SystemIcons.Shield.ToBitmap(), new Size(16, 16));

            Text = mode == "reconfigure" ? "AMPLE Tune-up" : "AMPLE setup";
            BackColor = Back;
            ForeColor = Ink;
            Font = new Font("Segoe UI", 9.5f);
            // the window can be made taller (not wider: the rows of the lists are measured for this width); the lists get the extra room
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(560, RestHeight);
            MinimumSize = Size;
            MaximumSize = new Size(Width, Math.Max(Height, Screen.PrimaryScreen.WorkingArea.Height));
            Resize += (s, e) => LayoutHeight();
            ResizeEnd += (s, e) => { if (page >= 0 && page < pages.Count && pages[page] != packsPage) restHeight = ClientSize.Height; };
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { /* no icon is fine */ }

            Panel banner = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Card };
            using (Stream logo = typeof(Wizard).Assembly.GetManifestResourceStream("Ample.Setup.banner.png"))
            {
                if (logo != null) banner.Controls.Add(new PictureBox { Image = Image.FromStream(logo), SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(150, 47), Location = new Point(14, 5), BackColor = Color.Transparent });
            }

            Controls.Add(banner);

            if (mode != "reconfigure") pages.Add(WelcomePage());
            // the sign-in is the one of the web studio's server: without the web studio the page is not shown (it is still made, so that its controls hold the current setting and nothing changes)
            signInPage = SignInPage(); if (webPresent) pages.Add(signInPage);
            healthPage = HealthPage(); pages.Add(healthPage);
            extrasPage = ExtrasPage(); pages.Add(extrasPage);
            packsPage = PacksPage(); pages.Add(packsPage);
            vlcRoot = VlcPlugin.PluginRoot(installFolder);
            // only when the plugin is installed and a VLC on this PC can take it: without one there is nothing to set up
            List<VlcInstall> vlcs = vlcRoot != null ? VlcPlugin.Find().Where(v => v.Target != null).ToList() : new List<VlcInstall>();
            if (vlcs.Count > 0) { vlcPage = VlcPage(vlcs); pages.Add(vlcPage); }
            actionsPage = ActionsPage(); pages.Add(actionsPage);
            resultPage = ResultPage(); pages.Add(resultPage);
            foreach (Control p in pages) { p.Location = new Point(16, 68); p.Size = new Size(528, 258); p.Visible = false; Controls.Add(p); }

            Style(back, "Back"); Style(next, "Next"); Style(cancel, "Cancel");
            Place();
            back.Click += (s, e) => Go(page - 1);
            next.Click += async (s, e) => await OnNext();
            cancel.Click += (s, e) => { if (running) RequestStop(); else Close(); };
            FormClosing += (s, e) => { if (running) { e.Cancel = true; RequestStop(); } };
            Controls.AddRange(new Control[] { back, next, cancel });
            Show(0);
        }

        private void Style(Button button, string text)
        {
            button.Text = text;
            button.FlatStyle = FlatStyle.Flat;
            button.BackColor = Card;
            button.ForeColor = Ink;
            button.FlatAppearance.BorderColor = Accent;
            button.Height = 28;
            button.Top = 336;
            button.Width = 76;
        }

        // the Next button grows a little when it carries the UAC shield; the three buttons stay right-aligned
        private void Place()
        {
            cancel.Left = 464; next.Left = 464 - 8 - next.Width; back.Left = next.Left - 8 - back.Width;
        }

        private Control WelcomePage()
        {
            Panel p = new Panel();
            string version = "";
            try { version = FileVersionInfo.GetVersionInfo(ample).ProductVersion; } catch (Exception) { /* unknown version */ }
            p.Controls.Add(new Label
            {
                AutoSize = false, Size = new Size(528, 200), ForeColor = Ink,
                Text = (mode == "update" ? "AMPLE was updated" : "AMPLE is installed") + (version.Length > 0 ? " (version " + version + ")." : ".") + "\r\n\r\n" +
                       (mode == "update" ? "Apply the update to the running AMPLE and open the studio." : "Set up a sign-in, check your setup, start AMPLE and open the studio."),
            });
            return p;
        }

        private Control SignInPage()
        {
            Panel p = new Panel();
            p.Controls.Add(new Label { Text = "Sign-in for the AMPLE on this PC", Font = new Font("Segoe UI Semibold", 11f), AutoSize = true, ForeColor = Ink, Location = new Point(0, 0) });
            int y = 34;
            signInOff.Text = "No sign-in: AMPLE opens straight away (only people on this PC can reach it)";
            signInStored.Text = "Sign-in on, with the user name and password that are stored";
            signInNew.Text = hasCredentials ? "Sign-in on, with a new user name and password" : "Sign-in on, with a user name and password";
            foreach (RadioButton radio in hasCredentials ? new[] { signInOff, signInStored, signInNew } : new[] { signInOff, signInNew })
            {
                radio.AutoSize = true; radio.ForeColor = Ink; radio.Location = new Point(0, y); y += 28;
                radio.CheckedChanged += (s, e) => { user.Enabled = password.Enabled = again.Enabled = signInNew.Checked; };
                p.Controls.Add(radio);
            }

            (hasCredentials ? (loginOn ? signInStored : signInOff) : signInOff).Checked = true;
            y += 6;
            foreach (Tuple<string, TextBox> row in new[] { Tuple.Create("User name", user), Tuple.Create("Password (at least 8 characters)", password), Tuple.Create("Password again", again) })
            {
                p.Controls.Add(new Label { Text = row.Item1, AutoSize = true, Location = new Point(24, y + 3), ForeColor = Ink });
                row.Item2.Location = new Point(250, y); row.Item2.Width = 250; row.Item2.Enabled = signInNew.Checked;
                row.Item2.BackColor = Card; row.Item2.ForeColor = Ink;
                p.Controls.Add(row.Item2);
                y += 34;
            }

            password.UseSystemPasswordChar = true; again.UseSystemPasswordChar = true;
            return p;
        }

        private Control HealthPage()
        {
            Panel p = new Panel();
            p.Controls.Add(new Label { Text = "Check your setup", Font = new Font("Segoe UI Semibold", 11f), AutoSize = true, ForeColor = Ink, Location = new Point(0, 0) });
            healthStatus.AutoSize = false; healthStatus.Size = new Size(528, 20); healthStatus.Location = new Point(0, 28); healthStatus.ForeColor = Ink; healthStatus.Text = "Looking at what AMPLE needs on this PC...";
            healthBar.Style = ProgressBarStyle.Marquee; healthBar.MarqueeAnimationSpeed = 30; healthBar.Size = new Size(528, 8); healthBar.Location = new Point(0, 52);
            healthRows.Location = new Point(0, 66); healthRows.Size = new Size(528, 192); healthRows.AutoScroll = true; healthRows.FlowDirection = FlowDirection.TopDown; healthRows.WrapContents = false;
            foreach (Button b in new[] { copyReport, recheck })
            {
                b.FlatStyle = FlatStyle.Flat; b.BackColor = Card; b.ForeColor = Ink; b.FlatAppearance.BorderColor = Accent;
                // tall enough for the whole line with its descenders (g j p q y) and accents, also at 125% and 150% scaling: the height follows the font, not a fixed number
                b.Height = Math.Max(30, TextRenderer.MeasureText("Agjpqy ÉÅ", Font).Height + 12); b.Width = 96; b.Top = 0;
            }
            copyReport.Text = "Copy report"; copyReport.Left = 330; recheck.Text = "Recheck"; recheck.Left = 432;
            copyReport.Click += (s, e) =>
            {
                try { Clipboard.SetText(healthReport.Length > 0 ? healthReport.ToString() : "No health report yet."); }
                catch (Exception) { /* the clipboard may be busy */ }
            };
            recheck.Click += async (s, e) => await RunDoctorAsync();
            p.Controls.AddRange(new Control[] { healthStatus, healthBar, healthRows, copyReport, recheck });
            return p;
        }

        // The optional extras (Audiveris, the General MIDI sound font, the assistant's browser) have their own page: they are not things that are wrong, and each shows its version
        private Control ExtrasPage()
        {
            Panel p = new Panel();
            p.Controls.Add(new Label { Text = "Extras", Font = new Font("Segoe UI Semibold", 11f), AutoSize = true, ForeColor = Ink, Location = new Point(0, 0) });
            p.Controls.Add(new Label
            {
                Text = "Optional: tick what AMPLE may download or update for you.", AutoSize = false,
                Size = new Size(528, 24), Location = new Point(0, 28), ForeColor = Ink,
            });
            extraRows.Location = new Point(0, 56); extraRows.Size = new Size(528, 202); extraRows.AutoScroll = true; extraRows.FlowDirection = FlowDirection.TopDown; extraRows.WrapContents = false;
            p.Controls.Add(extraRows);
            return p;
        }

        private static bool IsExtra(Finding f)
        {
            return f.Name.StartsWith("Audiveris", StringComparison.Ordinal) || f.Name.StartsWith("General MIDI sound font", StringComparison.Ordinal)
                || f.Name.StartsWith("assistant browser", StringComparison.Ordinal);
        }

        private Control ActionsPage()
        {
            Panel p = new Panel();
            // with both studios the person chooses where the studio opens: Serendipity when it can run (it needs no server), else the browser
            bool both = webPresent && nativePresent;
            startAmple.Checked = true; startAmple.AutoSize = true; startAmple.ForeColor = Ink; startAmple.Location = new Point(0, 8);
            if (both)
            {
                openInBrowser.Text = "in the browser (the web studio)"; openInSerendipity.Text = "in AMPLE Serendipity (the Windows studio)";
                foreach (RadioButton radio in new[] { openInBrowser, openInSerendipity }) { radio.AutoSize = true; radio.ForeColor = Ink; }
                openInBrowser.Location = new Point(26, 32); openInSerendipity.Location = new Point(250, 32);
                openInSerendipity.AutoCheck = runtimeOk;   // Serendipity cannot start without the .NET runtime: shown, not offered (the note below says what to do); a disabled box would be unreadable
                openInSerendipity.Checked = runtimeOk; openInBrowser.Checked = !runtimeOk;
                openInSerendipity.CheckedChanged += (sender, e) => SetStartText();
                p.Controls.Add(openInBrowser); p.Controls.Add(openInSerendipity);
            }

            SetStartText();
            // the Windows studio cannot start without the runtime it needs: the option is shown but not offered, as the tray hub's is (the note below says what to do)
            if (!webPresent && nativePresent && !runtimeOk) { startAmple.Checked = false; startAmple.AutoCheck = false; }
            startHub.Text = "Start the AMPLE tray hub (a tray icon to start, stop and restart AMPLE)";
            startHub.Checked = runtimeOk && hubPresent; startHub.AutoCheck = runtimeOk && hubPresent; startHub.AutoSize = true;
            startHub.ForeColor = Ink; startHub.Location = ActionsLayout.StartHub(both).Location;
            restartNote.AutoSize = false; restartNote.Size = ActionsLayout.RestartNote().Size; restartNote.Location = ActionsLayout.RestartNote().Location;
            restartNote.ForeColor = Warn;
            p.Controls.Add(startAmple); p.Controls.Add(restartNote);
            // the switch lives where the tray is offered; it changes the sign-in start of the tray and nothing else (the hub reads it again at its next start)
            int tray = ActionsLayout.Tray(webPresent, hubPresent);
            if (tray > 0)
            {
                trayAtLogin.Text = "Start the tray when I sign in"; trayAtLogin.Checked = trayAtLoginWas; trayAtLogin.AutoSize = true; trayAtLogin.ForeColor = Ink;
                trayAtLogin.Location = ActionsLayout.TrayAtLogin(both).Location;
                p.Controls.Add(trayAtLogin);
            }

            if (webPresent) p.Controls.Add(startHub);   // the tray hub belongs to the web studio: with only the Windows studio there is no hub to offer
            if (webPresent && !hubPresent)
                p.Controls.Add(new Label { AutoSize = false, Size = ActionsLayout.HubMissing(both, tray).Size, Location = ActionsLayout.HubMissing(both, tray).Location, ForeColor = Warn,
                  Text = "The tray hub is not part of this installation (Ample.Hub.exe was not found next to this setup), so it cannot be started from here."
                  });
            else if (hubPresent && !runtimeOk)
                p.Controls.Add(new Label
                {
                    AutoSize = false, Size = ActionsLayout.HubRuntime(both, tray).Size, Location = ActionsLayout.HubRuntime(both, tray).Location, ForeColor = Warn,
                    Text = "The tray hub needs the .NET 9 Desktop Runtime, which is not installed. The check on the previous page can install it "
                        + "for all users (that asks for administrator permission) or download the runtime bundle (no administrator permission); "
                        + "then start the hub from the Start menu.",
                });
            if (nativePresent && !runtimeOk && !hubPresent)
                p.Controls.Add(new Label
                {
                    AutoSize = false, Size = ActionsLayout.StudioRuntime(both, webPresent, tray).Size, Location = ActionsLayout.StudioRuntime(both, webPresent, tray).Location, ForeColor = Warn,
                    Text = "AMPLE Serendipity (the Windows studio) needs the .NET 9 Desktop Runtime, which is not installed. The check on the previous page can install it "
                        + "for all users (that asks for administrator permission) or download the runtime bundle (no administrator permission); "
                        + "then start AMPLE Serendipity from the Start menu.",
                });
            return p;
        }

        // the words of the "open the studio" box: they follow where the person chose to open it
        private void SetStartText()
        {
            bool serendipity = nativePresent && (!webPresent || openInSerendipity.Checked);
            startAmple.Text = serendipity ? "Open AMPLE Serendipity (the Windows studio)"
                : mode == "fresh" ? "Start AMPLE and open the studio"
                : mode == "update" ? "Apply the update to the running AMPLE and open the studio"
                : "Restart AMPLE so the changes apply, and open the studio";
        }

        private Control ResultPage()
        {
            Panel p = new Panel();
            stepLabel.AutoSize = false; stepLabel.Size = new Size(528, 22); stepLabel.Location = new Point(0, 0); stepLabel.ForeColor = Ink; stepLabel.Font = new Font("Segoe UI Semibold", 10f);
            stepBar.Size = new Size(528, 14); stepBar.Location = new Point(0, 26); stepBar.Style = ProgressBarStyle.Continuous;
            results.Multiline = true; results.ReadOnly = true; results.BorderStyle = BorderStyle.None; results.BackColor = Card; results.ForeColor = Ink;
            results.Location = new Point(0, 50); results.Size = new Size(528, 206); results.ScrollBars = ScrollBars.Vertical;
            p.Controls.AddRange(new Control[] { stepLabel, stepBar, results });
            return p;
        }

        private string Choice { get { return signInNew.Checked ? "new" : signInStored.Checked ? "stored" : "off"; } }

        private bool LoginChanged { get { return (Choice != "off") != loginOn || Choice == "new"; } }

        private List<Fix> SelectedFixes { get { return fixBoxes.Where(b => b.Checked).Select(b => (Fix)b.Tag).ToList(); } }

        private void Show(int index)
        {
            page = index;
            for (int i = 0; i < pages.Count; i++) pages[i].Visible = i == index;
            Control current = pages[index];
            FitForPage(current);
            if (current == actionsPage && mode == "reconfigure")
            {
                bool recommended = LoginChanged;
                if (!restartRecommendation.HasValue) startAmple.Checked = recommended;
                else if (restartRecommendation.Value != recommended)
                {
                    restartNote.Text = "Because you changed the sign-in option, restarting AMPLE is now "
                        + (recommended ? "recommended" : "not needed") + ". Your own choice above was kept.";
                }
                restartRecommendation = recommended;
            }

            if ((current == healthPage || current == extrasPage) && !healthStarted) { healthStarted = true; _ = RunDoctorAsync(); }
            if (packsGate.ShouldStart(current == packsPage)) { _ = LoadPacksAsync(); }
            back.Visible = index > 0 && !finished && current != resultPage;
            next.Text = finished ? "Close" : current == actionsPage ? "Finish" : "Next";
            next.Enabled = (current != resultPage || finished) && !((current == healthPage || current == extrasPage) && healthBusy)
                && !(current == packsPage && packsGate.Loading);
            cancel.Visible = !finished;
            UpdateShield();
        }

        // the Finish button carries the Windows UAC shield when a selected fix will ask for administrator permission
        private void UpdateShield()
        {
            bool admin = !finished && pages[page] == actionsPage && SelectedFixes.Any(f => f.Admin);
            next.Image = admin ? shield : null;
            next.ImageAlign = ContentAlignment.MiddleLeft;
            next.TextImageRelation = TextImageRelation.ImageBeforeText;
            next.Width = admin ? 104 : 76;
            Place();
        }

        private void Go(int index) { if (index >= 0 && index < pages.Count) Show(index); }

        private async Task OnNext()
        {
            if (finished) { Close(); return; }
            if (pages[page] == signInPage && !ValidSignIn()) return;
            if (pages[page] == packsPage && !ConfirmPackRemoval()) return;
            if (pages[page] != actionsPage) { Go(page + 1); return; }
            // the actions page: run the steps (after a last word about a missing runtime)
            if (!ConfirmNoRuntime()) { Go(Math.Max(0, pages.IndexOf(healthPage))); return; }
            Go(pages.Count - 1);
            next.Enabled = false; back.Visible = false;
            cancel.Text = "Stop"; running = true; stopRequested = false; runCancel = new System.Threading.CancellationTokenSource();
            string choice = Choice, name = user.Text.Trim(), secret = password.Text;
            bool doAmple = startAmple.Checked, doHub = startHub.Checked && runtimeOk && hubPresent;
            StartPlan plan = StartPlan.For(webPresent, nativePresent, openInSerendipity.Checked, doAmple, mode);
            List<Fix> fixes = SelectedFixes;
            fixes.AddRange(PackFixes());
            fixes.AddRange(VlcFixes());
            VlcSettings vlcChosen = vlcPage != null ? VlcChosen() : null;
            await Task.Run(() => { SaveVlcSettings(vlcChosen); RunSteps(choice, name, secret, fixes, doAmple, doHub, plan); });
            finished = true;
            running = false; cancel.Text = "Cancel"; cancel.Enabled = true;
            Show(pages.Count - 1);
        }

        // Stop: the download that runs is cancelled, the steps that have not started are skipped; an administrator installer
        // that already runs has to finish
        private void RequestStop()
        {
            if (stopRequested) return;
            stopRequested = true; cancel.Enabled = false;
            try { runCancel.Cancel(); } catch (ObjectDisposedException) { /* finished meanwhile */ }
            Log("Stopping: pending steps are skipped. "
                + "A system installer that is already running cannot be interrupted safely and finishes first.");
        }

        private bool ValidSignIn()
        {
            if (!signInNew.Checked) return true;
            string problem = user.Text.Trim().Length == 0 ? "Type a user name." : password.Text.Length < 8 ? "The password needs at least 8 characters." : password.Text != again.Text ? "The two passwords differ." : null;
            if (problem != null) MessageBox.Show(this, problem, "AMPLE setup", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return problem == null;
        }

        // ---- the health check ----

        private async Task RunDoctorAsync()
        {
            if (healthBusy) return;
            healthBusy = true; next.Enabled = false; recheck.Enabled = false;
            healthBar.Visible = true; healthStatus.Text = "Looking at what AMPLE needs on this PC...";
            Dictionary<string, bool> before = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (CheckBox b in fixBoxes) before[((Fix)b.Tag).Key] = b.Checked;   // the last one wins when two boxes share a key
            List<Finding> findings = await Task.Run(() => ReadFindings());
            healthRows.SuspendLayout();
            healthRows.Controls.Clear();
            extraRows.SuspendLayout();
            extraRows.Controls.Clear();
            fixBoxes.Clear();
            healthReport.Clear();
            foreach (Finding f in findings) AddRow(f);
            foreach (CheckBox b in fixBoxes) { bool was; if (before.TryGetValue(((Fix)b.Tag).Key, out was)) b.Checked = was; }
            healthRows.ResumeLayout();
            extraRows.ResumeLayout();
            healthBar.Visible = false;
            recheck.Enabled = true;
            HashSet<string> nowOpen = new HashSet<string>(findings.Where(f => f.Level != "ok").Select(f => f.Name), StringComparer.Ordinal);
            if (lastOpen != null)
            {
                int resolved = lastOpen.Count(n => !nowOpen.Contains(n)), still = lastOpen.Count(n => nowOpen.Contains(n));
                string added = nowOpen.Count > still ? ", " + (nowOpen.Count - still) + " new" : "";
                results.AppendText("Health recheck: " + resolved + " resolved, " + still + " still open" + added + ".\r\n");
            }

            lastOpen = nowOpen;
            // the sound packs are optional downloads (and removals): they are not "things to look at"
            Func<Finding, bool> isPack = x => x.Name.StartsWith("sound pack:", StringComparison.Ordinal) || IsExtra(x);   // the extras have their own page
            int open = findings.Count(f => f.Level != "ok" && !isPack(f)), fixable = findings.Count(f => f.Level != "ok" && f.Fix != null && !isPack(f));
            int packs = findings.Count(isPack);
            string packNote = packs > 0 ? " Extras: optional, on the next page." : "";
            healthStatus.Text = (open == 0 ? "Everything AMPLE needs is in place." : open + " thing(s) to look at" + (fixable > 0 ? "; tick what AMPLE may fix for you." : ".")) + packNote;
            healthBusy = false;
            Show(page);
        }

        private List<Finding> ReadFindings()
        {
            List<Finding> list = new List<Finding>();
            try
            {
                string project = Directory.Exists(Path.Combine(home, "projects", "Welcome")) ? Path.Combine(home, "projects", "Welcome") : home;
                Directory.CreateDirectory(project);
                ProcessStartInfo start = new ProcessStartInfo(ample, "doctor \"" + project + "\" --env --assistant --json")
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8,
                };
                start.EnvironmentVariables["AMPLE_HOME"] = home;
                string json, errors; int exit;
                string timeout = ProcessRunner.Capture(start, 60000, out json, out errors, out exit);
                if (timeout != null) throw new Exception("the health check: " + timeout);
                if (json.Trim().Length == 0)
                {
                    string answerDetail = errors.Trim().Length > 0 ? ": " + errors.Trim() : "";
                    throw new Exception("the health check gave no answer (exit code " + exit + ")" + answerDetail);
                }

                foreach (object o in (object[])new JavaScriptSerializer().DeserializeObject(json))
                {
                    var d = (Dictionary<string, object>)o;
                    Finding f = new Finding { Level = Field(d, "level"), Name = Field(d, "name"), Detail = Field(d, "detail"), Hint = Field(d, "hint") };
                    if (d.ContainsKey("fix") && d["fix"] is Dictionary<string, object> fx)
                        f.Fix = new Fix
                        {
                            Kind = Field(fx, "kind"), Id = Field(fx, "id"), Title = Field(fx, "title"),
                            Scope = Field(fx, "scope").Length > 0 ? Field(fx, "scope") : null,
                            SizeMb = fx.ContainsKey("sizeMb") ? Convert.ToInt32(fx["sizeMb"]) : 0,
                            Admin = fx.ContainsKey("admin") && Convert.ToBoolean(fx["admin"]),
                            Preselect = fx.ContainsKey("preselect") && Convert.ToBoolean(fx["preselect"]),
                        };
                    // ffmpeg is how the web studio exports mp3; the Windows studio has its own encoder (LAME, next to it): without the web studio it is not a thing to fix
                    if (!webPresent && f.Name.StartsWith("ffmpeg", StringComparison.Ordinal)) continue;
                    list.Add(f);
                }
            }
            catch (Exception ex)
            {
                list.Add(new Finding
                {
                    Level = "missing", Name = "the check itself", Detail = "The check did not run: " + ex.Message,
                    Hint = "Press Recheck to try again, or continue: the other pages still work.",
                });
            }

            if (hubPresent || nativePresent) list.AddRange(RuntimeFindings());
            return list;
        }

        // The runtime the tray hub and Serendipity need. Missing: two ways to get it, pick one (the installed runtime needs administrator permission; the bundle does not and
        // lives in a folder next to the programs). Installed and a bundle too: the bundle is used first, so offer to update it or to remove it.
        private List<Finding> RuntimeFindings()
        {
            List<Finding> rows = new List<Finding>();
            string who = hubPresent && nativePresent ? "the tray hub and AMPLE Serendipity (the Windows studio)" : nativePresent ? "AMPLE Serendipity (the Windows studio)" : "the tray hub";
            if (!globalRuntimeOk && !bundlePresent)
            {
                rows.Add(new Finding
                {
                    Level = "missing", Name = ".NET 9 Desktop Runtime",
                    Detail = who + " need" + (hubPresent && nativePresent ? "" : "s") + " it and it is not installed. Choose one of the two ways below.",
                    Hint = "",
                    Fix = new Fix { Kind = "winget", Id = "Microsoft.DotNet.DesktopRuntime.9", Scope = "machine", Admin = true, SizeMb = 60, Title = "Install the .NET 9 Desktop Runtime for all users with winget" },
                });
                rows.Add(new Finding
                {
                    Level = "note", Name = "or without administrator permission", Detail = "a runtime bundle is kept in the AMPLE folder and used by AMPLE only", Hint = "",
                    Fix = new Fix { Kind = "pack", Id = "dotnet-runtime", SizeMb = 72, Title = "Download the .NET runtime bundle into the AMPLE folder" },
                });
            }
            else if (bundlePresent && !globalRuntimeOk)
            {
                rows.Add(new Finding { Level = "ok", Name = ".NET runtime bundle", Detail = "installed in the AMPLE folder: " + who + " use it", Hint = "" });
            }
            else if (bundlePresent)
            {
                rows.Add(new Finding
                {
                    Level = "note", Name = ".NET runtime bundle and .NET 9 Desktop Runtime",
                    Detail = "both are installed. " + who + " use the bundle in the AMPLE folder first. You can keep it, update it, or remove it and use the installed runtime.",
                    Hint = "",
                    Fix = new Fix { Kind = "pack", Id = "dotnet-runtime", SizeMb = 72, Title = "Update the .NET runtime bundle and keep using it" },
                });
                rows.Add(new Finding
                {
                    Level = "ok", Name = "remove the bundle", Detail = "frees about 170 MB", Hint = "",
                    Fix = new Fix { Kind = "pack-remove", Id = "dotnet-runtime", Title = "Remove the .NET runtime bundle (the installed runtime is used)" },
                });
            }

            return rows;
        }

        private static bool IsRuntimeFix(Fix fix)
        {
            return fix != null && (fix.Id == "dotnet-runtime" || fix.Id == "Microsoft.DotNet.DesktopRuntime.9");
        }

        // a runtime choice is one choice: ticking one of its boxes unticks the others
        private void KeepOneRuntimeChoice(CheckBox ticked)
        {
            if (!ticked.Checked) return;
            foreach (CheckBox other in fixBoxes)
                if (other != ticked && IsRuntimeFix((Fix)other.Tag)) other.Checked = false;
        }

        // Finish: no runtime and none chosen means Serendipity and the hub will not start; the person may still go on, or go back
        private bool ConfirmNoRuntime()
        {
            if ((!hubPresent && !nativePresent) || runtimeOk || SelectedFixes.Any(IsRuntimeFix)) return true;
            const string native = "AMPLE Serendipity (the Windows studio)";
            string who = hubPresent && nativePresent ? $"The tray hub and {native} cannot" : nativePresent ? $"{native} cannot" : "The tray hub cannot";
            return MessageBox.Show(this,
                who + " start without the .NET 9 Desktop Runtime, and none is installed or chosen.\r\n\r\n"
                + "Go back to choose how to get it (install it, or download the runtime bundle), or finish without it.\r\n\r\nFinish without a runtime?",
                "AMPLE setup", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }
        private static string Field(Dictionary<string, object> d, string key) { return d.ContainsKey(key) && d[key] != null ? Convert.ToString(d[key]) : string.Empty; }

        private void AddRow(Finding f)
        {
            Color colour = f.Level == "ok" ? Good : f.Level == "note" ? Warn : Bad;
            string glyph = f.Level == "ok" ? "✓" : f.Level == "note" ? "i" : "✕";
            string detail = f.Detail;
            bool choice = f.Fix != null && (f.Level != "ok" || f.Fix.Kind == "pack-remove");   // a sound pack that is installed offers its removal (unticked)
            // an extra that is installed says which version it is (the detail of the three is the version, or a short line with it); the other fine rows stay short
            bool extra = IsExtra(f);
            string text = f.Name + (detail.Length > 0 && (f.Level != "ok" || extra) ? ": " + detail : "")
                + (f.Hint.Length > 0 && f.Level != "ok" ? "\r\nHint: " + f.Hint : "");
            healthReport.AppendLine("[" + f.Level + "] " + text.Replace("\r\n", " | "));
            int textHeight = Math.Max(22, TextRenderer.MeasureText(text, Font, new Size(478, 0), TextFormatFlags.WordBreak).Height + 4);
            Panel row = new Panel { Width = 500, Height = textHeight + 2 + (choice ? 42 : 0), Margin = new Padding(0, 0, 0, 2) };
            row.Controls.Add(new Label { Text = glyph, ForeColor = colour, Font = new Font("Segoe UI Semibold", 10f), AutoSize = false, Size = new Size(20, 22), Location = new Point(0, 0) });
            row.Controls.Add(new Label
            {
                Text = text, ForeColor = Ink, AutoSize = false, UseMnemonic = false,
                Size = new Size(478, textHeight), Location = new Point(22, 1),
            });
            if (choice)
            {
                string size = f.Fix.SizeMb > 0 ? " (about " + f.Fix.SizeMb + " MB)" : "";
                CheckBox box = new CheckBox
                {
                    Text = f.Fix.Title + size + (f.Fix.Admin ? "  [needs administrator permission]" : ""),
                    Tag = f.Fix, AutoSize = false, Size = new Size(476, 40), Location = new Point(22, textHeight + 2),
                    CheckAlign = ContentAlignment.TopLeft, TextAlign = ContentAlignment.TopLeft,
                    ForeColor = f.Fix.Admin ? Warn : Ink,
                    Checked = (f.Fix.Kind == "pack" && f.Fix.Id == "soundfont") || f.Fix.Preselect,
                };
                box.CheckedChanged += (s, e) => UpdateShield();
                if (IsRuntimeFix(f.Fix)) box.CheckedChanged += (s, e) => KeepOneRuntimeChoice(box);
                fixBoxes.Add(box);
                row.Controls.Add(box);
            }

            (IsExtra(f) ? extraRows : healthRows).Controls.Add(row);
        }

        // ---- the steps, with live progress ----

        private void Say(string text) { Invoke((Action)(() => stepLabel.Text = text)); }

        private void Progress(int percent)
        {
            Invoke((Action)(() =>
            {
                if (percent < 0) { if (stepBar.Style != ProgressBarStyle.Marquee) { stepBar.Style = ProgressBarStyle.Marquee; stepBar.MarqueeAnimationSpeed = 30; } }
                else { if (stepBar.Style != ProgressBarStyle.Continuous) stepBar.Style = ProgressBarStyle.Continuous; stepBar.Value = Math.Max(0, Math.Min(100, percent)); }
            }));
        }

        private void Log(string line) { Invoke((Action)(() => results.AppendText(line + "\r\n"))); }

        private void RunSteps(string choice, string signInUser, string secret, List<Fix> fixes, bool doAmple, bool doHub, StartPlan plan)
        {
            bool wantLogin = loginOn;
            bool changeLogin = choice != "stored" || !loginOn;
            bool trayWanted = trayAtLogin.Checked, trayChange = hubPresent && webPresent && trayWanted != trayAtLoginWas;
            int total = (choice == "new" ? 1 : 0) + fixes.Count + (doAmple || doHub ? 1 : 0), done = 0;
            Func<string> counter = () => "Step " + (done + 1) + " of " + Math.Max(total, 1) + ": ";

            if (choice == "new")
            {
                Say(counter() + "storing the user name and password"); Progress(-1);
                string answer = RunAmple(ample, "auth set-password --user \"" + signInUser.Replace("\"", "") + "\"", secret + "\n" + secret + "\n", out int code);
                if (code == 0) { wantLogin = true; Log("OK  The user name and password for " + signInUser + " are stored."); }
                else Log("FAILED  The sign-in was not changed: " + answer.Trim());
                done++;
            }
            else wantLogin = choice == "stored";

            if (wantLogin != loginOn || choice == "new")
            {
                try { WriteLogin(wantLogin); Log("OK  Sign-in is " + (wantLogin ? "on." : "off.")); }
                catch (Exception ex) { Log("FAILED  The sign-in setting was not saved: " + ex.Message); }
            }

            // the fixes that need no administrator permission first, then the ones that do (one UAC prompt each)
            foreach (Fix fix in fixes.OrderBy(f => f.Admin))
            {
                if (stopRequested) { Log("SKIPPED  " + fix.Title + " (stopped by you)"); done++; continue; }
                string heading = counter() + (fix.Admin ? "(administrator permission) " : "") + fix.Title;
                Say(heading); Progress(fix.Kind == "pack" ? 0 : -1);
                Action<int, string> report = (percent, text) => { Progress(percent); Say(heading + "\r\n" + text); };
                string problem = fix.Admin
                    ? FixRunner.RunElevated(fix, report)
                    : FixRunner.Run(fix, ample, home, report, runCancel.Token);
                Log(problem == null ? "OK  " + fix.Title : "FAILED  " + fix.Title + ": " + problem);
                done++;
            }

            if (stopRequested && (doHub || doAmple))
            {
                Log("SKIPPED  " + (doAmple ? "Starting AMPLE" : "Starting the tray hub") + " (stopped by you).");
                doHub = doAmple = false;
            }
            if (doAmple && plan.Serendipity)
            {
                // without the web studio there is nothing for AMPLE to serve, and with both the person chose Serendipity: "open the studio" opens the Windows studio
                Say(counter() + "starting AMPLE Serendipity (the Windows studio)"); Progress(-1);
                if (!runtimeOk) Log("SKIPPED  Starting AMPLE Serendipity (the Windows studio): it needs the .NET 9 Desktop Runtime, which is not installed.");
                else
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo(Path.Combine(installFolder, "Ample.Serendipity.exe")) { UseShellExecute = false, WorkingDirectory = installFolder });
                        Log("OK  AMPLE Serendipity (the Windows studio) is starting.");
                    }
                    catch (Exception ex) { Log("FAILED  AMPLE Serendipity (the Windows studio) did not start: " + ex.Message); }
                }

                doAmple = false;
                done++;
            }

            if (doHub || doAmple)
            {
                Say(counter() + (doAmple ? (mode == "fresh" ? "starting AMPLE" : "restarting AMPLE") : "starting the tray hub")); Progress(-1);
                if (doHub)
                {
                    try
                    {
                        string arguments = doAmple ? (mode == "fresh" ? "--start-main --open-studio" : "--restart-main --open-studio") : plan.HubArgumentsWithoutBrowser ?? string.Empty;
                        Process hubProcess = Process.Start(new ProcessStartInfo(hubPath, arguments) { UseShellExecute = false });
                        if (hubProcess != null && hubProcess.WaitForExit(2000) && hubProcess.ExitCode != 0) throw new
                          InvalidOperationException("it ended at once (exit code " + hubProcess.ExitCode + ")");
                        Log("OK  The tray hub is running. Windows may keep its icon in the list behind the little arrow in the taskbar: drag it onto the taskbar to keep it in view"
                          + (doAmple ? ", and it " + (mode == "fresh" ? "starts" : "restarts") + " AMPLE and opens the studio." : "."));
                    }
                    catch (Exception ex) { Log("FAILED  The tray hub did not start: " + ex.Message); }
                }
                else
                {
                    try
                    {
                        string folder = Path.Combine(home, "projects", "Welcome");
                        Directory.CreateDirectory(folder);
                        string serveArguments = "serve --create --project \"" + folder + "\" --home \"" + home + "\"";
                        if (wantLogin) serveArguments += " --login";
                        ProcessStartInfo startInfo = new ProcessStartInfo(ample, serveArguments)
                        {
                            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
                        };
                        Process server = Process.Start(startInfo);
                        // the error text is read as it comes (an unread pipe would block a server that logs a lot); the server is not
                        // disposed here, it keeps running
                        StringBuilder serverErrors = new StringBuilder();
                        server.ErrorDataReceived += (sender, e) =>
                        {
                            if (e.Data != null) lock (serverErrors) serverErrors.AppendLine(e.Data);
                        };
                        server.BeginErrorReadLine();
                        // a server that fails to start (no project, port taken) exits within moments:
                        // a bounded wait reports that instead of a false success;
                        // a slow machine does not give a false failure (only an exit counts), at worst a late failure goes unseen
                        if (server.WaitForExit(6000))
                        {
                            server.WaitForExit();
                            string errors; lock (serverErrors) errors = serverErrors.ToString().Trim();
                            string stopped = "the server stopped at once (exit code " + server.ExitCode + ")";
                            throw new InvalidOperationException(stopped + (errors.Length > 0 ? ": " + errors : "."));
                        }

                        Log("OK  AMPLE started and the studio opens in your browser." + (mode == "fresh" ? string.Empty : " (A running AMPLE has to be stopped by you first: without the tray hub this setup cannot restart it.)"));
                    }
                    catch (Exception ex) { Log("FAILED  AMPLE did not start: " + ex.Message); }
                }

                done++;
            }

            if (trayChange)
            {
                string problem = SetTrayAtLogin(trayWanted);
                Log(problem == null ? "OK  The tray " + (trayWanted ? "starts" : "does not start") + " when you sign in." : "FAILED  " + problem);
            }

            if (done == 0 && !changeLogin && !trayChange) Log("Nothing was changed.");
            if (fixes.Any(f => f.Kind == "winget")) Log("A package that was just installed may need a new terminal before it is found.");
            Log(string.Empty);
            Log("You can run this setup again from the Start menu (AMPLE Tune-up).");
            Say("Done"); Progress(100);
        }

        // hub.json: the settings of the tray hub; this wizard only touches the sign-in field and keeps the others
        private string HubJson { get { return Path.Combine(home, "hub.json"); } }

        private bool ReadLogin()
        {
            try { return File.Exists(HubJson) && Regex.IsMatch(File.ReadAllText(HubJson), "\"mainLogin\"\\s*:\\s*true", RegexOptions.IgnoreCase); }
            catch (Exception) { return false; }
        }

        // The tray hub keeps its start at sign-in in this value (src/Ample.Hub/Program.cs RunKey and RunName: keep the two in
        // step). A hub.json that does not exist yet starts from
        // what the installer chose, which is whether the entry is there; when the registry cannot be read the answer is yes, as it was.
        private static bool StartAtLoginDefault()
        {
            try
            {
                const string runKey = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";
                using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(runKey, false))
                    return key != null && key.GetValue("AMPLE Hub") != null;
            }
            catch (Exception) { return true; }
        }

        // The switch writes both places that say "start the tray at sign-in": the Run value (RunEntryPolicy, the rule the hub uses too) and startAtLogin
        // in hub.json (the hub applies that one again at every start, so a value left there would undo the switch).
        private string SetTrayAtLogin(bool on)
        {
            try { WriteHubSettings(null, on); }
            catch (Exception ex) { return "The tray setting was not saved: " + ex.Message; }
            return Ample.Hub.Core.RunEntryPolicy.Apply(new RunEntryRegistry(), on, hubPath);
        }

        private void WriteLogin(bool on) { WriteHubSettings(on, null); }

        private void WriteHubSettings(bool? login, bool? startAtLogin)
        {
            Directory.CreateDirectory(home);
            using (System.Threading.Mutex gate = new System.Threading.Mutex(false, "Local\\AmpleHubSettings"))
            {
                bool owned = false;
                try { owned = gate.WaitOne(5000); } catch (System.Threading.AbandonedMutexException) { owned = true; }
                try
                {
                    string json = HubSettingsMerge.Merge(File.Exists(HubJson) ? File.ReadAllText(HubJson) : null, login,
                        text => new JavaScriptSerializer().DeserializeObject(text) as Dictionary<string, object>,
                        settings => new JavaScriptSerializer().Serialize(settings), StartAtLoginDefault(), startAtLogin);
                    string temporary = HubJson + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        File.WriteAllText(temporary, json, new UTF8Encoding(false));
                        if (File.Exists(HubJson)) File.Replace(temporary, HubJson, null);
                        else File.Move(temporary, HubJson);
                    }
                    catch (Exception)
                    {
                        try { if (File.Exists(temporary)) File.Delete(temporary); }
                        catch (Exception) { /* the next write uses a new name */ }
                        throw;
                    }
                }
                finally { if (owned) gate.ReleaseMutex(); }
            }
        }

        private static string RunAmple(string exe, string arguments, string input, out int code)
        {
            try
            {
                ProcessStartInfo start = new ProcessStartInfo(exe, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using (Process process = Process.Start(start))
                {
                    process.StandardInput.Write(input);
                    process.StandardInput.Close();
                    string text = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
                    process.WaitForExit();
                    code = process.ExitCode;
                    return text;
                }
            }
            catch (Exception ex) { code = -1; return ex.Message; }
        }
    }

    /// <summary>A flat button that stays readable when it is disabled (WinForms paints a disabled flat button dark grey on dark).</summary>
    internal sealed class ThemedButton : Button
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Enabled) { base.OnPaint(e); return; }
            e.Graphics.Clear(Color.FromArgb(30, 28, 46));
            using (Pen pen = new Pen(Color.FromArgb(70, 64, 104))) e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Color.FromArgb(150, 146, 176), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }
}
