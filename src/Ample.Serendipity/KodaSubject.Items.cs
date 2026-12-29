namespace Ample.Serendipity;

/// <summary>The things Koda looks at, one by one: what a line of Koda goes to is what the question names, all of them.</summary>
public sealed partial record KodaSubject
{
    /// <summary>Gets the things Koda looks at (a block, several blocks, a field, a piece of code...); empty for a subject that only names a file, a block or a text.</summary>
    public IReadOnlyList<KodaItem> Items { get; init; } = [];

    /// <summary>Gets whether the person pointed Koda at <see cref="Items"/> (each can be taken away again), or they are what is chosen in the view.</summary>
    public bool Pointed { get; init; }

    /// <summary>Gets where <see cref="Selection"/> starts in the text of the file, or -1 when that is not known.</summary>
    public int SelectionStart { get; init; } = -1;

    private string ItemsLabel => $"Looking at {KodaItems.Name(Items)}{(File.Length > 0 ? " in " + File : string.Empty)}";

    private string AskItems(string text) =>
        $"{text}\n\n({KodaItems.Describe(Items)}{(File.Length > 0 ? $"\nThe file in view is ./project/{File}." : string.Empty)})";

    /// <summary>What Koda looks at, from the things themselves. One block, or one piece of code, also fills <see cref="Block"/> and <see cref="Selection"/>.</summary>
    /// <param name="file">The file in view, relative to the project.</param>
    /// <param name="items">The things.</param>
    /// <param name="pointed">Whether the person pointed Koda at them.</param>
    public static KodaSubject Of(string file, IReadOnlyList<KodaItem> items, bool pointed)
    {
        ArgumentNullException.ThrowIfNull(items);
        KodaItem? one = items.Count == 1 ? items[0] : null;
        return new KodaSubject(file, one is { Kind: "block" } ? one.Block : string.Empty, one is { Kind: "code" } ? one.Text : string.Empty)
        {
            Items = items,
            Pointed = pointed,
            SelectionStart = one is { Kind: "code" } ? one.From : -1,
        };
    }
}
