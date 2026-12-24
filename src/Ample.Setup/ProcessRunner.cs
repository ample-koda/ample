using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace Ample.Setup
{
    /// <summary>Runs a child process with both output streams drained at the same time and a real deadline.</summary>
    internal static class ProcessRunner
    {
        /// <summary>
        /// The full path of a program in a folder of PATH, never in the working folder (security finding 157). The twin of ProgramSearch.Full of
        /// Ample.Core.Abstractions, which this program of the old .NET Framework cannot use.
        /// </summary>
        internal static string OnPath(string file)
        {
            foreach (string entry in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
            {
                string folder = entry.Trim().Trim('"');
                bool full = folder.Length > 2 && ((folder[1] == ':' && (folder[2] == '\\' || folder[2] == '/')) || folder.StartsWith("\\\\", StringComparison.Ordinal));
                if (!full || folder.IndexOfAny(Path.GetInvalidPathChars()) >= 0) continue;
                string candidate = Path.Combine(folder, file);   // security-ok: a folder of the PATH of the machine and a constant name
                if (File.Exists(candidate)) return candidate;
            }

            throw new Win32Exception(2, file + " was not found in a folder of PATH.");
        }

        /// <summary>True when this program runs with administrator rights.</summary>
        internal static bool IsElevated()
        {
            using (System.Security.Principal.WindowsIdentity me = System.Security.Principal.WindowsIdentity.GetCurrent())
            {
                return new System.Security.Principal.WindowsPrincipal(me).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
        }

        /// <summary>
        /// Returns null when the child finished in time, else the reason (a timeout kills the child). The exit code is in
        /// <paramref name="code"/>.
        /// </summary>
        internal static string Capture(ProcessStartInfo start, int timeoutMs, out string stdout, out string stderr, out int code)
        {
            stdout = string.Empty; stderr = string.Empty; code = -1;
            using (Process process = Process.Start(start))
            {
                Task<string> outTask = process.StandardOutput.ReadToEndAsync();
                Task<string> errTask = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(timeoutMs))
                {
                    try { process.Kill(); } catch (Exception) { /* it may have just ended */ }
                    return "it did not finish within " + (timeoutMs / 1000) + " seconds and was stopped";
                }

                process.WaitForExit();
                Task.WaitAll(new Task[] { outTask, errTask }, 5000);
                stdout = outTask.IsCompleted ? outTask.Result : string.Empty;
                stderr = errTask.IsCompleted ? errTask.Result : string.Empty;
                code = process.ExitCode;
                return null;
            }
        }
    }
}
