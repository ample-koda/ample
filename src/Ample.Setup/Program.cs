using System;
using System.Windows.Forms;

namespace Ample.Setup
{
    /// <summary>
    /// The setup wizard of AMPLE. Arguments: <c>--mode fresh|update|reconfigure</c> (default fresh; reconfigure is what the Start menu entry and the tray hub start)
    /// and <c>--runtime ok|missing</c> (whether the .NET 9 Desktop Runtime that the tray hub needs is installed; default: look for it).
    /// <c>--run-fix</c> is the elevated copy that runs one fix that needs administrator permission (it has no window).
    /// </summary>
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string fix = ValueOf(args, "--run-fix");
            if (fix != null) return FixRunner.RunChild(fix, ValueOf(args, "--progress-pipe"));

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string mode = ValueOf(args, "--mode") ?? "fresh";
            if (mode != "update" && mode != "reconfigure") mode = "fresh";
            string runtime = ValueOf(args, "--runtime");
            Wizard wizard = new Wizard(mode, runtime != "missing" && (runtime != null || RuntimeLooksInstalled()));
            // --shot <png> [--page health|extras|packs|actions|signin|vlc] [--height N]: draws one page of the wizard into a picture and ends
            // (for the documentation and for looking at a change without a person clicking through)
            string shot = ValueOf(args, "--shot");
            if (shot != null)
            {
                // drawn off the screen, never activated and not in the taskbar: a picture must not take the focus of the person's window
                wizard.Quiet = true;
                wizard.ShowInTaskbar = false;
                wizard.StartPosition = FormStartPosition.Manual;
                wizard.Location = new System.Drawing.Point(-32000, -32000);
                if (int.TryParse(ValueOf(args, "--height"), out int height)) wizard.UseHeight(height);
                wizard.Shown += (s, e) => wizard.CaptureAndClose(shot, ValueOf(args, "--page") ?? "packs", int.Parse(ValueOf(args, "--scroll") ?? "0"));
            }

            Application.Run(wizard);
            return 0;
        }

        // started from the Start menu there is no --runtime: look for the .NET 9 (or newer) desktop runtime the same way the installer does
        private static bool RuntimeLooksInstalled()
        {
            try
            {
                string programFiles = Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                string shared = System.IO.Path.Combine(programFiles, "dotnet", "shared", "Microsoft.WindowsDesktop.App");
                if (!System.IO.Directory.Exists(shared)) return false;
                foreach (string dir in System.IO.Directory.GetDirectories(shared))
                {
                    Version v;
                    if (Version.TryParse(System.IO.Path.GetFileName(dir).Split('-')[0], out v) && v.Major == 9) return true;   // the hub binds to major 9 only (net9.0-windows, no roll-forward)
                }
            }
            catch (Exception) { /* unknown counts as missing */ }
            return false;
        }

        private static string ValueOf(string[] args, string name)
        {
            int at = Array.IndexOf(args, name);
            return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
        }
    }
}
