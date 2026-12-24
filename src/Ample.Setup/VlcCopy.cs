using System;
using System.IO;
using System.Text;

namespace Ample.Setup
{
    /// <summary>
    /// The system-wide copy of the plugin in one VLC folder: the module in plugins\demux and the host with spec\ and docs\ in ample\. It is put in, renewed and
    /// taken away as a whole. Everything new is first made complete in a work folder beside it; then the old files move away and the new ones move in. Whatever
    /// goes wrong, the old files come back, and when the program is stopped halfway the next run does that first. The caller has checked that only
    /// administrators can write in the VLC folder (<see cref="TrustedPlace"/>).
    /// </summary>
    internal sealed class VlcCopy
    {
        internal const string Marker = "ample-vlc-plugin.txt";
        internal const string ModuleName = "libamplet_plugin.dll";
        internal const string WorkFolder = "ample-setup-work";

        private readonly string host, module, cache, work;
        private readonly Func<string> cacheGen;
        private readonly Action<string> before;

        /// <summary>Initializes the copy for a VLC folder.</summary>
        /// <param name="vlc">The VLC folder.</param>
        /// <param name="cacheGen">Makes the plugin cache of VLC again; null or the reason it did not work.</param>
        /// <param name="before">Called before each step that changes something (a test stops it there).</param>
        internal VlcCopy(string vlc, Func<string> cacheGen, Action<string> before = null)
        {
            host = Path.Combine(vlc, "ample");
            module = Path.Combine(vlc, "plugins", "demux", ModuleName);
            cache = Path.Combine(vlc, "plugins", "plugins.dat");
            work = Path.Combine(vlc, WorkFolder);
            this.cacheGen = cacheGen;
            this.before = before ?? (_ => { });
        }

        private string In(string name) { return Path.Combine(work, name); }

        /// <summary>Puts the plugin in, or renews it. Returns null when it worked, else the reason; an exception means that the old files are back.</summary>
        /// <param name="files">The list of files.</param>
        /// <param name="from">The AMPLE folder with these files.</param>
        /// <param name="plugin">The path of the module in the list.</param>
        /// <param name="report">The progress.</param>
        internal string Install(SetupFiles files, string from, string plugin, Action<int, string> report)
        {
            Recover();
            if (Directory.Exists(host) && !File.Exists(Path.Combine(host, Marker)))
                return host + " exists and was not made by AMPLE; nothing was changed. If it is left from an older AMPLE, delete that folder and try again.";
            try
            {
                report(5, "Checking and copying the files of the plugin");
                Step("make " + WorkFolder, () => Directory.CreateDirectory(work));
                Put(files, from, plugin, In("new-module"));
                PutFolder(files, from, "vlc-plugin/ample", In("new-host"));
                report(40, "Checking and copying spec and docs");
                foreach (string part in new[] { "spec", "docs" }) PutFolder(files, from, part, Path.Combine(In("new-host"), part));
                Step("write the marker", () => File.WriteAllText(
                    Path.Combine(In("new-host"), Marker), "Made by the AMPLE Tune-up; the Tune-up removes this folder with the plugin.\r\n", Encoding.UTF8));
            }
            catch (Exception e) when (!(e is StoppedException))
            {
                DeleteWork();   // nothing of VLC was touched yet
                throw;
            }

            Swap(true, report);
            return null;
        }

        /// <summary>Takes the plugin away. Returns null when it worked, else the reason; an exception means that the old files are back.</summary>
        /// <param name="report">The progress.</param>
        internal string Remove(Action<int, string> report)
        {
            Recover();
            if (Directory.Exists(host) && !File.Exists(Path.Combine(host, Marker))) return host + " was not made by AMPLE; nothing was removed.";
            if (!Directory.Exists(host) && !File.Exists(module)) return null;
            Step("make " + WorkFolder, () => Directory.CreateDirectory(work));
            Swap(false, report);
            return null;
        }

        /// <summary>Puts back what a run that was stopped halfway had moved away, and clears its work folder.</summary>
        internal void Recover()
        {
            if (!Directory.Exists(work)) return;
            if (File.Exists(In("state")) && !File.Exists(In("done"))) PutBack();
            DeleteWork();
        }

