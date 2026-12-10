using System.Windows;

namespace Ample.Serendipity;

/// <summary>A brush, pen or geometry kept in a static is frozen: one that is not belongs to the thread that first touched its type.</summary>
internal static class StaticFrozen
{
    /// <summary>Freezes a Freezable and gives it back.</summary>
    /// <typeparam name="T">The kind of Freezable.</typeparam>
    /// <param name="value">The value to freeze.</param>
    /// <returns>The frozen value.</returns>
    internal static T Of<T>(T value)
        where T : Freezable
    {
        value.Freeze();
        return value;
    }
}
