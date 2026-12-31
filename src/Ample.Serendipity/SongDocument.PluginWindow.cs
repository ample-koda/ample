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

    private readonly HashSet<string> openingWindows = new(StringComparer.Ordinal);   // asked for, and the plugin has not said yet that it is there

    /// <summary>Gets a value indicating whether the change of the text that is told now is finished: a plugin window waited for the hand already.</summary>
    internal bool EditIsWhole { get; private set; }

    private static readonly TimeSpan KnobRest = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan StateRest = TimeSpan.FromSeconds(3);   // reading a state can hold the sound of a big plugin

    private IEnumerable<(string Header, string Gesture, Action Run)> PluginWindowItems(BlockNode block)
    {
        InstalledPlugin? plugin = InstalledFor(block);
        if (plugin?.Foreign is { HasWindow: true }) yield return ("Plugin window…", string.Empty, () => _ = OpenPluginWindowAsync(block.Name));
        if (plugin is not null && new StandardHost().Status(block, ProjectRoot, AmpleVersions.Of(Parsed?.Project)).State is "outdated" or "newer")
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
        string name = Vst3Host.PrintName(plugin, Vst3Host.IsLegacy(block, AmpleVersions.Of(Parsed?.Project)));
        PluginToolprints.Accept(ProjectRoot, PluginToolprints.NameFor(ProjectRoot, name, StandardHost.Value(block, "version")));
        StatusChanged?.Invoke("The next build renders the blocks of " + plugin + " with the installed version.");
    }

    /// <summary>Opens the window that lists the plugins and their scan folders.</summary>
    internal void OpenPluginManager()
    {
        PluginManagerWindow window = new() { Owner = Window.GetWindow(this) };
        window.Show();
    }

    /// <summary>For a test: whether the window of a block is open for the Studio.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True when it is.</returns>
    internal bool HasPluginWindow(string block) => pluginWindows.ContainsKey(block);

    /// <summary>Opens the plugin's own window for a block.</summary>
    /// <param name="block">The block.</param>
    /// <returns>A task that ends when the window is open.</returns>
    internal async Task OpenPluginWindowAsync(string block)
    {
        if (Refused("Open the plugin window, whose knobs write into the song")) return;
        if (pluginWindows.ContainsKey(block) || openingWindows.Contains(block)) return;
        if (BlockNow(block) is not { } node || InstalledFor(node) is not { } plugin)
        {
            StatusChanged?.Invoke("The block has no plugin on this computer.");
            return;
        }

        openingWindows.Add(block);
        try
        {
            HashSet<string> written = [];
            Dictionary<string, double> values = PluginValues.Resolve(plugin, name => StandardHost.Value(node, name), null, written);
            byte[]? state = PluginState.Read(ProjectRoot, node);
            Dictionary<string, double> sent = PluginValues.Sent(plugin, values, written, state is not null);
            Window? main = Window.GetWindow(this);
            long owner = main is not null ? new WindowInteropHelper(main).Handle.ToInt64() : 0;
            PluginSetup setup = new(44100, 2048, Parsed?.Project?.Tempo ?? 120, 0, sent, state) { Live = true };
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
            bool forWindow = false, left = false;
            TaskCompletionSource leaves = new();
            if (frame is not null)
            {
                frame.Closed += (_, _) =>
                {
                    left = true;
                    leaves.TrySetResult();
                };
            }

            string opened;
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

                // Quick plays a copy of its own, and a plugin that was started for the window plays nothing yet
                opened = PluginEditorChoice.Words(shared is not null && !forWindow && !PluginTurns.AnyFor(ProjectRoot, block));
            }
            catch
            {
                frame?.Close();
                throw;
            }

            Task<PluginWindowOutcome> answer = session.OpenedAsync(PluginWindowAnswer.Patience);
            await Task.WhenAny(answer, leaves.Task).ConfigureAwait(true);   // who closes the frame does not wait for the plugin
            PluginWindowOutcome outcome = left ? PluginWindowOutcome.Refused : await answer.ConfigureAwait(true);
            if (left || outcome == PluginWindowOutcome.Refused)
            {
                session.Dispose();
                if (forWindow) CloseUnused(block);
                if (!left) frame?.Close();
                StatusChanged?.Invoke(left ? "The plugin window is closed." : $"The plugin window did not open: {plugin.Name} gave no window.");
                return;
            }

            StatusChanged?.Invoke(outcome == PluginWindowOutcome.Opened ? opened : $"Plugin window: no answer from {plugin.Name} yet.");
            pluginWindows[block] = session;
            // what is played in the window itself (its keys, its teeth) is heard while the song stands still
            PluginWindowSound? sound = PluginLiveSessions.FindFor(ProjectRoot, block) is { EditorInProcess: true } heard && plugin.Kind == "instrument"
                ? new PluginWindowSound(Playback.StudioAudioOutput.Shared, ProjectRoot, block, heard, Playback.FusePlan.TimingOf(Parsed!, 1).SongRate)
                : null;
            PluginWindowText text = new(plugin, name => StandardHost.Value(node, name));
            string named = block;   // the name of the block now: a rename closes the window, and what it still has goes to the new name
            bool ended = false;
            bool failed = false;   // the last write into the song went wrong
            Task turn = Task.CompletedTask;   // one thing at a time with the plugin, in order
            DispatcherTimer rest = UiTurn.Rest(KnobRest);
            void Wait(TimeSpan time)
            {
                rest.Stop();
                rest.Interval = time;
                rest.Start();
            }

            // everything the window has goes into the song as one change. The state is only asked for when the plugin said that it changed, or at the end
            async Task KeepAsync(bool atEnd)
            {
                PluginAnswer? answer = null;
                if (text.StateDue || atEnd)
                {
                    answer = await AnswerOfAsync(session).ConfigureAwait(true);
                    if (answer is null || (atEnd && !text.StateDue && !text.KeepsAtEnd(answer))) answer = null;
                }

                if (answer is null && !text.HasMoves) return;
                // looked at right before the write: another plugin on that line has nothing of this window
                if (BlockNow(named) is not { } now || StandardHost.Value(now, "plugin") != StandardHost.Value(node, "plugin")) return;
                try
                {
                    if (!WriteWindow(named, plugin, text.Write(name => StandardHost.Value(now, name), answer), answer?.State)) text.NotWritten();
                    failed = false;
                }
                catch
                {
                    text.Failed();
                    if (!failed && !atEnd) Wait(StateRest);   // once more; after that with the next move, or when the window closes
                    failed = true;
                    throw;
                }
            }

            // a step that fails (the program of the plugin is gone) says so and ends there: the next ones, and the end of the window, still come
            Task InTurn(Func<Task> what, bool writes = false) => turn = AfterAsync(turn, async () =>
            {
                try
                {
                    await what().ConfigureAwait(true);
                }
                catch (Exception ex) when (ex is AmpleException or IOException or TimeoutException or InvalidOperationException or OperationCanceledException)
                {
                    StatusChanged?.Invoke(writes ? $"{named}: the changes of the plugin window are not in the song. {ex.Message}" : $"{plugin.Name} did not take what the song says: {ex.Message}");
                }
            });
            rest.Tick += (_, _) =>
            {
                rest.Stop();
                if (text.Held) Wait(KnobRest);
                else _ = InTurn(() => KeepAsync(atEnd: false), writes: true);
            };
            session.Edited += (key, value, gesture) => Dispatcher.BeginInvoke(() =>
            {
                if (ended) return;
                text.Moved(key, value, gesture);
                Wait(KnobRest);
            });
            session.StateChanged += () => Dispatcher.BeginInvoke(() =>
            {
                if (ended || !text.StateChanged()) return;
                if (!text.HasMoves) Wait(StateRest);
            });

            // what the song says that the window does not have (an Undo, a typed line) goes to the plugin, or closing the window would write it back
            void SongChecked(IReadOnlyList<Diagnostic> problems)
            {
                if (ended || checkedText != editor.Text) return;
                if (Parsed?.Blocks.FirstOrDefault(b => b.Name == named) is not { } now || StandardHost.Value(now, "plugin") != StandardHost.Value(node, "plugin"))
                {
                    _ = End();   // the block is gone, has another name or another plugin
                    return;
                }

                if (text.HasMoves) return;
                try
                {
                    if (text.Take(name => StandardHost.Value(now, name), () => PluginState.Read(ProjectRoot, now)) is not { } taken) return;
                    _ = InTurn(async () =>
                    {
                        await session.TakeAsync(taken, CancellationToken.None).ConfigureAwait(true);
                        if (await AnswerOfAsync(session).ConfigureAwait(true) is { } after) text.Settled(after);
                    });
                }
                catch (AmpleException)
                {
                    // a value that is no value of the parameter: the check says so, and the window stays as it is
                }
            }

            void Renamed(string from, string to)
            {
                if (from != named || ended) return;
                named = to;
                // the song plays the block under its new name, in another process: the window moves there
                _ = ReopenAsync(to);   // fire-and-forget-ok: it ends in a window or in a line of the status bar
            }

            async Task ReopenAsync(string to)
            {
                try
                {
                    await End().ConfigureAwait(true);
                    await OpenPluginWindowAsync(to).ConfigureAwait(true);
                }
                catch (Exception ex) when (ex is AmpleException or IOException or InvalidOperationException or ObjectDisposedException)
                {
                    StatusChanged?.Invoke("The plugin window did not open: " + ex.Message);
                }
            }

            Checked += SongChecked;
            BlockRenamed += Renamed;
            _ = InTurn(async () =>
            {
                if (await AnswerOfAsync(session).ConfigureAwait(true) is { } one && await AnswerOfAsync(session).ConfigureAwait(true) is { } two) text.Opened(one, two);
            });
            async Task End()
            {
                if (ended) return;
                ended = true;
                rest.Stop();
                Checked -= SongChecked;
                BlockRenamed -= Renamed;
                try
                {
                    await InTurn(() => KeepAsync(atEnd: true), writes: true).ConfigureAwait(true);
                }
                finally
                {
                    // whatever went wrong: without this the block has no window until the Studio starts again
                    pluginWindows.Remove(block);
                    sound?.Dispose();
                    session.Dispose();
                    if (forWindow) CloseUnused(block);
                    frame?.Close();
                }
            }

            session.Closed += () => Dispatcher.BeginInvoke(End);
            if (frame is not null)
            {
                session.SizeChanged += (w, h) => Dispatcher.BeginInvoke(() => frame.SetPluginSize(w, h));
                if (session.Size is { } size) frame.SetPluginSize(size.Width, size.Height);
                frame.Closed += (_, _) => _ = End();
            }

            if (session.HasClosed) await End().ConfigureAwait(true);   // it closed before anyone listened
        }
        catch (Exception ex) when (ex is AmpleException or IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            StatusChanged?.Invoke("The plugin window did not open: " + ex.Message);
        }
        finally
        {
            openingWindows.Remove(block);
        }
    }

    // a plugin that was started for its window and that nobody played ends with it
    private void CloseUnused(string block)
    {
        if (PluginLiveSessions.FindFor(ProjectRoot, block) is { Notes: { Used: false, Wanted: false } }) PluginLiveSessions.For(ProjectRoot).Close(ProjectRoot, block);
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

    private static async Task AfterAsync(Task before, Func<Task> what)
    {
        await before.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);   // what failed there is told there
        await what().ConfigureAwait(true);
    }

    // null when the plugin went away or does not answer: then there is nothing to keep
    private async Task<PluginAnswer?> AnswerOfAsync(PluginEditorHandle session)
    {
        try
        {
            return await session.AnswerAsync(CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is AmpleException or IOException or TimeoutException or InvalidOperationException)
        {
            StatusChanged?.Invoke("The state of the plugin was not kept: " + ex.Message);
            return null;
        }
    }

    // the block as the text says it now: a check can be behind the last edit
    private BlockNode? BlockNow(string block) => ParsedNow().Blocks.FirstOrDefault(b => b.Name == block);

    // the knobs that moved and the state in one change; a state that is too big for the song goes to a file of the project, named by the same id. False when a knob is held for
    // a recording; what cannot be written throws, so the window keeps it and tries again
    internal bool WriteWindow(string block, InstalledPlugin plugin, IReadOnlyList<(string Name, string Value)> lines, byte[]? state)
    {
        if (lines.Count == 0) return true;
        bool named = lines[^1].Name == "state";
        IReadOnlyList<(string Name, string Value)> knobs = named ? [.. lines.SkipLast(1)] : lines;
        if (knobs.Count > 0 && HoldsKnob(block, knobs))
        {
            if (!named) return false;
            lines = [lines[^1]];
        }

        string done = named ? "Kept the state of the plugin window." : "Moved in the window of " + plugin.Name + ".";
        if (named && state!.Length > PluginBlobs.MaxBytes)
        {
            try
            {
                PluginState.WriteFile(ProjectRoot, state, StandardHost.Value(BlockNow(block)!, "plugin"));
            }
            catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
            {
                throw new IOException(ex.Message, ex);
            }

            done = "Kept the state of the plugin window (in bin/, it is too big for the song).";
            named = false;
        }

        const string no = "The change of the plugin window was refused.";
        bool refused = false;
        EditIsWhole = true;
        try
        {
            ApplyEdit(
                (doc, text) =>
                {
                    if (Edits.WithParameters(doc, text, block, lines, session.Parse, session.Spec) is ({ } changed, null)) return (named ? PluginBlobs.Put(changed, state!) : changed, null);
                    refused = true;
                    return (null, no);
                },
                done);
        }
        finally
        {
            EditIsWhole = false;
        }

        return refused ? throw new InvalidOperationException(no) : true;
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
}
