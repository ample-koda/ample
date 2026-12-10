using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Win32;
using WixToolset.Dtf.WindowsInstaller;

namespace Ample.Msi
{
    /// <summary>
    /// Deferred custom action: runs "ample.exe packs install &lt;pack&gt; --progress" as the person who installs and passes what ample reports
    /// ("progress &lt;percent or -1&gt; &lt;text&gt;") to the wizard: the text goes to the action-data line, the percent moves the progress bar.
    /// CustomActionData: "&lt;path of ample.exe&gt;|&lt;pack&gt;|&lt;AMPLE home or empty&gt;". A failure never fails the install (the action is scheduled with Return="ignore").
    /// </summary>
    public static class AmpleCa
    {
        // The download gets the whole bar to itself: it is reset to 0 at the start and fills to 100 percent.
        private const int Ticks = 1000;

        [CustomAction]
        public static ActionResult RunAmplePack(Session session)
        {
            string[] parts = session.CustomActionData.ToString().Split('|');
            if (parts.Length < 2) return ActionResult.Success;
            string exe = parts[0], pack = parts[1], home = parts.Length > 2 ? parts[2] : "";
            string lastError = null;
            try
            {
                session.Log("AmpleCa: " + exe + " packs install " + pack);
                session.Message(InstallMessage.Progress, new Record(0, Ticks, 0, 0));   // reset: the bar starts again from zero for this download
                Say(session, "Starting " + pack + "...");
                StringBuilder arguments = new StringBuilder("packs install " + pack + " --progress");
                if (home.Length > 0) arguments.Append(" --home \"").Append(home).Append('"');
                ProcessStartInfo start = new ProcessStartInfo(exe, arguments.ToString())
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                };
                int done = 0;
                using (Process process = Process.Start(start))
                {
                    process.ErrorDataReceived += (s, e) => { if (e.Data != null) { session.Log("AmpleCa stderr: " + e.Data); if (e.Data.Trim().Length > 0) lastError = e.Data.Trim(); } };
                    process.BeginErrorReadLine();
                    string line;
                    while ((line = process.StandardOutput.ReadLine()) != null)
                    {
                        if (!line.StartsWith("progress ", StringComparison.Ordinal))
                        {
                            session.Log("AmpleCa: " + line);   // the normal lines of ample go to the log only
                            continue;
                        }

                        string rest = line.Substring(9);
                        int space = rest.IndexOf(' ');
                        int percent;
                        if (space <= 0 || !int.TryParse(rest.Substring(0, space), NumberStyles.Integer, CultureInfo.InvariantCulture, out percent)) continue;
                        MessageResult result = Say(session, rest.Substring(space + 1));
                        if (percent >= 0)
                        {
                            int target = Math.Min(Ticks, percent * Ticks / 100);
                            if (target > done)
                            {
                                session.Message(InstallMessage.Progress, new Record(2, target - done, 0));
                                done = target;
                            }
                        }

                        if (result == MessageResult.Cancel)
                        {
                            try { process.Kill(); } catch (InvalidOperationException) { }
                            session.Log("AmpleCa: cancelled by the person");
                            Record(session, pack, "skipped", "cancelled during the install");
                            return ActionResult.UserExit;
                        }
                    }

                    process.WaitForExit();
                    if (done < Ticks) session.Message(InstallMessage.Progress, new Record(2, Ticks - done, 0));
                    session.Log("AmpleCa: ample exited with " + process.ExitCode);
                    if (process.ExitCode != 0)
                    {
                        Say(session, "Could not install " + pack + " (the install goes on; run ample doctor later).");
                        Record(session, pack, "failed", lastError ?? ("ample exited with " + process.ExitCode));
                    }
                    else
                    {
                        Record(session, pack, "installed", "");
                    }
                }
            }
            catch (Exception ex)
            {
                session.Log("AmpleCa: " + ex.Message);   // never fail the install for an optional download
                Record(session, pack, "failed", ex.Message);
            }

            return ActionResult.Success;
        }

