using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace Ample.Setup
{
    /// <summary>An installed VLC that the registry of this machine names.</summary>
    internal sealed class VlcInstall
    {
        internal string Arch;      // x64 or x86 (the machine type of vlc.exe)
        internal string Folder;    // the folder of vlc.exe
        internal string Version;   // the file version of vlc.exe
        internal int Major;

        /// <summary>Gets the plugin build that fits this VLC (vlc3-x64, vlc3-x86, vlc4-x64), or null when there is none.</summary>
        internal string Target
        {
            get
            {
                if (Major == 3 && Arch == "x64") return "vlc3-x64";
                if (Major == 3 && Arch == "x86") return "vlc3-x86";
                if (Major == 4 && Arch == "x64") return "vlc4-x64";
                return null;
            }
        }

        /// <summary>Gets the id of the system-wide fix of this VLC (vlc-x64, vlc-x86).</summary>
        internal string FixId { get { return "vlc-" + Arch; } }
    }

    /// <summary>The settings of the plugin that the host reads (vlc-plugin.json in the AMPLE data folder; VLC's own preferences win over them).</summary>
    internal sealed class VlcSettings
    {
        internal static readonly string[] Modes = { "quick", "exact", "dynamic", "song" };
        internal string Mode = "quick";
        internal int PrebufferSeconds;
        internal int CacheMegabytes = 4096;
        internal int KeepAliveMinutes = 5;

        internal static string FileIn(string home) { return Path.Combine(home, "vlc-plugin.json"); }

        /// <summary>Reads the file as the host does (VlcPluginSettings.Parse): a missing or broken file, or a value out of range or not whole, gives the default.</summary>
        internal static VlcSettings Load(string home)
        {
            VlcSettings s = new VlcSettings();
            try
            {
                FileInfo file = new FileInfo(FileIn(home));
                if (!file.Exists || file.Length > 65536) return s;
                var json = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(file.FullName, Encoding.UTF8)) as Dictionary<string, object>;
                if (json == null) return s;
                object v;
                if (json.TryGetValue("mode", out v) && v is string m && Array.IndexOf(Modes, m) >= 0) s.Mode = m;
                s.PrebufferSeconds = Number(json, "prebufferSeconds", 0, 60, s.PrebufferSeconds);
                long cache = Number(json, "cacheMegabytes", 64, 1 << 20, s.CacheMegabytes);
                s.CacheMegabytes = (int)cache;
                s.KeepAliveMinutes = Number(json, "keepAliveMinutes", 0, 120, s.KeepAliveMinutes);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException)
            {
                // the defaults
            }

            return s;
        }

        private static int Number(Dictionary<string, object> json, string key, int min, int max, int fallback)
        {
            object v;
            if (!json.TryGetValue(key, out v) || v == null) return fallback;
            double d;
            if (v is int i) d = i;
            else if (v is long l) d = l;
            else if (v is decimal m) d = (double)m;
            else if (v is double x) d = x;
            else return fallback;
            return d >= min && d <= max && d == Math.Floor(d) ? (int)d : fallback;
        }

        internal string ToJson()
        {
            return string.Format(CultureInfo.InvariantCulture, "{{\"mode\":\"{0}\",\"prebufferSeconds\":{1},\"cacheMegabytes\":{2},\"keepAliveMinutes\":{3}}}\n",
                Mode, PrebufferSeconds, CacheMegabytes, KeepAliveMinutes);
        }

        /// <summary>Writes the file through a temporary file in the same folder: a random name, created exclusively, removed on failure.</summary>
        internal void Save(string home)
        {
            Directory.CreateDirectory(home);
            string target = FileIn(home), temp = Path.Combine(home, "vlc-plugin." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                byte[] bytes = new UTF8Encoding(false).GetBytes(ToJson());
                using (FileStream stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                }

                if (File.Exists(target)) File.Replace(temp, target, null);
                else File.Move(temp, target);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }
    }

    /// <summary>
    /// The VLC plugin on this PC: which VLCs are installed, whether this user's VLC_PLUGIN_PATH holds the plugin folder of AMPLE, and the system-wide copy
    /// into a VLC (run by the elevated copy of the wizard, which takes every path from this machine: the VLC folder from HKLM, the plugin from the folder of
    /// the wizard itself).
    /// </summary>
    internal static class VlcPlugin
    {
        internal const string Variable = "VLC_PLUGIN_PATH";
        internal const string Marker = VlcCopy.Marker;
        internal const string ModuleName = VlcCopy.ModuleName;

        /// <summary>The plugin folder that the installer made next to the wizard, or null when the VLC feature is not installed.</summary>
        internal static string PluginRoot(string wizardFolder)
        {
            string root = Path.Combine(wizardFolder, "vlc-plugin");
            return File.Exists(Path.Combine(root, "ample", "ample-vlc-host.exe")) ? root : null;
        }

        /// <summary>The installed VLCs (64-bit and 32-bit view of HKLM\SOFTWARE\VideoLAN\VLC), each once.</summary>
        internal static List<VlcInstall> Find()
        {
            List<VlcInstall> found = new List<VlcInstall>();
            foreach (RegistryView view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                VlcInstall vlc = FromRegistry(view);
                if (vlc != null && !found.Exists(f => string.Equals(f.Folder, vlc.Folder, StringComparison.OrdinalIgnoreCase))) found.Add(vlc);
            }

            return found;
        }

        /// <summary>The VLC of one architecture (x64 or x86), as the registry of this machine names it, or null.</summary>
        internal static VlcInstall Find(string arch)
        {
            return Find().Find(v => v.Arch == arch);
        }

        private static VlcInstall FromRegistry(RegistryView view)
        {
            try
            {
                using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                using (RegistryKey key = hklm.OpenSubKey(@"SOFTWARE\VideoLAN\VLC"))
                {
                    string folder = key?.GetValue("InstallDir") as string;
                    if (string.IsNullOrEmpty(folder)) return null;
                    return At(folder);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException)
            {
                return null;
            }
        }

        /// <summary>The VLC in a folder: vlc.exe there, its machine type and file version; null when it is not a VLC.</summary>
        internal static VlcInstall At(string folder)
        {
            if (string.IsNullOrEmpty(folder) || folder.IndexOf('"') >= 0 || !IsFullPath(folder)) return null;
            string exe = Path.Combine(folder, "vlc.exe");
            if (!File.Exists(exe)) return null;
            string arch = Machine(exe);
            if (arch == null) return null;
            FileVersionInfo info = FileVersionInfo.GetVersionInfo(exe);
            return new VlcInstall { Arch = arch, Folder = Path.GetFullPath(folder).TrimEnd('\\'), Version = info.FileVersion ?? "?", Major = info.FileMajorPart };
        }

        private static bool IsFullPath(string path)
        {
            return path.Length > 3 && char.IsLetter(path[0]) && path[1] == ':' && path[2] == '\\';
        }

        // the machine type in the PE header: 0x8664 x64, 0x14c x86
        internal static string Machine(string exe)
        {
            using (FileStream f = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (BinaryReader r = new BinaryReader(f))
            {
                if (f.Length < 0x40 || r.ReadUInt16() != 0x5A4D) return null;
                f.Position = 0x3C;
                int pe = r.ReadInt32();
                if (pe <= 0 || pe > f.Length - 6) return null;
                f.Position = pe;
                if (r.ReadUInt32() != 0x00004550) return null;
                ushort machine = r.ReadUInt16();
                return machine == 0x8664 ? "x64" : machine == 0x14c ? "x86" : null;
            }
        }

        /// <summary>The folder that VLC_PLUGIN_PATH must hold.</summary>
        internal static string PathEntry(string pluginRoot) { return Path.Combine(pluginRoot, "plugins"); }

        /// <summary>This user's own value of the variable (not the one of this process, which may be older).</summary>
        internal static string UserValue()
        {
            using (RegistryKey env = Registry.CurrentUser.OpenSubKey("Environment"))
            {
                return env?.GetValue(Variable, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
            }
        }

        /// <summary>Adds the folder to this user's variable (the repair of the Tune-up) and tells the running programs.</summary>
        internal static void Repair(string pluginRoot)
        {
            string folder = PathEntry(pluginRoot);
            using (RegistryKey env = Registry.CurrentUser.CreateSubKey("Environment"))
            {
                string before = env.GetValue(Variable, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                RegistryValueKind kind = before == null ? RegistryValueKind.String : env.GetValueKind(Variable);
                env.SetValue(Variable, VlcPathValue.Added(before, folder), kind == RegistryValueKind.ExpandString ? RegistryValueKind.ExpandString : RegistryValueKind.String);
            }

            IntPtr result;
            SendMessageTimeout(new IntPtr(0xFFFF), 0x001A, IntPtr.Zero, "Environment", 0x0002, 3000, out result);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);

        /// <summary>True when this VLC has a system-wide copy of the plugin (the module in plugins\demux and the marker of the host folder).</summary>
        internal static bool HasSystemCopy(VlcInstall vlc)
        {
            return File.Exists(Path.Combine(vlc.Folder, "plugins", "demux", ModuleName)) && File.Exists(Path.Combine(vlc.Folder, "ample", Marker));
        }

        /// <summary>
        /// The elevated step: copies the build of the plugin that fits the VLC of <paramref name="arch"/> into its plugins\demux, the host with spec\ and
        /// docs\ into its ample\ folder, and makes VLC's plugin cache again. Every path comes from this machine: the VLC from HKLM, the files from the folder
        /// of the wizard, each checked against the list inside this program (<see cref="SetupFiles"/>). Returns null when it worked, else the reason.
        /// </summary>
        internal static string InstallSystem(string arch, string wizardFolder, Action<int, string> report)
        {
            VlcInstall vlc = Find(arch);
            if (vlc == null) return "No " + arch + " VLC was found in the registry of this PC.";
            if (vlc.Target == null) return "VLC " + vlc.Version + " (" + arch + ") is not supported by the plugin.";
            string root = PluginRoot(wizardFolder);
            if (root == null) return "The VLC plugin is not part of this AMPLE installation.";
            // the folder of the wizard can be written by every program of this person: only files with the checksum inside this program are copied
            SetupFiles files = SetupFiles.Embedded();
            if (files == null) return "This build of the AMPLE Tune-up has no list of its files, so it copies nothing with administrator permission.";
            string module = "vlc-plugin/plugins/" + vlc.Target + "/" + ModuleName;
            if (!files.Has(module)) return "This AMPLE has no build of the plugin for " + vlc.Target + ".";
            string untrusted = Untrusted(vlc);
            return untrusted ?? new VlcCopy(vlc.Folder, () => CacheGen(vlc)).Install(files, wizardFolder, module, report);
        }

        /// <summary>The elevated step that takes the system-wide copy away again (only what the marker says AMPLE made).</summary>
        internal static string RemoveSystem(string arch, Action<int, string> report)
        {
            VlcInstall vlc = Find(arch);
            if (vlc == null) return "No " + arch + " VLC was found in the registry of this PC.";
            return Untrusted(vlc) ?? new VlcCopy(vlc.Folder, () => CacheGen(vlc)).Remove(report);
        }

        // HKLM names the folder, but that says nothing about who can write in it: a VLC in C:\VLC is open to every program
        private static string Untrusted(VlcInstall vlc)
        {
            string problem = TrustedPlace.Problem(vlc.Folder, true);
            return problem == null ? null : problem + ". With administrator permission AMPLE changes only a VLC that is safe from other programs, such as one in Program Files; "
                + "nothing was changed. The plugin for your own account works without this step.";
        }

        private static string CacheGen(VlcInstall vlc)
        {
            string gen = Path.Combine(vlc.Folder, "vlc-cache-gen.exe");
            if (!File.Exists(gen)) return null;   // VLC makes its cache at the next start
            // security-ok: the program and its one argument are the VLC folder of HKLM, checked to have no quote (VlcPlugin.At) and to be trusted (Untrusted)
            ProcessStartInfo start = new ProcessStartInfo(gen, "\"" + Path.Combine(vlc.Folder, "plugins") + "\"")
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = vlc.Folder,
            };
            // it loads the plugins it finds, so nothing that the account of the person sets goes along
            FixPolicy.UseCleanEnvironment(start);
            using (Process process = Process.Start(start))
            {
                if (!process.WaitForExit(120000)) { try { process.Kill(); } catch (InvalidOperationException) { } return "vlc-cache-gen took too long."; }
                return process.ExitCode == 0 ? null : "vlc-cache-gen stopped with exit code " + process.ExitCode + ".";
            }
        }
    }
}
