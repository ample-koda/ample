namespace Ample.Serendipity;

/// <summary>What the person chose for the piano rolls.</summary>
public sealed class RollSettings
{
    /// <summary>Gets or sets the snap, a name of <see cref="RollSnap"/>.</summary>
    public string Snap { get; set; } = RollSnap.Step;

    /// <summary>Holds the values to known ones.</summary>
    public void Normalize() => Snap = RollSnap.Of(Snap).Id;
}

/// <summary>The settings of the piano rolls.</summary>
public static partial class SettingsCatalog
{
    private static void AddRollItems(List<SettingItem> items) => items.Add(
        new SettingItem(
            "Controls",
            "Snap of the piano roll",
            "The lines notes go to in the piano roll; the button above the roll has the same choice. Alt while dragging switches it off for a moment. It changes nothing in a song.",
            SettingKind.Choice,
            0,
            0,
            s => s.Roll.Snap,
            (s, v) =>
            {
                s.Roll.Snap = (string)v;
                s.Roll.Normalize();
            })
        {
            Choices = () => [.. RollSnap.Choices.Select(c => (c.Id, c.Name == c.Value ? c.Name : $"{c.Name} ({c.Value})"))],
        });
}
