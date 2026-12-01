// This file is compiled for the MSI custom action (.NET Framework 4.7.2, no implicit usings, block-scoped namespace) and by the test project: the style rules of the tests do not apply.
#nullable disable
#pragma warning disable IDE0005, IDE0161
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace Ample.Msi
{
    /// <summary>
    /// Runs a program with a time limit and gives what it printed. Both output streams are read while the program runs (reading one to the end before the other can
    /// deadlock when the program fills the pipe of the one that is not read), and the wait has the limit: a plain ReadToEnd before WaitForExit never reaches it when the
    /// program hangs. When the time is up the program and the programs it started are stopped. No reference to Windows Installer, so a test project can compile this file.
    /// </summary>
    internal static class BoundedProcess
    {
        internal sealed class Result
        {
            public bool TimedOut;
            public int ExitCode;
            public string Output = string.Empty;
            public string Error = string.Empty;
        }

        /// <summary>Starts the program (the redirects are set here) and waits at most <paramref name="milliseconds"/>.</summary>
        internal static Result Run(ProcessStartInfo start, int milliseconds)
        {
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;
            using (Process process = Process.Start(start))
            {
                Task<string> output = process.StandardOutput.ReadToEndAsync();
                Task<string> error = process.StandardError.ReadToEndAsync();
                Result result = new Result();
                if (process.WaitForExit(milliseconds))
                {
                    process.WaitForExit();   // the streams are complete now
                    result.ExitCode = process.ExitCode;
                }
                else
                {
                    result.TimedOut = true;
                    KillTree(process);
                }

                // a program that was started by the stopped one can still hold a pipe: do not wait for it for ever
                if (Task.WaitAll(new Task[] { output, error }, 5000))
                {
                    result.Output = output.Result;
                    result.Error = error.Result;
                }

                return result;
            }
        }

        private static void KillTree(Process process)
        {
            try
            {
                string taskkill = Path.Combine(Environment.SystemDirectory, "taskkill.exe");
                ProcessStartInfo kill = new ProcessStartInfo(taskkill, "/PID " + process.Id + " /T /F") { UseShellExecute = false, CreateNoWindow = true };
                using (Process killer = Process.Start(kill)) { killer.WaitForExit(10000); }
            }
            catch (Exception) { /* fall through to the plain kill */ }

            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { /* it ended meanwhile */ }
            process.WaitForExit(5000);
        }
    }
}