        private void Swap(bool put, Action<int, string> report)
        {
            try
            {
                if (File.Exists(cache)) Step("keep the cache", () => File.Copy(cache, In("old-cache")));
                string state = (Directory.Exists(host) ? "host " : string.Empty) + (File.Exists(module) ? "module " : string.Empty) + (File.Exists(cache) ? "cache " : string.Empty);
                Step("write the state", () => { File.WriteAllText(In("state.new"), state); File.Move(In("state.new"), In("state")); });
                report(60, put ? "Putting the plugin into VLC" : "Taking the plugin out of VLC");
                if (Directory.Exists(host)) Step("move the old host away", () => Directory.Move(host, In("old-host")));
                if (File.Exists(module)) Step("move the old module away", () => File.Move(module, In("old-module")));
                if (put)
                {
                    Step("move the new host in", () => Directory.Move(In("new-host"), host));
                    Step("make the folder of the module", () => Directory.CreateDirectory(Path.GetDirectoryName(module)));
                    Step("move the new module in", () => File.Move(In("new-module"), module));
                }

                report(80, "Making the plugin cache of VLC again");
                Step("make the cache", () => { string problem = cacheGen(); if (problem != null) throw new IOException(problem); });
                Step("write done", () => File.WriteAllText(In("done"), string.Empty));
            }
            catch (Exception first) when (!(first is StoppedException))
            {
                try { Recover(); }
                catch (Exception second) when (!(second is StoppedException))
                {
                    throw new IOException(first.Message + " The old files are not all back yet (" + second.Message + "): close VLC and run this step again, it begins with that.", first);
                }

                throw new IOException(first.Message + " Nothing was changed in VLC. Close VLC and try again.", first);
            }

            // the new state stands; what is left of the old one (a file that VLC still uses) goes at the next run
            try { DeleteWork(); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        // every step can be done twice: a run that stops in the middle of this one is followed by the same steps
        private void PutBack()
        {
            string state = File.ReadAllText(In("state"));
            if (Directory.Exists(In("old-host")))
            {
                if (Directory.Exists(host)) Step("delete the new host", () => Directory.Delete(host, true));
                Step("put the old host back", () => Directory.Move(In("old-host"), host));
            }
            else if (!state.Contains("host ") && Directory.Exists(host)) Step("delete the new host", () => Directory.Delete(host, true));

            if (File.Exists(In("old-module")))
            {
                if (File.Exists(module)) Step("delete the new module", () => File.Delete(module));
                Step("put the old module back", () => File.Move(In("old-module"), module));
            }
            else if (!state.Contains("module ") && File.Exists(module)) Step("delete the new module", () => File.Delete(module));

            if (File.Exists(In("old-cache"))) Step("put the old cache back", () => File.Copy(In("old-cache"), cache, true));
            else if (!state.Contains("cache ") && File.Exists(cache)) Step("delete the new cache", () => File.Delete(cache));
        }

        // the state goes first: without it a work folder that is half deleted is only waste
        private void DeleteWork()
        {
            if (!Directory.Exists(work)) return;
            if (File.Exists(In("state"))) Step("delete the state", () => File.Delete(In("state")));
            Step("delete " + WorkFolder, () => Directory.Delete(work, true));
        }

        private void Put(SetupFiles files, string from, string path, string target) { Step("copy " + path, () => files.Copy(from, path, target)); }

        // the files of one folder of the list; what else lies in that folder is not looked at
        private void PutFolder(SetupFiles files, string from, string folder, string target)
        {
            var paths = files.In(folder);
            if (paths.Count == 0) throw new IOException("The list of files has nothing in " + folder + ".");
            foreach (string path in paths) Put(files, from, path, Path.Combine(target, path.Substring(folder.Length + 1).Replace('/', Path.DirectorySeparatorChar)));
        }

        private void Step(string name, Action act) { before(name); act(); }

        /// <summary>For tests: the program ends here, so nothing of it runs any more.</summary>
        internal sealed class StoppedException : Exception { }
    }
}
