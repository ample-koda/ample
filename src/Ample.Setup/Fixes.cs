using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Ample.Setup
{
    /// <summary>A fix the wizard can run: a pack that ample fetches itself, or a package installed with winget.</summary>
    internal sealed class Fix
    {
        internal string Kind;      // "pack" (download), "pack-remove" (take an installed sound pack away), "winget", "vlc-path", "vlc-system" or "vlc-system-remove"
        internal string Id;        // the pack name or the winget package id
        internal string Title;
        internal string Scope;     // winget: "user" or "machine"
        internal int SizeMb;
        internal bool Admin;       // needs administrator permission (a UAC prompt)
        internal bool Preselect;   // the check ticks it for the person (an update of koda-browser that AMPLE itself made out of date); never set for an optional first download

        /// <summary>The form that is passed to the elevated copy of the wizard.</summary>
        internal string Key { get { return Kind + "|" + Id + "|" + (Scope ?? ""); } }

        internal static Fix FromKey(string key)
        {
            string[] p = key.Split('|');
            return new Fix { Kind = p[0], Id = p.Length > 1 ? p[1] : "", Scope = p.Length > 2 && p[2].Length > 0 ? p[2] : null, Admin = p.Length > 2 && p[2] == "machine" };
        }
    }

    /// <summary>What the doctor found.</summary>
    internal sealed class Finding
    {
        internal string Level;     // ok, note, missing
        internal string Name;
        internal string Detail;
        internal string Hint;
        internal Fix Fix;
    }

    /// <summary>Runs the fixes. Progress is reported as (percent or -1 when unknown, text).</summary>
    internal static class FixRunner
    {
        internal const int ErrorCancelledByUser = 1223;
        private const int WingetNothingToDo = -1978335189;   // 0x8A15002B: already installed and up to date

        /// <summary>Runs one fix in this process. Returns null when it worked, else the reason.</summary>
        internal static string Run(
            Fix fix, string ample, string home, Action<int, string> report, CancellationToken cancel = default(CancellationToken))
        {
            string refused = FixPolicy.CheckFix(fix.Kind, fix.Id, fix.Scope);
            if (refused != null) return refused;
            try
            {
                if (fix.Kind == "pack") return RunPack(fix, ample, home, report, cancel);
                if (fix.Kind == "pack-remove") return RunPackRemove(fix, ample, home);
                if (fix.Kind == "winget") return RunWinget(fix, report);
                string wizardFolder = AppDomain.CurrentDomain.BaseDirectory;
                if (fix.Kind == "vlc-path")
                {
                    string root = VlcPlugin.PluginRoot(wizardFolder);
                    if (root == null) return "The VLC plugin is not part of this AMPLE installation.";
                    VlcPlugin.Repair(root);
                    return null;
                }

                if (fix.Kind == "vlc-system") return VlcPlugin.InstallSystem(fix.Id.Substring(4), wizardFolder, report);
                if (fix.Kind == "vlc-system-remove") return VlcPlugin.RemoveSystem(fix.Id.Substring(4), report);
                return "Unknown kind of fix: " + fix.Kind;
            }
            catch (Win32Exception ex) when (fix.Kind == "winget") { return "winget was not found (it comes with the App Installer of Windows 10 and 11): " + ex.Message; }
            catch (Exception ex) { return ex.Message; }
        }

        private static string RunPack(Fix fix, string ample, string home, Action<int, string> report, CancellationToken cancel)
        {
            ProcessStartInfo start = new ProcessStartInfo(ample, "packs install " + fix.Id + " --progress --home \"" + home + "\"")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8,
            };
            string last = null;
            using (Process process = Process.Start(start))
            using (cancel.Register(() => { try { if (!process.HasExited) process.Kill(); } catch (Exception) { /* already gone */ } }))
            {
                process.ErrorDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) last = e.Data; };
                process.BeginErrorReadLine();
                string line;
                while ((line = process.StandardOutput.ReadLine()) != null)
                {
                    if (!line.StartsWith("progress ", StringComparison.Ordinal)) { if (line.Trim().Length > 0) last = line.Trim(); continue; }
                    string rest = line.Substring(9);
                    int space = rest.IndexOf(' ');
                    int percent;
                    if (space > 0 && int.TryParse(rest.Substring(0, space), out percent)) report(percent, rest.Substring(space + 1));
                }

                process.WaitForExit();
                return PackOutcome.Describe(cancel.IsCancellationRequested, process.ExitCode, last);
            }
        }

        // removes an installed sound pack: ample deletes only that pack's folder in the audio-packs folder of this user
        private static string RunPackRemove(Fix fix, string ample, string home)
        {
            ProcessStartInfo start = new ProcessStartInfo(ample, "packs remove " + fix.Id + " --home \"" + home + "\"")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8,
            };
            using (Process process = Process.Start(start))
            {
                string text = process.StandardOutput.ReadToEnd();
                string error = process.StandardError.ReadToEnd();
                process.WaitForExit();
                return process.ExitCode == 0 ? null : ((error + " " + text).Trim().Length > 0 ? (error + " " + text).Trim() : "ample stopped with exit code " + process.ExitCode + ".");
            }
        }

        // with administrator rights: only the winget of Windows, by its full path (security finding 179); PATH leads to a folder of the person
        private static string ElevatedWinget()
        {
            string processor = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITEW6432") ?? Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") ?? "AMD64";
            processor = processor.ToUpperInvariant() == "ARM64" ? "arm64" : processor.ToUpperInvariant() == "X86" ? "x86" : "x64";
            string apps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
            string found = Directory.Exists(apps) ? FixPolicy.SystemWinget(apps, processor) : null;
            string problem = found == null ? null : TrustedPlace.Problem(found, false);
            if (problem != null) throw new UnauthorizedAccessException("The winget of Windows was not started: " + problem + ".");
            return found;
        }

        private static string RunWinget(Fix fix, Action<int, string> report)
        {
            string scope = string.IsNullOrEmpty(fix.Scope) ? "user" : fix.Scope;
            string winget = ProcessRunner.IsElevated() ? ElevatedWinget() : ProcessRunner.OnPath("winget.exe");
            if (winget == null) return "The winget of Windows was not found. Install the .NET 9 Desktop Runtime from dotnet.microsoft.com, or choose the runtime bundle.";
            ProcessStartInfo start = new ProcessStartInfo(winget, FixPolicy.WingetArguments(fix.Id, scope))
            {
                WorkingDirectory = Environment.SystemDirectory,
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8,
            };
            string last = null;
            using (Process process = Process.Start(start))
            {
                process.ErrorDataReceived += (s, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) last = e.Data.Trim(); };
                process.BeginErrorReadLine();
                StringBuilder current = new StringBuilder();
                int c;
                while ((c = process.StandardOutput.Read()) >= 0)
                {
                    if (c == '\r' || c == '\n')
                    {
                        string text = current.ToString().Trim();
                        current.Clear();
                        // winget draws its own bars and spinners: keep only the lines that say something
                        if (text.Length > 3 && !text.StartsWith("-", StringComparison.Ordinal) && !text.StartsWith("\\", StringComparison.Ordinal) && !text.StartsWith("|", StringComparison.Ordinal) && !text.StartsWith("/", StringComparison.Ordinal)) { last = text; report(-1, text); }
                    }
                    else current.Append((char)c);
                }

                process.WaitForExit();
                if (process.ExitCode == 0 || process.ExitCode == WingetNothingToDo) return null;
                return (last ?? "winget stopped") + " (winget exit code " + process.ExitCode + ")";
            }
        }

        /// <summary>
        /// Runs one fix in an elevated copy of this program (the Windows UAC prompt appears here) and shows the progress it tells through a pipe.
        /// Returns null when it worked, else the reason (also when the person did not give permission).
        /// </summary>
        internal static string RunElevated(Fix fix, Action<int, string> report)
        {
            string pipe = ProgressPipe.NewName(), error = null;
            using (CancellationTokenSource stop = new CancellationTokenSource())
            {
                Task listening = ProgressPipe.Listen(pipe, line =>
                {
                    if (line.StartsWith("error ", StringComparison.Ordinal)) { error = line.Substring(6); return; }
                    if (!line.StartsWith("progress ", StringComparison.Ordinal)) return;
                    string rest = line.Substring(9);
                    int space = rest.IndexOf(' ');
                    int percent;
                    if (space > 0 && int.TryParse(rest.Substring(0, space), out percent)) report(Math.Max(-1, Math.Min(100, percent)), rest.Substring(space + 1));
                }, stop.Token);
                try
                {
                    ProcessStartInfo start = new ProcessStartInfo(Application.ExecutablePath, "--run-fix \"" + fix.Key + "\" --progress-pipe " + pipe)
                    {
                        // security-ok: the elevated copy of this wizard itself; FixPolicy checks every argument it accepts
                        UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
                    };
                    using (Process process = Process.Start(start))
                    {
                        process.WaitForExit();
                        listening.Wait(2000);   // the last lines are still in the pipe
                        return process.ExitCode == 0 ? null : (error ?? "The step did not finish (exit code " + process.ExitCode + ").");
                    }
                }
                catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelledByUser) { return "Administrator permission was not given, so this step was skipped."; }
                finally
                {
                    stop.Cancel();
                    listening.Wait(2000);
                }
            }
        }

        /// <summary>The elevated copy: runs one fix and tells its progress to the wizard that started it.</summary>
        internal static int RunChild(string key, string pipe)
        {
            // this copy runs with administrator rights: it takes only the shapes the wizard makes (see FixPolicy), never a program or a file named on the command line
            Fix fix = Fix.FromKey(key);
            if (FixPolicy.CheckElevated(fix.Kind, fix.Id, fix.Scope) != null || !ProgressPipe.IsName(pipe)) return 3;
            using (ProgressPipe.Writer writer = new ProgressPipe.Writer(pipe))
            {
                string problem = Run(fix, null, null, (percent, text) => writer.Line("progress " + percent + " " + text));   // no ample.exe: nothing that CheckElevated lets through starts it
                if (problem == null) return 0;
                writer.Line("error " + problem);
                return 1;
            }
        }
    }
}
