using System;
using System.Diagnostics;
using System.IO;

namespace Ample.Setup
{
    /// <summary>
    /// What the elevated copy of the wizard (<c>--run-fix</c>, started with "runas") accepts. It runs with administrator rights on arguments that anyone who can
    /// start a program as this person can write, and the person only sees the Windows prompt, so it refuses anything but the few shapes the wizard itself makes:
    /// a known kind of fix with a plain id that needs those rights, and the name of a progress pipe (<see cref="ProgressPipe"/>).
    /// </summary>
    internal static class FixPolicy
    {
        /// <summary>The reason a fix is refused, or null when its kind, id and scope are the shapes the wizard makes.</summary>
        internal static string CheckFix(string kind, string id, string scope)
        {
            if (kind == "vlc-path") return id == "user" && string.IsNullOrEmpty(scope) ? null : "The VLC path fix takes no name.";
            if (kind == "vlc-system" || kind == "vlc-system-remove")
            {
                // the elevated copy of the plugin into a VLC: only the two shapes the wizard makes; the VLC folder comes from HKLM, never from the command line
                return (id == "vlc-x64" || id == "vlc-x86") && scope == "machine" ? null : "The VLC of the fix is not vlc-x64 or vlc-x86.";
            }

            if (kind != "pack" && kind != "pack-remove" && kind != "winget") return "Unknown kind of fix: " + kind;
            if (!IsPlainId(id)) return "The name of the fix is not a plain package name.";
            if (!string.IsNullOrEmpty(scope) && scope != "user" && scope != "machine") return "The scope of the fix is not user or machine.";
            return null;
        }

        /// <summary>A pack name or winget id: letters, digits, '.', '_' and '-', not starting with a symbol (never a space, a quote or an option such as "--x").</summary>
        internal static bool IsPlainId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 100 || !char.IsLetterOrDigit(id[0])) return false;
            foreach (char c in id)
            {
                bool letter = c < 128 && char.IsLetterOrDigit(c);
                if (!letter && c != '.' && c != '_' && c != '-') return false;
            }

            return true;
        }

        /// <summary>The one package that the wizard installs for all users.</summary>
        internal const string MachinePackage = "Microsoft.DotNet.DesktopRuntime.9";

        /// <summary>
        /// The reason the elevated copy refuses a fix, or null. It takes only what the wizard starts with administrator permission (security finding 179): the .NET
        /// runtime for all users and the copy of the plugin into a VLC. Everything else runs ample.exe, which lies in a folder that every program of this person can
        /// write, and needs no administrator.
        /// </summary>
        internal static string CheckElevated(string kind, string id, string scope)
        {
            string refused = CheckFix(kind, id, scope);
            if (refused != null) return refused;
            if (kind == "vlc-system" || kind == "vlc-system-remove") return null;
            return kind == "winget" && scope == "machine" && id == MachinePackage ? null : "This step does not run with administrator permission.";
        }

        /// <summary>
        /// The winget.exe of Windows itself: in the package folder of the App Installer under Program Files\WindowsApps, which only Windows can write. The winget.exe
        /// that PATH gives lies in the folder of the person, so the elevated copy never starts that one. The newest version for this processor, or null.
        /// </summary>
        /// <param name="windowsApps">The WindowsApps folder.</param>
        /// <param name="processor">The processor in a package name: x64, arm64 or x86.</param>
        internal static string SystemWinget(string windowsApps, string processor)
        {
            const string Prefix = "Microsoft.DesktopAppInstaller_";
            string suffix = "_" + processor + "__8wekyb3d8bbwe", best = null;
            Version newest = null;
            foreach (string folder in Directory.GetDirectories(windowsApps, Prefix + "*"))
            {
                string name = Path.GetFileName(folder);
                Version version;
                if (!name.StartsWith(Prefix, StringComparison.Ordinal) || !name.EndsWith(suffix, StringComparison.Ordinal) || name.Length <= Prefix.Length + suffix.Length
                    || !Version.TryParse(name.Substring(Prefix.Length, name.Length - Prefix.Length - suffix.Length), out version)) continue;
                string program = Path.Combine(folder, "winget.exe");
                if ((newest != null && version <= newest) || !File.Exists(program)) continue;
                newest = version;
                best = program;
            }

            return best;
        }

        /// <summary>
        /// Gives a program that starts with administrator rights only the variables of Windows itself. The others come from the account of the person, where every
        /// program can set them, and a program may load what one names. A precaution: vlc-cache-gen of VLC 3.0.24 does not look at VLC_PLUGIN_PATH.
        /// </summary>
        /// <param name="start">The program.</param>
        internal static void UseCleanEnvironment(ProcessStartInfo start)
        {
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows), system = Environment.SystemDirectory;
            start.EnvironmentVariables.Clear();
            start.EnvironmentVariables["SystemRoot"] = windows;
            start.EnvironmentVariables["windir"] = windows;
            start.EnvironmentVariables["PATH"] = system + Path.PathSeparator + windows;
            start.EnvironmentVariables["TEMP"] = Path.Combine(windows, "Temp");
            start.EnvironmentVariables["TMP"] = Path.Combine(windows, "Temp");
        }

        /// <summary>
        /// The arguments of winget for one package. The source is always the one of Microsoft with checked packages: without it winget also looks in the Store and
        /// in every source that was added on this PC.
        /// </summary>
        internal static string WingetArguments(string id, string scope)
        {
            return "install --id " + id + " --exact --source winget --scope " + scope
                + " --silent --disable-interactivity --accept-package-agreements --accept-source-agreements";
        }
    }
}
