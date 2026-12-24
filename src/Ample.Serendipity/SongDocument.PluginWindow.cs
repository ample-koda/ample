using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Serendipity.Plugins;

namespace Ample.Serendipity;

/// <summary>
/// The own window of a plugin of another maker: the edit instance runs in a glue process, what is moved in it becomes lines of the block (one change per
/// pause in moving), and what else it changed (its state) is kept in a file of the project that the line <c>state</c> names.
/// </summary>
public sealed partial class SongDocument
{
    private readonly Dictionary<string, PluginEditorHandle> pluginWindows = new(StringComparer.Ordinal);

    private IEnumerable<(string Header, string Gesture, Action Run)> PluginWindowItems(BlockNode block)
    {
        InstalledPlugin? plugin = InstalledFor(block);
        if (plugin?.Foreign is { HasWindow: true }) yield return ("Plugin window…", string.Empty, () => _ = OpenPluginWindowAsync(block.Name));
        if (plugin is not null && new StandardHost().Status(block, ProjectRoot, AmpleVersions.Of(Parsed?.Project)).State == "outdated")
        {
            yield return ("Render again with this version", string.Empty, () => AcceptPluginVersion(block));
        }

        if (block.Blob is not null) yield return ("Move state to a file", string.Empty, () => MoveStateToFile(block.Name));
        else if (StandardHost.Value(block, "state").Length > 0) yield return ("Put state in the song", string.Empty, () => EmbedState(block.Name));
        yield return ("Plugins…", string.Empty, OpenPluginManager);
    }

    /// <summary>Lets the blocks of a plugin be rendered again with the binary that is installed now.</summary>
    internal void AcceptPluginVersion(BlockNode block)
    {
        string plugin = StandardHost.Value(block, "plugin");
        PluginToolprints.Accept(ProjectRoot, Vst3Host.PrintName(plugin, Vst3Host.IsLegacy(block, AmpleVersions.Of(Parsed?.Project))));
        StatusChanged?.Invoke("The next build renders the blocks of " + plugin + " with the installed version.");
    }

    /// <summary>Opens the window that lists the plugins and their scan folders.</summary>
    internal void OpenPluginManager()
    {
        PluginManagerWindow window = new() { Owner = Window.GetWindow(this) };
        window.Show();
    }

    /// <summary>Opens the plugin's own window for a block.</summary>
    /// <param name="block">The block.</param>
    /// <returns>A task that ends when the window is open.</returns>
    internal async Task OpenPluginWindowAsync(string block)
    {
        if (Refused("Open the plugin window, whose knobs write into the song")) return;
        if (pluginWindows.ContainsKey(block)) return;
        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is not { } node || InstalledFor(node) is not { } plugin)
        {
            StatusChanged?.Invoke("The block has no plugin on this computer.");
            return;
        }

