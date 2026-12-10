using Ample.Audio.IO;
using Ample.Engine.Control;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.BlackBox;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Serendipity;

/// <summary>
/// The seeds of a project through the control store of the engine (<see cref="ControlService"/>, the same database as the web's <c>/api/control/*</c>): every call opens the
/// project, its journal and the take bank, does its work and closes them again (plan/native-studio-gaps.md I8).
/// Note: the native build does not hand a <see cref="ControlService"/> to the engine yet, so a seed set here is used by the web and the CLI builds, not by the Studio's own.
/// </summary>
/// <param name="projectRoot">The project folder.</param>
/// <param name="spec">The spec of the project.</param>
/// <param name="masterSeed">The master seed of the song.</param>
public sealed class ControlSeeds(string projectRoot, SpecData spec, ulong masterSeed) : ISeedControls, IVariantControls
{
    private static readonly PhysicalFileSystem Fs = new();
    private static readonly SystemClock Clock = new();

    /// <inheritdoc/>
    public Task<IReadOnlyList<SeedView>> SeedsAsync(string block, IReadOnlyList<string> names) => WithAsync<IReadOnlyList<SeedView>>(k =>
        Task.FromResult<IReadOnlyList<SeedView>>([.. (names ?? []).Select(n =>
        {
            SeedState s = k.GetSeed(block, n);
            return new SeedView(s.Name, s.Value, s.Locked, s.Origin.ToString());
        })]));

    /// <inheritdoc/>
    public Task<IReadOnlyList<SeedChangeView>> HistoryAsync(string block, IReadOnlyList<string> names) => WithAsync<IReadOnlyList<SeedChangeView>>(k =>
        Task.FromResult<IReadOnlyList<SeedChangeView>>([.. (names ?? []).SelectMany(n => k.SeedHistory(block, n).Select(h => new SeedChangeView(n, h.OldValue, h.NewValue, h.Reason)))]));

    /// <inheritdoc/>
    public Task ChangeAsync(string block, string name, string action, ulong value = 0) => WithAsync<bool>(async k =>
    {
        switch (action)
        {
            case "lock": await k.LockSeedAsync(block, name).ConfigureAwait(false); break;
            case "unlock": await k.UnlockSeedAsync(block, name).ConfigureAwait(false); break;
            case "set": await k.SetSeedAsync(block, name, value, "typed in the native Studio").ConfigureAwait(false); break;
            case "randomize": await k.RandomizeSeedAsync(block, name, "randomized in the native Studio").ConfigureAwait(false); break;
            default: throw new ArgumentException($"{action} is not a seed action.", nameof(action));
        }

        return true;
    });

    /// <inheritdoc/>
    public (IReadOnlyList<string> Warnings, IReadOnlyList<(string Edit, string Outcome)> Effects) Explain(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        Explainer ex = WithAsync(k => Task.FromResult(k.Explain(block))).GetAwaiter().GetResult();
        return (ex.Warnings, [.. ex.Effects.Select(e => (e.Edit, e.Outcome))]);
    }

    /// <inheritdoc/>
    public IReadOnlyList<VariantFieldView> Fields(BlockNode block, TemplateSpec template) =>
        [.. VariantFieldPlanner.Fields(block, template).Select(f => new VariantFieldView(f.Name, f.Label, f.Kind))];

    /// <inheritdoc/>
    public Task<IReadOnlyList<IReadOnlyList<(string Name, string From, string To)>>> PreviewAsync(
        AmpleDocument doc, string block, int count, string kind, IReadOnlyList<string> fields, TemplateSpec template) =>
        WithAsync<IReadOnlyList<IReadOnlyList<(string Name, string From, string To)>>>(k =>
            Task.FromResult<IReadOnlyList<IReadOnlyList<(string Name, string From, string To)>>>(
                [.. k.PreviewVariants(doc, block, count, kind, fields, template).Select(list => (IReadOnlyList<(string Name, string From, string To)>)[.. list.Select(c => (c.Name, c.From, c.To))])]));

    /// <inheritdoc/>
    public Task MakeAsync(AmpleDocument doc, string block, int index, string kind, IReadOnlyList<string> fields, TemplateSpec template, CancellationToken cancellationToken) =>
        WithAsync<bool>(async k =>
        {
            await k.RequestVariantsAsync(doc, block, 1, index, kind, fields, template, cancellationToken).ConfigureAwait(false);
            return true;
        });

    /// <inheritdoc/>
    public Task<(IReadOnlyList<VariantView> Variants, string? Selected)> VariantsAsync(string block) => WithAsync<(IReadOnlyList<VariantView>, string?)>(k =>
        Task.FromResult<(IReadOnlyList<VariantView>, string?)>((
            [.. k.Variants(block).Select(v => new VariantView(v.TakeId, v.Index, v.State, [.. v.Changes.Select(c => (c.Name, c.From, c.To))]))],
            k.SelectedTake(block))));

    /// <inheritdoc/>
    public Task ActAsync(string block, string takeId, string action) => WithAsync<bool>(async k =>
    {
        switch (action)
        {
            case "keep": await k.KeepAsync(block, takeId).ConfigureAwait(false); break;
            case "discard": await k.DiscardAsync(block, takeId, "discarded in the native Studio").ConfigureAwait(false); break;
            case "select": await k.SelectTakeAsync(block, takeId).ConfigureAwait(false); break;
            default: throw new ArgumentException($"{action} is not a variant action.", nameof(action));
        }

        return true;
    });

    /// <inheritdoc/>
    public Task<string?> AudioOfAsync(string takeId)
    {
        string[] preferred = ["master", "mix", "audio", "out"];
        TakeRecord take = Takebank.Open(Fs, Clock, projectRoot).GetTake(takeId);
        string? data = take.Data
            .OrderBy(d => Array.IndexOf(preferred, d.Role) is int i && i >= 0 ? i : preferred.Length)
            .Select(d => d.DataId)
            .FirstOrDefault();
        return Task.FromResult(data);
    }

    // the project, its journal, the take bank and an engine for one call
    private async Task<T> WithAsync<T>(Func<ControlService, Task<T>> work)
    {
        using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, projectRoot, readOnly: false).ConfigureAwait(false);
        using Journal journal = await Journal.OpenAsync(Fs, Clock, projectRoot, open.Manifest.Id.ToString("D")).ConfigureAwait(false);
        CommandBus bus = new(journal, new CommandContext(Fs, projectRoot, Clock), "ui");
        Takebank bank = Takebank.Open(Fs, Clock, projectRoot);
        BuildEngine engine = new(bank, spec, open.Manifest.Id, projectRoot) { ShowProjectPaths = true };
        ControlService control = new(Clock, projectRoot, bank, engine, bus, masterSeed);
        return await work(control).ConfigureAwait(false);
    }
}
