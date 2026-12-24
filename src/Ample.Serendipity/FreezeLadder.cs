using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A seed of a block as the controls show it.</summary>
/// <param name="Name">seed or lm_seed.</param>
/// <param name="Value">The value (an unsigned 64-bit number).</param>
/// <param name="Locked">Whether it refuses changes.</param>
/// <param name="Origin">Where it came from (derived, user-set…).</param>
public sealed record SeedView(string Name, ulong Value, bool Locked, string Origin);

/// <summary>An earlier seed of a block.</summary>
/// <param name="Name">The seed.</param>
/// <param name="Old">Its value before.</param>
/// <param name="New">Its value after.</param>
/// <param name="Reason">Why it changed.</param>
public sealed record SeedChangeView(string Name, ulong Old, ulong New, string Reason);

/// <summary>
/// The seeds of the blocks of a project (plan/native-studio-gaps.md I8): the native Studio's own small interface for the control store of the engine
/// (<c>Ample.Engine.Control.ControlService</c>, the web's <c>/api/control/seed</c>), so the panel can be written and tested without it.
/// </summary>
public interface ISeedControls
{
    /// <summary>The seeds of a block (seed, and lm_seed for a block that has it).</summary>
    /// <param name="block">The block.</param>
    /// <param name="names">The seed names of its template.</param>
    Task<IReadOnlyList<SeedView>> SeedsAsync(string block, IReadOnlyList<string> names);

    /// <summary>The last changes of the seeds of a block, oldest first.</summary>
    /// <param name="block">The block.</param>
    /// <param name="names">The seed names.</param>
    Task<IReadOnlyList<SeedChangeView>> HistoryAsync(string block, IReadOnlyList<string> names);

    /// <summary>Locks, unlocks, sets or randomizes a seed.</summary>
    /// <param name="block">The block.</param>
    /// <param name="name">The seed.</param>
    /// <param name="action">lock, unlock, set or randomize.</param>
    /// <param name="value">The value for set.</param>
    Task ChangeAsync(string block, string name, string action, ulong value = 0);

    /// <summary>The explainer at the block's level: what an edit does (if I change X, what happens) and its warnings.</summary>
    /// <param name="block">The block as parsed.</param>
    (IReadOnlyList<string> Warnings, IReadOnlyList<(string Edit, string Outcome)> Effects) Explain(BlockNode block);
}

/// <summary>A variant of a block (I9).</summary>
/// <param name="TakeId">Its take.</param>
/// <param name="Index">Its number (0 first).</param>
/// <param name="State">candidate, kept or discarded.</param>
/// <param name="Changes">The parameters it changed: name, from, to.</param>
public sealed record VariantView(string TakeId, int Index, string State, IReadOnlyList<(string Name, string From, string To)> Changes);

/// <summary>A field a variant can change (I9).</summary>
/// <param name="Name">The parameter, or $seed.</param>
/// <param name="Label">Its label.</param>
/// <param name="Kind">seed, renderer-seed, number, choice…</param>
public sealed record VariantFieldView(string Name, string Label, string Kind);

/// <summary>The variants of the blocks of a project (plan/native-studio-gaps.md I9): the native Studio's interface for the control store (the web's /api/control/variants).</summary>
public interface IVariantControls
{
    /// <summary>The fields a variant of a block can change.</summary>
    /// <param name="block">The block.</param>
    /// <param name="template">Its template.</param>
    IReadOnlyList<VariantFieldView> Fields(BlockNode block, TemplateSpec template);

    /// <summary>The changes each of a number of variants would make, without rendering.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    /// <param name="count">How many.</param>
    /// <param name="kind">variant, resing or rewrite.</param>
    /// <param name="fields">The chosen fields.</param>
    /// <param name="template">Its template.</param>
    Task<IReadOnlyList<IReadOnlyList<(string Name, string From, string To)>>> PreviewAsync(
        AmpleDocument doc, string block, int count, string kind, IReadOnlyList<string> fields, TemplateSpec template);

    /// <summary>Renders one variant (number <paramref name="index"/>).</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    /// <param name="index">Its number.</param>
    /// <param name="kind">variant, resing or rewrite.</param>
    /// <param name="fields">The chosen fields.</param>
    /// <param name="template">Its template.</param>
    /// <param name="cancellationToken">Stops it.</param>
    Task MakeAsync(AmpleDocument doc, string block, int index, string kind, IReadOnlyList<string> fields, TemplateSpec template, CancellationToken cancellationToken);

    /// <summary>The variants of a block and the selected take.</summary>
    /// <param name="block">The block.</param>
    Task<(IReadOnlyList<VariantView> Variants, string? Selected)> VariantsAsync(string block);

    /// <summary>Keeps, discards or selects a take of a block.</summary>
    /// <param name="block">The block.</param>
    /// <param name="takeId">The take.</param>
    /// <param name="action">keep, discard or select.</param>
    Task ActAsync(string block, string takeId, string action);