        try
        {
            HashSet<string> written = [];
            Dictionary<string, double> values = PluginValues.Resolve(plugin, name => StandardHost.Value(node, name), null, written);
            byte[]? state = PluginState.Read(ProjectRoot, node);
            Dictionary<string, double> sent = PluginValues.Sent(plugin, values, written, state is not null);
            Window? main = Window.GetWindow(this);
            long owner = main is not null ? new WindowInteropHelper(main).Handle.ToInt64() : 0;
            PluginSetup setup = new(44100, 2048, Parsed?.Project?.Tempo ?? 120, 0, sent, state);
            // no strip with the project and song under the window for now (the frame can show one: the footer)
            string footer = string.Empty;
            string title = plugin.Name + " · " + block;
            string kind = plugin.Foreign is { } f ? (f.Format == "legacy" ? "Legacy " : f.Format.ToUpperInvariant() + " ") + f.Bits : "Plugin";
            // in the frame of the Studio (the default) the glue makes the plugin window inside it; else the plugin window is its own window
            PluginHostWindow? frame = null;
            if (StudioSettings.Load(StudioSettings.DefaultPath).Appearance.PluginWindowsInStudio)
            {
                frame = new PluginHostWindow(title, main, kind, footer);
                owner = (long)await frame.ShowAndGetHandleAsync().ConfigureAwait(true);
            }

            PluginEditorHandle session;
            bool forWindow = false;
            try
            {
                // the window opens in the process that plays the block when that plugin can (its edits then reach the sound there); else in a process of its own
                PluginLiveSession? running = PluginLiveSessions.FindFor(ProjectRoot, block);
                if (running is null && plugin.Kind == "instrument")
                {
                    // nothing plays the block yet: the window starts the plugin the song and the keys will play, so there is one
                    running = await Task.Run(() => StartForWindow(plugin, node)).ConfigureAwait(true);
                    forWindow = running is not null;
                }

                PluginLiveSession? shared = await PluginEditorChoice.TryShareAsync(
                    running, title, owner, frame is not null, CancellationToken.None).ConfigureAwait(true);
                if (shared is not null)
                {
                    session = PluginEditorHandle.OfShared(shared);
                }
                else
                {
                    PluginWindowSession window = await Task.Run(
                        () => PluginWindowSession.OpenAsync(plugin, setup, title, owner, frame is not null, CancellationToken.None)).ConfigureAwait(true);
                    window.FollowBlock(ProjectRoot, block);
                    session = PluginEditorHandle.OfWindow(window);
                }

                StatusChanged?.Invoke(PluginEditorChoice.Words(shared is not null));
            }
            catch
            {
                frame?.Close();
                throw;
            }

            pluginWindows[block] = session;
            Dictionary<string, double> moved = [];
            DispatcherTimer pause = new() { Interval = TimeSpan.FromMilliseconds(400) };
            DispatcherTimer keep = new() { Interval = TimeSpan.FromSeconds(3) };
            pause.Tick += (_, _) =>
            {
                pause.Stop();
                WriteMoved(block, plugin, moved);
            };
            keep.Tick += (_, _) =>
            {
                keep.Stop();
                PluginAside.Start(() => KeepStateAsync(block, session), "state of " + block);
            };
            session.Edited += (key, value, _) => Dispatcher.BeginInvoke(() =>
            {
                moved[key] = value;
                pause.Stop();
                pause.Start();
            });
            session.StateChanged += () => Dispatcher.BeginInvoke(() =>
            {
                keep.Stop();
                keep.Start();
            });
            bool ended = false;
            async Task End()
            {
                if (ended) return;
                ended = true;
                pause.Stop();
                keep.Stop();
                WriteMoved(block, plugin, moved);
                await KeepStateAsync(block, session).ConfigureAwait(true);
                pluginWindows.Remove(block);
                session.Dispose();
                // nobody played it
                bool unused = forWindow && PluginLiveSessions.FindFor(ProjectRoot, block) is { Notes: { Used: false, Wanted: false } };
                if (unused) PluginLiveSessions.For(ProjectRoot).Close(ProjectRoot, block);
                frame?.Close();
            }

            session.Closed += () => Dispatcher.BeginInvoke(End);
            if (frame is not null)
            {
                session.SizeChanged += (w, h) => Dispatcher.BeginInvoke(() => frame.SetPluginSize(w, h));
                if (session.Size is { } size) frame.SetPluginSize(size.Width, size.Height);
                frame.Closed += (_, _) => _ = End();
            }
        }
        catch (Exception ex) when (ex is AmpleException or IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            StatusChanged?.Invoke("The plugin window did not open: " + ex.Message);
        }
    }

    // the running plugin of an instrument, or null when it cannot start or cannot show its window in that process
    private PluginLiveSession? StartForWindow(InstalledPlugin plugin, BlockNode node)
    {
        try
        {
            if (Parsed is not { } song) return null;
            Ample.Audio.Streaming.StreamTiming timing = Playback.FusePlan.TimingOf(song, 1);
            double tempo = 60.0 * timing.SongRate * timing.BeatsPerBar / Math.Max(1, timing.SamplesPerBar);
            PluginLiveSession made = PluginLiveInstrument.SessionOf(
                plugin, node, ProjectRoot, timing.SongRate, tempo, Ample.Engine.Engine.BuildEngine.RenderSeed(song, node), CancellationToken.None);
            if (made.SharedEditor) return made;
            PluginLiveSessions.For(ProjectRoot).Close(ProjectRoot, node.Name);
            return null;
        }
        catch (Exception ex) when (ex is AmpleException or IOException or InvalidOperationException)
        {
            return null;   // the window starts it in a process of its own and says what is wrong
        }
    }

    // the parameters the person moved in the window become lines of the block (the ones that were not moved stay in the state)
    private void WriteMoved(string block, InstalledPlugin plugin, Dictionary<string, double> moved)
    {
        if (moved.Count == 0) return;
        List<(string, string)> lines = [];
        foreach ((string key, double value) in moved)
        {
            if (plugin.Params.FirstOrDefault(p => p.WireKey == key) is not { } param) continue;
            lines.Add((plugin.LineOf(param.Id), PluginSchema.Text(param.ToSchema(), Math.Clamp(value, param.Min, param.Max))));
        }

        moved.Clear();
        if (lines.Count > 0) SetParameters(block, lines, "Moved in the window of " + plugin.Name + ".");
    }

    /// <summary>Moves the state of a block out of the song into <c>bin/&lt;id&gt;.amplebin</c>; the block keeps naming it.</summary>
    /// <param name="block">The block.</param>
    internal void MoveStateToFile(string block)
    {
        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is not { Blob: not null } node) return;
        try
        {
            byte[] bytes = PluginState.Read(ProjectRoot, node)!;
            PluginState.WriteFile(ProjectRoot, bytes, StandardHost.Value(node, "plugin"));
            string hex = PluginBlobs.HexOf(StandardHost.Value(node, "state"))!;
            ApplyEdit((doc, text) => (PluginBlobs.Remove(text, hex), null), "Moved the state of " + block + " to " + AmpleBin.PathOf(hex) + ".");
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            StatusChanged?.Invoke("The state was not moved: " + ex.Message);
        }
    }

    /// <summary>Puts the state of a block, which is in <c>bin/</c>, back into the song.</summary>
    /// <param name="block">The block.</param>
    internal void EmbedState(string block)
    {
        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is not { Blob: null } node || StandardHost.Value(node, "state").Length == 0) return;
        try
        {
            byte[] bytes = PluginState.Read(ProjectRoot, node)!;
            if (bytes.Length > PluginBlobs.MaxBytes)
            {
                StatusChanged?.Invoke("The state is bigger than " + PluginBlobs.MaxBytes / 1024 / 1024 + " MiB: it stays in a file.");
                return;
            }

            ApplyEdit((doc, text) => (PluginBlobs.Put(text, bytes), null), "Put the state of " + block + " in the song.");
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            StatusChanged?.Invoke("The state was not put in the song: " + ex.Message);
        }
    }

    private async Task KeepStateAsync(string block, PluginEditorHandle session)
    {
        try
        {
            byte[]? state = await session.GetStateAsync(CancellationToken.None).ConfigureAwait(true);
            if (state is null) return;
            string id = PluginState.IdOf(state);
            if (Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is { } node && StandardHost.Value(node, "state") == id) return;
            if (state.Length > PluginBlobs.MaxBytes)
            {
                // too big for the song: a file of the project, named by the same id
                string plugin = Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is { } named ? StandardHost.Value(named, "plugin") : string.Empty;
                PluginState.WriteFile(ProjectRoot, state, plugin);
                SetParameters(block, [("state", "\"" + id + "\"")], "Kept the state of the plugin window (in bin/, it is too big for the song).");
                return;
            }

            // the bytes go into the song as a blob block, and the block names them
            ApplyEdit(
                (doc, text) => Edits.WithParameters(doc, text, block, [("state", "\"" + id + "\"")], this.session.Parse, this.session.Spec) is ({ } changed, null)
                    ? (PluginBlobs.Put(changed, state), null)
                    : (null, "The state was not kept."),
                "Kept the state of the plugin window.");
        }
        catch (Exception ex) when (ex is AmpleException or IOException or TimeoutException or InvalidOperationException)
        {
            StatusChanged?.Invoke("The state of the plugin was not kept: " + ex.Message);
        }
    }
}