        /// <summary>
        /// Deferred custom action at an uninstall (not at an update): runs "ample.exe packs remove dotnet-runtime", which deletes the runtime bundle (the folder runtime
        /// next to ample.exe; the Tune-up put it there, so the package does not own it). ample removes only a folder with that name that holds a bundle.json, never a link.
        /// CustomActionData: the path of ample.exe, which is made by the package itself. A failure never fails the uninstall (Return="ignore").
        /// </summary>
        [CustomAction]
        public static ActionResult RemoveRuntimeBundle(Session session)
        {
            string exe = session.CustomActionData.ToString().Trim();
            try
            {
                if (exe.Length == 0 || !string.Equals(Path.GetFileName(exe), "ample.exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(exe)) return ActionResult.Success;
                ProcessStartInfo start = new ProcessStartInfo(exe, "packs remove dotnet-runtime") { StandardOutputEncoding = Encoding.UTF8 };
                BoundedProcess.Result result = BoundedProcess.Run(start, 60000);   // a hung ample.exe is stopped after 60 seconds, with what it started
                if (result.TimedOut) session.Log("AmpleCa: packs remove dotnet-runtime did not finish in 60 seconds and was stopped");
                session.Log("AmpleCa: packs remove dotnet-runtime: " + (result.Output + " " + result.Error).Trim());
            }
            catch (Exception ex)
            {
                session.Log("AmpleCa: the runtime bundle could not be removed: " + ex.Message);   // never fail an uninstall for a leftover folder
            }

            return ActionResult.Success;
        }

        /// <summary>
        /// Keeps the result of an optional extra for the person who installs (installed, failed or skipped) in Ample\install-extras.txt of the local application data,
        /// one line per extra, so the Tune-up can say what is missing and offer to try again. A silent install writes it too; the log has the same words.
        /// </summary>
        private static void Record(Session session, string pack, string state, string message)
        {
            try
            {
                string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ample");
                Directory.CreateDirectory(folder);
                string file = Path.Combine(folder, "install-extras.txt");
                System.Collections.Generic.List<string> lines = new System.Collections.Generic.List<string>();
                if (File.Exists(file))
                {
                    foreach (string line in File.ReadAllLines(file, Encoding.UTF8)) if (!line.StartsWith(pack + "\t", StringComparison.Ordinal)) lines.Add(line);
                }

                string clean = (message ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
                lines.Add(pack + "\t" + state + "\t" + clean);
                File.WriteAllLines(file, lines, new UTF8Encoding(false));
                session.Log("AmpleCa: " + pack + " " + state + (clean.Length > 0 ? " (" + clean + ")" : ""));
            }
            catch (Exception ex)
            {
                session.Log("AmpleCa: the result of " + pack + " could not be kept: " + ex.Message);
            }
        }

        /// <summary>
        /// Immediate custom action: sets HUB_RUNTIME to "ok" when the .NET 9 (or newer) Desktop Runtime is installed, else "missing". The tray hub is a small
        /// framework-dependent program that needs it. Looks at the registry of the shared framework, then at the folder of the shared runtimes,
        /// then at the runtime bundle next to the programs (INSTALLFOLDER\runtime\bundle.json).
        /// </summary>
        [CustomAction]
        public static ActionResult DetectDesktopRuntime(Session session)
        {
            bool ok = false;
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey key = baseKey.OpenSubKey(@"SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App", false))
                {
                    if (key != null) foreach (string name in key.GetValueNames()) ok |= IsNine(name);
                }

                if (!ok)
                {
                    string programFiles = Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                    string shared = Path.Combine(programFiles, "dotnet", "shared", "Microsoft.WindowsDesktop.App");
                    if (Directory.Exists(shared)) foreach (string dir in Directory.GetDirectories(shared)) ok |= IsNine(Path.GetFileName(dir));
                }

                if (!ok)
                {
                    // the runtime bundle: the folder "runtime" with a bundle.json next to the programs (made by "ample packs install dotnet-runtime"), which Serendipity and the hub
                    // search before the installed .NET; Ample.Setup counts it the same way, so an update of an install that has the bundle does not say that the runtime is missing
                    string installFolder = session["INSTALLFOLDER"];
                    if (!string.IsNullOrEmpty(installFolder) && File.Exists(Path.Combine(installFolder, "runtime", "bundle.json"))) ok = true;
                }
            }
            catch (Exception ex)
            {
                session.Log("AmpleCa: runtime detection failed: " + ex.Message);   // unknown counts as missing: the wizard then says how to get it
            }

            session["HUB_RUNTIME"] = ok ? "ok" : "missing";
            session.Log("AmpleCa: HUB_RUNTIME=" + session["HUB_RUNTIME"]);
            return ActionResult.Success;
        }

        private static bool IsNine(string version)
        {
            Version parsed;
            // the hub is built for net9.0-windows: the default host policy binds only to a runtime of major 9, not to a newer one
            return Version.TryParse(version.Split('-')[0], out parsed) && parsed.Major == 9;
        }

        private static MessageResult Say(Session session, string text)
        {
            // an action-start message replaces the status line of the standard progress screen
            return session.Message(InstallMessage.ActionStart, new Record("AmplePack", text, ""));
        }
    }
}