    /// <summary>The data id of the sound of a take (the main output first), or null.</summary>
    /// <param name="takeId">The take.</param>
    Task<string?> AudioOfAsync(string takeId);
}

/// <summary>
/// The freeze ladder of a block (plan/native-studio-gaps.md I8, twin of <c>web/lib/freeze-ladder.mjs</c>): free, seeds, plan (the melody) and take (baked), written in the block's
/// header (<c>freeze seeds</c>, <c>freeze plan</c>, the flag <c>bake</c>), and the texts that say what each level and a seed change does.
/// </summary>
public static class FreezeLadder
{
    /// <summary>The levels, their labels and what they mean.</summary>
    public static readonly IReadOnlyList<(string Level, string Label, string Meaning)> Levels =
    [
        ("free", "Free", "Nothing is frozen: every build can come out differently."),
        ("seeds", "Seeds", "Both seeds are fixed: the same take comes back only if the words, settings, tool and computer stay exactly the same."),
        ("plan", "Melody (plan)", "The melody codes and the seeds are stored: the song keeps its melody and structure. You can re-sing it, restyle it or tweak the words at your own risk."),
        ("take", "Take", "The rendered audio is stored (baked): final. Nothing changes until you unbake it."),
    ];

    /// <summary>The largest seed.</summary>
    public const ulong MaxSeed = ulong.MaxValue;

    /// <summary>The level of a block as written.</summary>
    /// <param name="block">The block.</param>
    public static string LevelOf(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Flags.Contains("bake") ? "take" : block.Freeze == "plan" ? "plan" : block.Freeze == "seeds" ? "seeds" : "free";
    }

    /// <summary>The seed names a template has (lm_seed and seed), else seed.</summary>
    /// <param name="template">The template.</param>
    public static IReadOnlyList<string> SeedNames(TemplateSpec? template)
    {
        string[] names = template is null ? [] : [.. template.Parameters.Keys.Where(n => n is "lm_seed" or "seed")];
        return names.Length > 0 ? names : ["seed"];
    }

    /// <summary>The label of a seed.</summary>
    /// <param name="name">The seed.</param>
    public static string SeedLabel(string name) => name switch { "lm_seed" => "Melody seed (lm_seed)", "seed" => "Performance seed", _ => name };

    /// <summary>What happens to the seeds at a level (shown when unlocking and after a change).</summary>
    /// <param name="level">The level.</param>
    public static string SeedWarning(string level) => level switch
    {
        "take" => "A baked take is stored, so the seeds are ignored until you unbake it.",
        "plan" => "The melody is frozen: a new melody seed has no effect until you unfreeze; a new performance seed re-sings the same melody.",
        _ => "The current take can no longer be reproduced from the new seed. It stays in the take bank and in the seed history; baking it keeps it for good.",
    };

    /// <summary>A seed typed as text: a whole number of 1 to 20 digits that fits 64 bits, else null.</summary>
    /// <param name="typed">The text.</param>
    public static ulong? ParseSeed(string? typed)
    {
        string t = (typed ?? string.Empty).Trim();
        if (t.Length is 0 or > 20 || !t.All(char.IsAsciiDigit)) return null;
        return ulong.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out ulong v) ? v : null;
    }

    /// <summary>The label of an outcome of the explainer.</summary>
    /// <param name="outcome">The outcome.</param>
    public static string OutcomeLabel(string outcome) => outcome switch
    {
        "free" => "free",
        "ignored" => "ignored",
        "changes-the-result" => "changes the result",
        "breaks-reproduction" => "breaks reproduction",
        _ => outcome,
    };

    /// <summary>The new text for a level: the bake flag for take, else the freeze word (and no bake).</summary>
    /// <param name="doc">The song.</param>
    /// <param name="text">The text.</param>
    /// <param name="block">The block.</param>
    /// <param name="level">free, seeds, plan or take.</param>
    /// <param name="parse">Reads a text again (between the two steps).</param>
    public static (string? Text, string? Error) WithLevel(AmpleDocument doc, string text, string block, string level, Func<string, AmpleDocument> parse)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(parse);
        if (Levels.All(l => l.Level != level)) return (null, $"{level} is not a freeze level.");
        if (doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return (null, $"There is no block named \"{block}\".");
        bool baked = node.Flags.Contains("bake");
        if (level == "take")
        {
            if (baked) return (text, null);
            EditResult add = Edits.AddFlag(doc, block, "bake");
            return add.Ok ? (Edits.Apply(text, add.Edits), null) : (null, add.Error);
        }

        string current = text;
        AmpleDocument model = doc;
        if (baked)
        {
            EditResult remove = Edits.RemoveFlag(model, block, "bake");
            if (!remove.Ok) return (null, remove.Error);
            current = Edits.Apply(current, remove.Edits);
            model = parse(current);
        }

        EditResult freeze = Edits.SetFreeze(model, block, level);
        return freeze.Ok ? (Edits.Apply(current, freeze.Edits), null) : (null, freeze.Error);
    }
}
